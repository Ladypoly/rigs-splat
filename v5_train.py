"""Differentiable sparse compositing of triangle-local ellipses across 192 training cameras."""
import math, time
import numpy as np
import torch
from torch.nn.functional import normalize
from detail_train import model, ROOT, OUT, read, pose, visibility, tensor, Reader, report
from v5_allocate import DEST

def basis(m,d,t,n):
    tri=m.f[d['face']]
    edge=tensor(m.p[t,tri[:,1]]-m.p[t,tri[:,0]])
    a=edge-(edge*n).sum(1,keepdim=True)*n
    fallback=torch.cross(n,torch.roll(n,1,1),dim=1)
    fallback=torch.where(fallback.norm(dim=1,keepdim=True)<.01,torch.stack([n[:,1],-n[:,0],0*n[:,2]],1),fallback)
    a=normalize(torch.where(a.norm(dim=1,keepdim=True)<1e-7,fallback,a))
    return torch.stack([a,torch.cross(n,a,dim=1),n],1)

@torch.no_grad()
def cache(cam,target,geom,frame,clip,atlas,mat):
    vis,src,dst,pixels,delta,probe=visibility(cam,target,geom,clip,atlas,mat,footprints=True)
    p,n,r=geom
    camera=tensor(cam['c2w'])
    axes=camera[:3,:3]*tensor([1,-1,-1])
    pos=(p[vis]-camera[:3,3])@axes
    jac=frame[vis]@axes
    z=pos[:,2:]
    jac=(jac[:,:,:2]-jac[:,:,2:]*(pos[:,:2]/z)[:,None])*(cam['fx']*r[vis,None]/z)[:,None]
    jac[:,:,1]*=cam.get('fy',cam['fx'])/cam['fx']
    target=tensor(target[:,:,:4].copy()).view(-1,4)[pixels]
    starts=torch.where(torch.cat([dst.new_ones(1,dtype=torch.bool),dst[1:]!=dst[:-1]]))[0]
    return vis.int(),src,dst,starts.int(),delta.half(),jac.half(),probe.half(),target.half()

def loss(view,base,gain,params):
    vis,src,dst,starts,delta,jac,probe,target=view
    target=target.float()
    sx,sy,b,opacity=params[vis].unbind(1)
    # Symmetric positive definite 2D transform. Its eigenvectors become roll at export.
    x,y,z=jac.float().unbind(1)
    a=x*sx[:,None]+y*b[:,None]
    c=x*b[:,None]+y*sy[:,None]
    diag=.25+a*a+c*c+.0144*z*z
    xy=a[:,0]*a[:,1]+c[:,0]*c[:,1]+.0144*z[:,0]*z[:,1]
    xx,yy=diag.unbind(1)
    det=(xx*yy-xy.square()).clamp_min(.0625)
    conic=torch.stack([yy/det,xx/det,-2*xy/det],1)
    dx,dy=delta.float().unbind(1)
    q,r,s=conic[src].unbind(1)
    exponent=(q*dx.square()+r*dy.square()+s*dx*dy).clamp_min(0)
    alpha=opacity[src]*torch.exp(-.5*exponent)
    # Segmented exclusive prefix sum. Float64 avoids error across millions of pairs.
    logs=torch.log1p(-alpha.double())
    prior=logs.cumsum(0)-logs
    trans=(prior-prior[starts][dst]).float().exp()
    weights=trans*alpha
    signal=(base[vis].square()+gain[vis,None]*probe.float()).clamp(1e-6,1)
    rgb=torch.where(signal<.0031308,12.92*signal,1.055*signal.pow(1/2.4)-.055)
    values=torch.cat([rgb,torch.ones_like(rgb[:,:1])],1)
    image=torch.zeros_like(target).index_add_(0,dst,weights[:,None]*values[src])
    err=image-target
    diff=err[:,:3].square()
    emphasis=1+5*((target[:,:3].mean(1,keepdim=True)-.58)/.32).clamp(0,1).square()
    cost=(emphasis*(diff+.065*(diff+.0004).sqrt())).sum()+.85*err[:,3].square().sum()
    return cost,diff.detach().sum(),diff.numel()

def train(epochs=36):
    rng=np.random.default_rng(42)
    m=model()
    clip=Reader('outputs/Progressive/Perch.rigs').meta
    d=dict(np.load(DEST/'allocated.npz'))
    mat=tensor(d['materials']).int()
    atlas=(tensor(d['atlas']).clamp(0,6)/6).sqrt().mul(255).round()/255
    data=[]
    for i,t in enumerate(read(ROOT/'info.json')['train']):
        report('RIGS v5 | Projecting surface ellipses',f'Pose {i+1}/6. Caching tangent frames, occlusion and light samples across 32 views.')
        geom=pose(m,t,d)
        frame=basis(m,d,t,geom[1])
        views=[]
        for c in read(ROOT/'train'/str(t)/'rig.json')['cameras']:
            image=np.load(OUT/'train'/f"{t}-{c['name']}.npy")
            v=cache(c,image,geom,frame,clip,atlas,mat)
            if torch.cuda.memory_allocated()>9e9:
                v=tuple(x.cpu().pin_memory() for x in v)
            views.append(v)
        data.append(views)
        print('cache',t,torch.cuda.memory_allocated()/1e9,'GB',flush=True)
    optimize(data,d,epochs,DEST)


def optimize(data,d,epochs,dest,*,prefix='fit',links=None,warm=False):
    """Same v5 cost and parameterization for mesh and calibrated-video inputs."""
    rng=np.random.default_rng(42)
    mat=tensor(d['materials']).int()
    cameras=len(data[0])
    assert all(len(views)==cameras for views in data)
    colors=tensor(d['colors']).clamp(0,1).sqrt()
    gains=tensor(d['gains'])
    base=colors.clone().requires_grad_()
    gain=gains.clone().requires_grad_()
    init=tensor(d['params']) if warm else tensor([1.,1.,0.,.97]).repeat(len(mat),1)
    params=init.clone().requires_grad_()
    rates=[.009,.026,.021] if links is None else [.018,.038,.023]
    opt=torch.optim.Adam([dict(params=[p],lr=rate) for p,rate in zip([base,gain,params],rates)],betas=(.85,.99))
    scores=[]
    for epoch in range(epochs):
        start=time.time()
        for g,rate in zip(opt.param_groups,rates):
            g['lr']=rate*(.06+.94*(1+math.cos(math.pi*epoch/epochs))/2)
        total=0;count=0
        order=np.stack([rng.permutation(len(v)) for v in data])
        for batch in range(0,cameras,4):
            opt.zero_grad(set_to_none=True)
            for i,views in enumerate(data):
                for j in order[i,batch:batch+4]:
                    view=tuple(x.to('cuda',non_blocking=True) for x in views[j])
                    cost,err,n=loss(view,base[i],gain,params)
                    cost.backward()
                    total+=err
                    count+=n
            delta=base-colors
            temporal=delta.diff(dim=0)
            if links is not None:temporal=temporal*links[:,:,None]
            reg=(.009*delta.square().sum()+.024*temporal.square().sum()+
                 .003*(gain-gains).square().sum()+.012*(params[:,:3]-init[:,:3]).square().sum()+
                 .003*(params[:,3]-.97).square().sum())
            reg.backward()
            opt.step()
            with torch.no_grad():
                base.clamp_(.002,1)
                gain.clamp_(.01,1.99)
                if links is None:gain.copy_(torch.maximum(gain,torch.where(mat==2,.99,.68)*gains))
                mean=params[:,:2].mean(1).clamp(.65,1.27)
                u=(params[:,0]-params[:,1])*.5
                v=params[:,2].clone()
                factor=(torch.minimum(mean-.40,1.56-mean)/(u*u+v*v+1e-12).sqrt()).clamp_max(1)
                params[:,0]=mean+factor*u
                params[:,1]=mean-factor*u
                params[:,2]=factor*v
                params[:,3].clamp_(.06,.995)
        score=float(-10*torch.log10(total/count))
        assert np.isfinite(score)
        scores.append(score)
        print(epoch+1,score,'seconds',time.time()-start,flush=True)
        version=6 if warm else 5
        report(f'RIGS v{version} | Training {len(mat):,} splats',f'Pass {epoch+1}/{epochs} across {len(data)*cameras} images. Optimizing both ellipse axes, angle, opacity, color and gloss. Training PSNR {score:.2f} dB.')
        if epoch+1 in (8,20,epochs):
            d.update(colors=base.detach().square().cpu().numpy(),gains=gain.detach().cpu().numpy(),
                     params=params.detach().cpu().numpy(),training_psnr=np.array(scores))
            np.savez(dest/f'{prefix}-{epoch+1}.npz',**d)

if __name__=='__main__':train()
