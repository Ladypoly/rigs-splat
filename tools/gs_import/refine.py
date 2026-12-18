"""Refit the reduced levels of a spatial archive against renders of the full scan.

Every step picks a camera, picks a mixed cut the way the viewer does, and compares
it with the full scan. The layout stays the same: same cells, same counts, same file.
Needs the CUDA rasterizer diff_gaussian_rasterization (non-commercial licence)."""
import json,math,struct,sys,time,zlib
from pathlib import Path
import numpy as np,torch
import torch.nn.functional as F
from numba import njit
from diff_gaussian_rasterization import GaussianRasterizationSettings,GaussianRasterizer
dev='cuda'

class Archive:
    def __init__(self,path):
        self.path=Path(path)
        with self.path.open('rb') as f:
            sig,n,crc=struct.unpack('<4sII',f.read(12));meta=f.read(n)
            assert sig==b'RGS6' and zlib.crc32(meta)==crc
            h=self.h=json.loads(meta);self.base=12+n
        c=self.cells=h['cells'];self.rest=h['rest'];self.stride=4*(9+(self.rest+1)//2)
        self.counts=np.array(h['counts']).reshape(-1,c);self.levels=len(self.counts)
        self.boxes=np.array(h['boxes'],'f').reshape(c,10)
        self.start=self.base+np.r_[0,np.cumsum(h['sizes'],dtype=np.int64)]
        assert self.start[-1]==self.path.stat().st_size
    def level(self,l):
        """Rows of one level, in cell order."""
        with self.path.open('rb') as f:
            if l==0:
                f.seek(int(self.start[0]));return np.frombuffer(zlib.decompress(f.read(self.h['sizes'][0])),'u1').reshape(self.stride,-1).T.copy()
            first=1+self.cells*(l-1);out=np.empty((int(self.counts[l].sum()),self.stride),'u1');at=0
            f.seek(int(self.start[first]))
            for i in range(self.cells):
                raw=np.frombuffer(zlib.decompress(f.read(self.h['sizes'][first+i])),'u1').reshape(self.stride,-1).T
                out[at:at+len(raw)]=raw;at+=len(raw)
            assert at==len(out);return out

def unpack(rows,rest):
    k=rest//3
    half=torch.from_numpy(rows[:,20:36+2*rest].copy().view('<f2').astype('f')).to(dev)
    return dict(xyz=torch.from_numpy(rows[:,:12].copy().view('<f4').astype('f')).to(dev),
        quat=torch.from_numpy(rows[:,12:20].copy().view('<i2').astype('f')/32767).to(dev),
        scale=half[:,:3],alpha=half[:,3:4],dc=half[:,4:7,None].transpose(1,2),
        rest=half[:,8:8+rest].reshape(-1,3,k).transpose(1,2))

def pack(p,rest):
    n=len(p['xyz']);stride=4*(9+(rest+1)//2);out=np.zeros((n,stride),'u1')
    a=lambda t:t.detach().cpu().numpy()
    out[:,:12]=a(p['xyz']).astype('<f4').view('u1')
    q=a(F.normalize(p['quat'],dim=1));out[:,12:20]=np.rint(q*32767).astype('<i2',order='C').view('u1')
    attr=np.concatenate([a(p['scale']),a(p['alpha']),a(p['dc']).reshape(n,3),np.zeros((n,1),'f'),a(p['rest'].transpose(1,2)).reshape(n,-1)],1)
    out[:,20:20+2*attr.shape[1]]=attr.astype('<f2').view('u1')
    return out

def smooth(a,b,x):
    t=((x-a)/(b-a)).clamp(0,1);return t*t*(3-2*t)

class Camera:
    """World to view in PLY space, rows right, down, forward. Same as tests/quest_silk_reference.py."""
    def __init__(self,eye,view,w=750,h=824,focal=412.):
        self.eye=torch.tensor(np.asarray(eye),dtype=torch.float32,device=dev);self.view=torch.tensor(np.asarray(view),dtype=torch.float32,device=dev)
        self.w,self.h,self.focal=w,h,focal
        self.tx,self.ty=.5*w/focal,.5*h/focal
        m=torch.eye(4,device=dev);m[:3,:3]=self.view;m[:3,3]=-self.view@self.eye
        near,far=.01,1000.
        p=torch.zeros(4,4,device=dev);p[0,0]=1/self.tx;p[1,1]=1/self.ty;p[2,2]=far/(far-near);p[2,3]=-far*near/(far-near);p[3,2]=1
        self.m=m.T;self.full=self.m@p.T

def colors(p,ids,eye,part=1<<20):
    """Same spherical harmonics and 0..1 clamp as the viewer. Clamped colors keep a small gradient."""
    # Harmonics need many times the memory of the result, so full scans go through in parts.
    if len(ids)>part and not torch.is_grad_enabled():return torch.cat([colors(p,i,eye) for i in ids.split(part)])
    x,y,z=F.normalize(p['xyz'][ids].detach()-eye,dim=1).unbind(1)
    b=[-.488602512*y,.488602512*z,-.488602512*x,1.09254843*x*y,-1.09254843*y*z,.315391565*(3*z*z-1),-1.09254843*x*z,.546274215*(x*x-y*y)]
    if p['rest'].shape[1]==15:
        b+=[-.59004359*y*(3*x*x-y*y),2.89061144*x*y*z,-.45704580*y*(5*z*z-1),.37317633*z*(5*z*z-3),-.45704580*x*(5*z*z-1),1.44530572*z*(x*x-y*y),-.59004359*x*(x*x-3*y*y)]
    c=.5+.2820947918*p['dc'][ids,0]+(torch.stack(b,1)[:,:,None]*p['rest'][ids]).sum(1)
    hard=c.clamp(0,1);return hard+.05*(c-c.detach())*(c!=hard) if c.requires_grad else hard

def render(p,cam,limit=True,grow=1.,back=None):
    """limit applies the viewer's rule for splats that are very large on screen or touch the camera."""
    d=((p['xyz']-cam.eye)@cam.view[2])
    s=p['scale'].exp()*grow;alpha=p['alpha']
    big=s[:,:2].amax(1) if not limit else s.amax(1)
    near=torch.clamp(4*s[:,:2].amax(1),min=.01)
    keep=d>near if limit else d>.01
    if limit:
        size=big*cam.focal/d.clamp(min=.01)/min(cam.w,cam.h)
        alpha=alpha*(smooth(near,1.5*near,d)*(1-smooth(.085,.15,size)))[:,None]
        keep=keep&(size<.15)
    ids=keep.nonzero()[:,0]
    xyz=p['xyz'][ids]
    mid=torch.zeros_like(xyz,requires_grad=True)
    cfg=GaussianRasterizationSettings(cam.h,cam.w,cam.tx,cam.ty,torch.zeros(3,device=dev) if back is None else back,1.,cam.m,cam.full,0,cam.eye,False,False)
    img,_,_=GaussianRasterizer(cfg)(means3D=xyz,means2D=mid,colors_precomp=colors(p,ids,cam.eye),opacities=alpha[ids],scales=s[ids],rotations=F.normalize(p['quat'][ids],dim=1))
    return img

@njit
def greedy(order,cells,counts,visible,budget):
    """Upgrade cells in priority order while the cut fits, like SpatialCache.Plan."""
    pick=np.where(visible,0,-1);used=0
    for c in range(cells):
        if visible[c]:used+=counts[0,c]
    for id in order:
        c=id%cells;l=id//cells
        if l<=pick[c]:continue
        extra=counts[l,c]-counts[pick[c],c]
        if used+extra<=budget:pick[c]=l;used+=extra
    return pick,used

class Cuts:
    def __init__(self,a,reach=None):
        self.a=a;b=a.boxes;self.lo,self.hi,self.focus,self.span=b[:,:3],b[:,3:6],b[:,6:9],np.maximum(b[:,9],.01)
        self.reach=reach  # nearest distance per level beyond which the viewer refuses it
        self.corner=np.stack([np.where([(i>>k)&1 for k in range(3)],self.hi,self.lo) for i in range(8)],1)
    def plan(self,cam,budget,noise=0.,rng=None):
        a=self.a;eye=cam.eye.cpu().numpy();view=cam.view.cpu().numpy()
        q=(self.corner-eye)@view.T;u,v,d=q[...,0],q[...,1],q[...,2]
        vis=~((u>cam.tx*d*1.03).all(1)|(u<-cam.tx*d*1.03).all(1)|(v>cam.ty*d*1.03).all(1)|(v<-cam.ty*d*1.03).all(1)|(d<.01).all(1))
        p=(self.focus-eye)@view.T;dist=np.linalg.norm(self.focus-eye,axis=1)+.01
        z=np.maximum(p[:,2],.01);edge=np.maximum(abs(p[:,0])/z/cam.tx,abs(p[:,1])/z/cam.ty)
        w=np.sqrt(self.span)/(dist+.25*self.span)/(1+(edge/1.05)**8)
        w[p[:,2]<0]*=.05
        if noise:w=w*np.exp(rng.normal(0,noise,len(w)))
        ids=[];pr=[]
        for l in range(1,a.levels):
            ok=vis&(a.counts[l]>a.counts[0])
            if self.reach is not None:ok&=np.maximum(0,dist-.35*self.span)<self.reach[l]
            c=ok.nonzero()[0];ids.append(c+l*a.cells);pr.append(w[c]/np.sqrt(a.counts[l][c]))
        ids=np.concatenate(ids);order=ids[np.argsort(-np.concatenate(pr),kind='stable')]
        return greedy(order,a.cells,a.counts,vis,int(budget))

class Model:
    """All levels in one set of tensors. The finest level is the scan itself and stays fixed."""
    def __init__(self,a,trained):
        self.a=a;self.trained=trained
        # Filled in parts, because a second copy of a large scan does not fit on the graphics card.
        self.p=None;at=0;total=int(a.counts.sum())
        for l in range(a.levels):
            rows=a.level(l)
            for s in range(0,len(rows),1<<20):
                q=unpack(rows[s:s+(1<<20)],a.rest);n=len(q['xyz'])
                if self.p is None:self.p={k:torch.empty((total,*v.shape[1:]),device=dev) for k,v in q.items()}
                for k,v in q.items():self.p[k][at:at+n]=v
                at+=n
            del rows,q,v
        self.p['alpha']=torch.logit(self.p['alpha'].clamp(.004,.996))
        self.first=np.r_[0,np.cumsum(a.counts.sum(1))]
        off=[self.first[l]+np.r_[0,np.cumsum(a.counts[l])] for l in range(a.levels)]
        self.off=torch.tensor(np.stack([o[:-1] for o in off]),device=dev)
        self.n=torch.tensor(a.counts,device=dev)
        self.free=int(self.first[trained])
        self.cell=torch.cat([torch.arange(a.cells,device=dev).repeat_interleave(self.n[l]) for l in range(trained)])
        self.tier=torch.cat([torch.full((int(self.n[l].sum()),),l,device=dev) for l in range(trained)])
        self.home=self.p['xyz'][:self.free].clone()
    def ids(self,pick):
        pick=torch.as_tensor(pick,device=dev);c=(pick>=0).nonzero()[:,0];l=pick[c]
        o,n=self.off[l,c],self.n[l,c]
        return torch.repeat_interleave(o-torch.cat([n.new_zeros(1),n.cumsum(0)[:-1]]),n)+torch.arange(int(n.sum()),device=dev)
    def leaf(self):
        a=int(self.first[-2]);q={k:v[a:] for k,v in self.p.items()};q['alpha']=torch.sigmoid(q['alpha']);return q
    def take(self,ids):
        q={k:v[ids] for k,v in self.p.items()};return q

def ssim(a,b):
    w=torch.tensor([.0010,.0074,.0388,.1129,.1976,.2846,.1976,.1129,.0388,.0074,.0010][1:10],device=dev);w=w/w.sum()
    def blur(x):
        c=x.shape[1];x=F.conv2d(x,w.view(1,1,1,-1).expand(c,1,1,9),groups=c,padding=(0,4));return F.conv2d(x,w.view(1,1,-1,1).expand(c,1,9,1),groups=c,padding=(4,0))
    x=torch.stack([a,b,a*a,b*b,a*b]);m=blur(x.reshape(1,-1,*a.shape[1:])).reshape(5,3,*a.shape[1:])
    va,vb,c=m[2]-m[0]**2,m[3]-m[1]**2,m[4]-m[0]*m[1]
    return ((2*m[0]*m[1]+1e-4)*(2*c+9e-4)/((m[0]**2+m[1]**2+1e-4)*(va+vb+9e-4))).mean()

RATE=dict(xyz=.04,quat=.003,scale=.01,alpha=.04,dc=.008,rest=.0006)
def breathe(start,share):
    """Leave the graphics card free for other programs for part of the time, so the desktop stays smooth."""
    if share:torch.cuda.synchronize();time.sleep(share*(time.perf_counter()-start))
def train(model,cuts,cams,steps,budget=(35000,140000),seed=0,grow=1.,log=None,check=None,pause=0.):
    """pause is the idle time after each step, as a share of the time the step took."""
    rng=np.random.default_rng(seed);P=model.p;N=model.free
    count=torch.zeros(N,device=dev)
    score=torch.zeros(N,device=dev);seen=torch.zeros(N,device=dev)
    leaf=model.leaf();t0=time.time();total=0
    shots=torch.empty((len(cams),3,cams[0].h,cams[0].w),dtype=torch.uint8,pin_memory=True)
    with torch.no_grad():
        for i,c in enumerate(cams):
            at=time.perf_counter();shots[i]=(render(leaf,c).clamp(0,1)*255+.5).byte();breathe(at,pause)
            if i%50==49:print(i+1,'views of',len(cams),flush=True)
    del leaf;torch.cuda.empty_cache();print('references',len(cams),round(time.time()-t0,1),'s',flush=True);t0=time.time()
    # Allocated after the references, which need the most memory on large scans.
    m1={k:torch.zeros_like(P[k][:N]) for k in RATE};m2={k:torch.zeros_like(P[k][:N]) for k in RATE}
    for it in range(steps):
        at=time.perf_counter();i=int(rng.integers(len(cams)));cam=cams[i]
        size=math.exp(rng.uniform(*np.log(budget)))
        pick,used=cuts.plan(cam,size,.5,rng)
        ids=model.ids(pick);own=ids[ids<N];q=model.take(ids)
        sel=(ids<N)
        x={k:q[k].detach().clone().requires_grad_() for k in RATE}
        y=dict(x);y['alpha']=torch.sigmoid(x['alpha'])
        target=shots[i].to(dev,non_blocking=True).float()/255
        img=render(y,cam,grow=grow)
        loss=.8*(img-target).abs().mean()+.2*(1-ssim(img,target))
        loss.backward();total+=loss.item()
        fade=.02**(it/steps) if it>steps*.3 else 1.
        fade=max(fade,.03)
        with torch.no_grad():
            g=x['xyz'].grad[sel].norm(dim=1)*x['scale'][sel].exp().amax(1)
            score[own]+=g;seen[own]+=(g>0);count[own]+=1;n=count[own][:,None]
            for k,lr in RATE.items():
                g=x[k].grad[sel];a=m1[k][own]*.9+.1*g;b=m2[k][own]*.99+.01*g*g
                m1[k][own]=a;m2[k][own]=b
                view=(-1,)+(1,)*(g.dim()-1);nn=n.view(view)
                step=a/(1-.9**nn)/((b/(1-.99**nn)).sqrt()+1e-12)*lr*fade
                if k=='xyz':step=step*x['scale'][sel].exp().mean(1,keepdim=True)
                P[k][own]-=step
            P['scale'][own]=P['scale'][own].clamp(-14,6);P['alpha'][own]=P['alpha'][own].clamp(-5.5,6)
            if it%400==399 and it<steps*.6:
                moved=recycle(model,score,seen,m1,m2,count,rng);score.zero_();seen.zero_()
        breathe(at,pause)
        if it%1000==999:
            print(it+1,'loss',round(total/1000,5),round((it+1)/(time.time()-t0),1),'it/s',check(model) if check and it%4000==3999 else '',flush=True);total=0
    with torch.no_grad():P['quat'][:N]=F.normalize(P['quat'][:N],dim=1)

def recycle(model,score,seen,m1,m2,count,rng):
    """Move nearly invisible splats next to the ones that still change the most, inside the same cell and level."""
    P=model.p;N=model.free;key=model.tier*model.a.cells+model.cell
    use=torch.where(seen>0,score/seen.clamp(min=1),torch.zeros_like(score))
    dead=(P['alpha'][:N,0]<-3.2)&(seen>0)
    # One donor per dead splat: the strongest of its group, then the next one.
    order=torch.argsort(use,descending=True,stable=True);order=order[torch.argsort(key[order],stable=True)]
    gk=key[order];start=torch.searchsorted(gk,gk,right=False);rank=torch.arange(N,device=dev)-start
    d=dead.nonzero()[:,0]
    if not len(d):return 0
    d=d[torch.argsort(key[d],stable=True)];dk=key[d];dr=torch.arange(len(d),device=dev)-torch.searchsorted(dk,dk)
    at=torch.searchsorted(gk,dk)+dr;src=order[at.clamp(max=N-1)]
    ok=(key[src]==dk)&~dead[src]&(use[src]>0);d,src=d[ok],src[ok]
    s=P['scale'][src].exp();shift=torch.randn_like(s)*s*.7
    from_q=F.normalize(P['quat'][src],dim=1);w,v=from_q[:,:1],from_q[:,1:]
    t=2*torch.cross(v,shift,dim=1);shift=shift+w*t+torch.cross(v,t,dim=1)
    for k in P:P[k][d]=P[k][src]
    P['xyz'][d]+=shift;P['xyz'][src]-=shift*.3
    for x in (d,src):P['scale'][x]-=math.log(1.35)
    for k in m1:
        for x in (d,src):m1[k][x]=0;m2[k][x]=0
    count[d]=0;count[src]=0
    return len(d)

def save(model,path,extra={}):
    """Write the same archive with the trained levels replaced. Untouched pages are copied."""
    from concurrent.futures import ThreadPoolExecutor
    a=model.a;P=model.p;blocks=[]
    with a.path.open('rb') as f:
        for l in range(model.trained):
            s,e=int(model.first[l]),int(model.first[l+1])
            q={k:v[s:e].clone() for k,v in P.items()};q['alpha']=torch.sigmoid(q['alpha'])
            rows=pack(q,a.rest);cut=np.r_[0,np.cumsum(a.counts[l])]
            groups=[rows] if l==0 else [rows[cut[i]:cut[i+1]] for i in range(a.cells)]
            with ThreadPoolExecutor(12) as pool:blocks+=list(pool.map(lambda r:zlib.compress(r.T.tobytes(),6),groups))
        h=dict(a.h);keep=1+a.cells*(model.trained-1);h['sizes']=list(map(len,blocks))+h['sizes'][keep:];h.update(extra)
        box=a.boxes.copy();pos=P['xyz'][:model.free].cpu().numpy();cell=model.cell.cpu().numpy()
        lo=box[:,:3].copy();hi=box[:,3:6].copy();np.minimum.at(lo,cell,pos);np.maximum.at(hi,cell,pos)
        box[:,:3],box[:,3:6]=lo,hi;h['boxes']=np.round(box.astype('d'),6).ravel().tolist()
        meta=json.dumps(h,separators=(',',':'),allow_nan=False).encode()
        with Path(path).open('wb') as g:
            g.write(struct.pack('<4sII',b'RGS6',len(meta),zlib.crc32(meta)));g.write(meta)
            for b in blocks:g.write(b)
            f.seek(int(a.start[keep]));
            import shutil;shutil.copyfileobj(f,g,1<<22)
    assert Path(path).stat().st_size==12+len(meta)+sum(h['sizes'])
