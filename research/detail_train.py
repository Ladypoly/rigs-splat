"""Optimize color and gloss through the projected Gaussian compositing weights."""
import math
import numpy as np
import torch
from torch.nn.functional import normalize
from detail_model import OUT,ROOT,read,model
from progress import report
from surface_codec import octets
from rigs import Reader

DEV='cuda'
def tensor(x):
    return torch.as_tensor(x,device=DEV,dtype=torch.float32)


def reflect(atlas,mat,n,eye):
    dot=(eye*n).sum(1)
    ray=2*dot[:,None]*n-eye
    h,w=atlas.shape[1:3]
    x=(torch.atan2(ray[:,1],ray[:,0])/(2*math.pi)+.5)*w-.5
    y=(torch.asin(ray[:,2].clamp(-1,1))/math.pi+.5)*h-.5
    a=((dot-.2)*5).clamp(0,4)
    layer=mat*5+a.floor().int()
    def fetch(k):
        color=0
        for i in [0,1]:
            for j in [0,1]:
                u=x.floor().int()+i
                v=y.floor().int()+j
                weight=(1-(x-u).abs())*(1-(y-v).abs())
                color=color+weight[:,None]*atlas[k,v.clamp(0,h-1),u%w]
        return 6*color.square()
    return torch.lerp(fetch(layer),fetch(torch.minimum(layer+1,mat*5+4)),(a-a.floor())[:,None])


def pose(m,t,d):
    tri=torch.as_tensor(m.f[d['face']],device=DEV)
    w=tensor(d['uv'])/255
    # Match the stored octahedral normals before constructing projected footprints.
    xy=tensor(octets(m.normals[t]))/127.5-1
    z=1-xy.abs().sum(1,keepdim=True)
    xy=torch.where(z<0,(1-xy.flip(1).abs())*xy.sign(),xy)
    normals=normalize(torch.cat([xy,z],1))
    n=normalize((normals[tri]*w[:,:,None]).sum(1))
    corners=tensor(m.p[t])[tri]
    p=(corners*w[:,:,None]).sum(1)
    a,b,c=corners.unbind(1)
    area=.5*torch.linalg.vector_norm(torch.linalg.cross(a-b,a-c),dim=1)
    scale=.79*16*area.sqrt()/tensor(d['div'])
    return p,n,scale


def visibility(cam,target,geometry,clip,atlas,mat,*,footprints=False):
    """Sparse near-to-far alpha weights and per-visible-splat reflection samples."""
    p,n,r=geometry
    camera=tensor(cam['c2w'])
    xyz=(p-camera[:3,3])@camera[:3,:3]
    xyz[:,1:]*=-1
    z=xyz[:,2].clamp(min=.01)
    f=cam['fx']/z
    ratio=cam.get('fy',cam['fx'])/cam['fx']
    x=cam['cx']+xyz[:,0]*f-.5
    y=cam['cy']+xyz[:,1]*f*ratio-.5
    width,height=target.shape[1],target.shape[0]
    # The disc has two equal radii and a 0.12-radius normal axis.
    v=n@camera[:3,:3]
    v[:,1:]*=-1
    ax,ay=xyz[:,0]/z,xyz[:,1]/z
    nx,ny=v[:,0]-ax*v[:,2],v[:,1]-ay*v[:,2]
    h=(f*r)**2
    g=1-.12**2
    xx=.25+h*(1+ax*ax-g*nx*nx)
    yy=.25+h*(1+ay*ay-g*ny*ny)*(ratio**2)
    xy=h*(ax*ay-g*nx*ny)*ratio
    sx=(3*xx.clamp_min(.25).sqrt()).ceil().int().clamp_max(48)
    sy=(3*yy.clamp_min(.25).sqrt()).ceil().int().clamp_max(48)
    active=(z>cam.get('near',.2))&(x>=-sx)&(x<width+sx)&(y>=-sy)&(y<height+sy)
    length=torch.where(active,(2*sx+1)*(2*sy+1),0)
    idx=torch.repeat_interleave(length).int()
    j=torch.arange(idx.numel(),device=DEV,dtype=torch.int32)-(length.cumsum(0,dtype=torch.int32)-length)[idx]
    u=x[idx].round().int()+j%(2*sx[idx]+1)-sx[idx]
    v=y[idx].round().int()+j//(2*sx[idx]+1)-sy[idx]
    dx,dy=u-x[idx],v-y[idx]
    a=dx/xx[idx].sqrt()
    b=(dy-dx*xy[idx]/xx[idx])/(yy[idx]-xy[idx].square()/xx[idx]).clamp_min(.25).sqrt()
    alpha=.97*torch.exp(-.5*(a*a+b*b))
    ok=(u>=0)&(u<width)&(v>=0)&(v<height)&(a.abs()<3)&(b.abs()<3)&(alpha>.0039)
    pix=(v*width+u)[ok]
    idx,alpha=idx[ok],alpha[ok]
    dist=(p-tensor(clip['center']))@(-camera[:3,2])
    bucket=(4096-4095*dist/clip['radius']).floor().clamp(0,8191).int()
    # Reverse stable far-to-near order, including ties in the player's 8192 depth bins.
    key=pix.long()*8192+8191-bucket[idx]
    order=len(key)-1-key.flip(0).argsort(stable=True)
    idx,pix,alpha=idx[order],pix[order],alpha[order]
    if not len(pix):raise ValueError('Camera sees no projected splats. Check calibration and volume.')
    start=torch.cat([pix.new_ones(1,dtype=torch.bool),pix[1:]!=pix[:-1]])
    prefix=torch.log1p(-alpha.double()).cumsum(0)
    prior=prefix+(-torch.log1p(-alpha.double()))
    trans=(prior-prior[start][start.int().cumsum(0)-1]).exp().float()
    weights=trans*alpha
    ok=weights>(.00012 if footprints else .0008)
    idx,pix,weights=idx[ok],pix[ok],weights[ok]
    pixels,out_id=torch.unique_consecutive(pix,return_inverse=True)
    visible,splat_id=torch.unique(idx,return_inverse=True)
    probe=reflect(atlas,mat[visible],n[visible],normalize(camera[:3,3]-p[visible]))
    if footprints:
        delta=torch.stack([pix%width-x[idx],pix//width-y[idx]],1)
        return visible,splat_id.int(),out_id.int(),pixels,delta,probe
    return (visible,splat_id.int(),out_id.int(),weights,
            tensor(target[:,:,:3].copy()).view(-1,3)[pixels],probe)


def render_loss(data,base,gain,protect):
    vis,src,dst,w,target,probe=data
    signal=base[vis].square()+gain[vis,None]*probe
    safe=signal.clamp(1e-6,1)
    rgb=torch.where(safe<.0031308,12.92*safe,1.055*safe.pow(1/2.4)-.055)
    render=torch.zeros_like(target).index_add_(0,dst,w[:,None]*rgb[src])
    err=render-target
    emphasis=1+4*((target.mean(1,keepdim=True)-.58)/.32).clamp(0,1).square() if protect else 1
    return (emphasis*(err.square()+.075*(err.square()+.0004).sqrt())).sum(),err.detach().square().sum(),err.numel()


def train(epochs=24,protect=True):
    torch.manual_seed(19)
    rng=np.random.default_rng(42)
    m=model()
    clip=Reader('outputs/Progressive/Perch.rigs').meta
    d=dict(np.load(OUT/'initial.npz'))
    mat=tensor(d['materials']).int()
    if protect:
        # Expand the bright end of the angular response without lifting ambient values.
        atlas=d['atlas']
        d['atlas']=atlas*(1+.29*np.clip((atlas-.22)/.43,0,1))
    atlas=(tensor(d['atlas']).clamp(0,6)/6).sqrt().mul(255).round()/255
    times=read(ROOT/'info.json')['train']
    data=[]
    for i,t in enumerate(times):
        report('Adaptive detail · Highlight fit' if protect else 'Adaptive detail · GPU visibility',f'Training pose {i+1} of 6. Computing occlusion and Gaussian weights for 32 cameras at 896 × 896.')
        geom=pose(m,t,d)
        views=[]
        for c in read(ROOT/'train'/str(t)/'rig.json')['cameras']:
            image=np.load(OUT/'train'/f"{t}-{c['name']}.npy")
            if protect:
                # Increase small-scale contrast only on solid surfaces, away from empty pixels.
                import cv2
                rgb=image[:,:,:3].astype('f4')
                mask=cv2.erode((image[:,:,3]>.995).astype('uint8'),np.ones((7,7),'uint8'))
                detail=rgb-cv2.GaussianBlur(rgb,(7,7),1.25)
                image[:,:,:3]=np.clip(rgb+.48*detail.clip(-.16,.16)*mask[:,:,None],0,1)
            views.append(visibility(c,image,geom,clip,atlas,mat))
        data.append(views)
        print('pose',t,'memory',torch.cuda.memory_allocated()/1e9,'GB',flush=True)
    init=tensor(d['colors']).clamp(0,1).sqrt()
    gains=tensor(d['gains'])
    base=init.clone().requires_grad_()
    gain=gains.clone().requires_grad_()
    opt=torch.optim.Adam([dict(params=[base],lr=.018),dict(params=[gain],lr=.06)],betas=(.85,.99))
    scores=[]
    for epoch in range(epochs):
        mult=.10+.90*(1+math.cos(math.pi*epoch/epochs))/2
        opt.param_groups[0]['lr']=.018*mult
        opt.param_groups[1]['lr']=.06*mult
        total=0;count=0
        perms=np.stack([rng.permutation(len(v)) for v in data])
        for batch in range(0,32,4):
            opt.zero_grad(set_to_none=True)
            for i,views in enumerate(data):
                loss=0
                for j in perms[i,batch:batch+4]:
                    value,err,n=render_loss(views[j],base[i],gain,protect)
                    loss=loss+value
                    total=total+err
                    count+=n
                loss.backward()
            # Preserve the multiview prior where a splat gets little or no screen coverage.
            delta=base-init
            reg=.008*delta.square().sum()+(.026 if protect else .018)*delta.diff(dim=0).square().sum()+(.0015 if protect else .00012)*(gain-gains).square().sum()
            reg.backward()
            opt.step()
            with torch.no_grad():
                base.clamp_(.002,1)
                gain.clamp_(.01,1.99)
                if protect:
                    gain.copy_(torch.maximum(gain,torch.where(mat==2,1.03,.47)*gains))
        metric=float(-10*torch.log10(total/count))
        scores.append(metric)
        print(epoch+1,metric,flush=True)
        if epoch%3==0 or epoch==epochs-1:
            report('Adaptive detail · Preserving highlights' if protect else 'Adaptive detail · Fitting color and gloss',f'Pass {epoch+1} of {epochs} over 192 training images. The 200,000 centers stay attached to the animated surfaces.')
        if epoch in (7,epochs-1):
            d.update(colors=base.detach().square().cpu().numpy(),gains=gain.detach().cpu().numpy(),training_psnr=np.array(scores))
            np.savez(OUT/(f'protected-{epoch+1}.npz' if protect else f'fit-{epoch+1}.npz'),**d)


if __name__=='__main__':
    import sys
    train(32 if '--plain' not in sys.argv else 24,'--plain' not in sys.argv)
