"""Calibrated multiview videos and mattes -> colored visual hull -> animated RGS5."""
import argparse
import json
from pathlib import Path
import cv2
import numpy as np
from scipy import ndimage
from scipy.spatial import cKDTree
from skimage.measure import marching_cubes
from rigs2 import layer_ids
from rigs import pack
from temporal import pose_block, references
from surface_codec import octets
from v5_codec import write


def extrinsic(src,k):
    if 'c2w' in src:
        return np.asarray(src['c2w'],dtype=float)
    if 'landmarks' not in src:
        raise ValueError('Provide c2w or calibrated world landmarks')
    marks=np.asarray(src['landmarks'],float)
    if (marks.ndim!=2 or len(marks)<6 or marks.shape[1]!=5 or not np.isfinite(marks).all()
            or np.linalg.matrix_rank(marks[:,:3]-marks[0,:3])<3):
        raise ValueError('Use at least six noncoplanar [X,Y,Z,u,v] calibration points')
    xyz=np.ascontiguousarray(marks[:,:3])
    uv=np.ascontiguousarray(marks[:,3:])
    dist=np.array(src.get('distortion',[0]*5),float)
    ok,rot,pos=cv2.solvePnP(xyz,uv,k,dist)
    if not ok:raise ValueError('Failed camera pose solve')
    r=cv2.Rodrigues(rot)[0]
    reproj=cv2.projectPoints(xyz,rot,pos,k,dist)[0].reshape(-1,2)
    error=float(np.sqrt(np.mean(np.sum((reproj-uv)**2,axis=1))))
    if not np.isfinite(error) or error>src.get('max_reprojection_px',2) or np.any((xyz@r.T+pos.ravel())[:,2]<=0):
        raise ValueError(f'Check calibration landmarks, RMS error {error:.3f} px')
    print(src['video'],'calibration RMS',round(error,3),'px')
    m=np.eye(4)
    m[:3,:3]=r.T
    m[:3,3]=(-r.T@pos).ravel()
    return m


class Camera:
    def __init__(self,src,root,rate,frames):
        self.w,self.h=int(src['width']),int(src['height'])
        k=np.asarray(src['K'],dtype=float)
        m=extrinsic(src,k)
        if (m.shape!=(4,4) or k.shape!=(3,3) or not np.isfinite(m).all() or not np.isfinite(k).all()
            or min(k[0,0],k[1,1])<=0 or not np.allclose(m[3],[0,0,0,1])
            or not np.allclose(m[:3,:3].T@m[:3,:3],np.eye(3),atol=.001) or np.linalg.det(m[:3,:3])<.999
            or not np.allclose(k[2],[0,0,1]) or k[0,1]!=0 or k[1,0]!=0):
            raise ValueError('Expected calibrated OpenCV intrinsics and a rigid camera-to-world matrix')
        self.origin=m[:3,3]
        self.view=dict(c2w=(m@np.diag([1,-1,-1,1])).tolist(),fx=float(k[0,0])*960/min(self.w,self.h))
        self.proj=(m[:3,:3]@k.T).astype('f4')
        self.focal=max(k[0,0],k[1,1])
        self.maps=None
        if 'distortion' in src:
            self.maps=cv2.initUndistortRectifyMap(k,np.array(src['distortion'],float),None,k,
                                                  (self.w,self.h),cv2.CV_32FC1)
        self.streams=[]
        start=src.get('start',0)
        if type(start)!=int or start<0:
            raise ValueError('start must be a nonnegative frame offset')
        if ('mask' in src)==('background' in src):
            raise ValueError('Provide exactly one matte video or empty background image per camera')
        for field in (['video','mask'] if 'mask' in src else ['video']):
            path=root/src[field]
            if not path.is_file():raise ValueError(f'Missing local file {path}')
            v=cv2.VideoCapture(str(path))
            self.streams.append(v)
            actual=[int(v.get(p)) for p in (cv2.CAP_PROP_FRAME_WIDTH,cv2.CAP_PROP_FRAME_HEIGHT)]
            if not v.isOpened() or actual!=[self.w,self.h] or abs(v.get(cv2.CAP_PROP_FPS)-rate)>.005:
                raise ValueError(f'Check frame rate, calibration size and video codec for {path}')
            if int(v.get(cv2.CAP_PROP_FRAME_COUNT))<frames+start:
                raise ValueError(f'Short recording {path}')
            for _ in range(start):
                if not v.grab():raise ValueError(f'Cannot skip to sync point in {path}')
        if 'background' in src:
            self.background=cv2.imread(str(root/src['background']))
            if self.background is None or self.background.shape[:2]!=(self.h,self.w):
                raise ValueError('Background image must match camera resolution')
            self.threshold=src.get('threshold',32)

    def advance(self):
        frames=[v.read()[1] for v in self.streams]
        if any(im is None for im in frames):raise ValueError('Missing synchronized camera frame')
        rgb=frames[0]
        if len(frames)==2:
            mask=cv2.cvtColor(frames[1],cv2.COLOR_BGR2GRAY)
        else:
            mask=(cv2.absdiff(rgb,self.background).max(2)>self.threshold).astype('u1')*255
            mask=cv2.morphologyEx(mask,cv2.MORPH_OPEN,np.ones((3,3),'u1'))
        if self.maps:
            rgb=cv2.remap(rgb,*self.maps,cv2.INTER_LINEAR)
            mask=cv2.remap(mask,*self.maps,cv2.INTER_NEAREST)
        self.image=rgb[:,:,::-1]
        self.mask=mask>127
        if not self.mask.any() or self.mask.all():raise ValueError('Check foreground masks, empty or full frame')
        self.distance=cv2.distanceTransform((~self.mask).astype('u1'),cv2.DIST_L2,3)

    def project(self,p):
        q=(p-self.origin.astype('f4'))@self.proj
        z=q[:,2]
        uv=np.rint(q[:,:2]/np.maximum(z[:,None],1e-5)).astype('i4')
        x,y=uv.T
        ok=(z>0)&(x>=0)&(x<self.w)&(y>=0)&(y<self.h)
        return x.clip(0,self.w-1),y.clip(0,self.h-1),z,ok


def hull(cams,low,extent,grid,tolerance,*,margin=1.5,min_views=None):
    # Subdivide only occupied cells. Coarse masks expand by the projected voxel radius.
    if grid not in (64,128,256,384,512):raise ValueError('Unsupported reconstruction grid')
    n=24 if grid==384 else 32
    cells=np.indices((n,)*3).reshape(3,-1).T
    children=np.indices((2,)*3).reshape(3,-1).T
    while True:
        pitch=extent/n
        p=(low+(cells+.5)*pitch).astype('f4')
        seen=np.zeros(len(p),'i4')
        missed=seen.copy()
        for c in cams:
            x,y,z,ok=c.project(p)
            seen+=ok
            radius=margin if n==grid else 1.5+1.25*c.focal*np.linalg.norm(pitch)/np.maximum(z,.001)
            missed+=ok & (c.distance[y,x]>radius)
        minimum=max(3,len(cams)//2) if min_views is None else min_views
        if not 3<=minimum<=len(cams) or tolerance>minimum-2:
            raise ValueError('Require at least two agreeing silhouettes per voxel')
        cells=cells[(seen>=minimum)&(missed<=tolerance)]
        if len(cells)<8:raise ValueError('Empty hull. Check masks, calibration, offsets and bounds.')
        if n==grid:break
        if len(cells)>900000:raise ValueError('Volume too dense. Reduce grid or tighten the masks.')
        cells=(2*cells[:,None]+children).reshape(-1,3)
        n*=2
    vox=np.zeros((n+2,)*3,dtype=bool)
    vox[tuple((cells+1).T)]=True
    # Suppress tiny isolated artifacts without assuming a single connected subject.
    labels,_=ndimage.label(vox)
    vox &= np.bincount(labels.ravel())[labels]>=8
    field=ndimage.gaussian_filter(vox.astype('f4'),.62)
    if field.max()<.5:raise ValueError('No supported foreground surface')
    p,f,normal,_=marching_cubes(field,.5,allow_degenerate=False)
    return (low+(p-.5)*pitch).astype('f4'),f,unit(normal/pitch).astype('f4'),float(pitch.max())


def unit(v):
    return v/np.maximum(np.linalg.norm(v,axis=-1,keepdims=True),1e-8)


def spatial_order(p):
    # Balanced spatial partitions limit position deltas without assuming tracked IDs.
    idx=np.arange(len(p))
    def split(a,b,axis):
        if b-a<=1:return
        i=(a+b)//2
        part=idx[a:b]
        idx[a:b]=part[np.argpartition(p[part,axis],i-a)]
        split(a,i,(axis+1)%3)
        split(i,b,(axis+1)%3)
    split(0,len(p),0)
    return idx


def reconstruct(cams,low,extent,grid,count,tolerance):
    verts,faces,normals,pitch=hull(cams,low,extent,grid,tolerance)
    tri=verts[faces]
    areas=np.linalg.norm(np.cross(tri[:,1]-tri[:,0],tri[:,2]-tri[:,0]),axis=1)*.5
    rng=np.random.default_rng(411)
    # Stratified area sampling on the reconstructed surface.
    indices=np.searchsorted(np.cumsum(areas,dtype='f8'),(np.arange(count)+rng.random(count))*areas.sum(dtype='f8')/count)
    weights=rng.exponential(size=(count,3))
    weights=(weights/weights.sum(1,keepdims=True)).astype('f4')
    p=(tri[indices]*weights[:,:,None]).sum(1)
    n=unit((normals[faces[indices]]*weights[:,:,None]).sum(1))
    colors=np.zeros_like(p)
    confidence=np.zeros((count,1),'f4')
    for c in cams:
        x,y,z,ok=c.project(verts)
        depth=np.full((c.h,c.w),np.inf,'f4')
        np.minimum.at(depth,(y[ok],x[ok]),z[ok])
        k=int(np.clip(np.ceil(c.focal*pitch/np.median(z[ok])),1,8)) if ok.any() else 1
        depth=cv2.erode(depth,np.ones((2*k+1,2*k+1),'u1'))
        x,y,z,ok=c.project(p)
        incidence=(unit(c.origin-p)*n).sum(1)
        valid=ok & c.mask[y,x] & (z<=depth[y,x]+pitch*2.8)
        w=(valid*np.maximum(incidence,0)**3)[:,None]
        colors+=w*c.image[y,x]
        confidence+=w
    seen=confidence[:,0]>.005
    if seen.mean()<.2:raise ValueError('Insufficient visible colors. Check camera axes and coverage.')
    colors[seen]/=confidence[seen]
    if not seen.all():
        nearest=cKDTree(p[seen]).query(p[~seen])[1]
        colors[~seen]=colors[seen][nearest]
    radius=.85*np.sqrt(areas.sum()/count)
    order=spatial_order(p)
    return p[order],n[order],colors[order]/255,radius,float(seen.mean())


def encode(samples,rate,path,name,cams):
    # Three support vertices give each sample its own local tangent frame.
    frames=len(samples)
    count=len(samples[0][0])
    ids=np.random.default_rng(51).permutation(count)
    poses=[];colors=[]
    for p,n,c,r,_ in samples:
        p,n,c=p[ids],n[ids],c[ids]
        x=unit(np.cross(n,np.eye(3)[np.abs(n).argmin(1)]))
        y=np.cross(n,x)
        length=np.sqrt(2)*r/.79
        pts=np.stack([p,p+x*length,p+y*length],1).reshape(-1,3)
        poses.append((pts,np.repeat(octets(n),3,axis=0)))
        colors.append(np.where(c<=.04045,c/12.92,((c+.055)/1.055)**2.4))
    low=np.min([p.min(0) for p,_ in poses],0)
    high=np.max([p.max(0) for p,_ in poses],0)
    step=np.maximum(high-low,1e-6)/65535
    x=np.array([np.column_stack([np.rint((p-low)/step),normal]) for p,normal in poses],dtype='i4')
    layers=layer_ids(count)
    attr=np.zeros((count,11+3*frames),'u1')
    attr[:,:6]=np.arange(3*count,dtype='<u2').reshape(count,3).view('u1')
    attr[:,6]=255
    attr[:,8]=16
    rgb=np.rint(np.sqrt(np.clip(colors,0,1))*255).astype('u1').transpose(1,0,2).copy()
    rgb[:,:,0]-=rgb[:,:,1]
    rgb[:,:,2]-=rgb[:,:,1]
    rgb[:,1:]=rgb[:,1:]-rgb[:,:1]
    attr[:,11:]=rgb.reshape(count,-1)
    blocks=[pack(np.zeros((6,3),'u1'))]+[pack(attr[l]) for l in layers]
    parent=np.maximum(0,np.arange(count*3)-1)
    blocks.append(pack((np.arange(count*3)-parent).astype('<u2')))
    span=8
    blocks.extend(pose_block(x,i,ref,parent) for i,ref in enumerate(references(frames,span)))
    views=[dict(name=f'Pose {i+1:02d}',**cam.view) for i,cam in enumerate(cams)]
    meta=dict(width=960,height=960,cameras=views,center=((low+high)/2).tolist(),radius=float(np.linalg.norm(high-low)*.5),
              orbitScale=2.25,frames=frames,fps=rate,name=name,count=count,divisionScale=16,span=span,
              vertices=count*3,keyframes=list(range(frames)),atlas=[6,1,1],ambient=[[0,0,0]]*6,
              layers=list(map(len,layers)),low=low.tolist(),step=step.tolist())
    write(path,meta,blocks,np.tile(np.array([128,128,0,241],'u1'),(count,1)))


def run(manifest,path):
    spec=json.loads(manifest.read_text('utf8'))
    frames,rate,count,grid=spec['frames'],spec['fps'],spec.get('splats',20000),spec.get('grid',128)
    tolerance=spec.get('allowed_misses',0)
    extent=np.asarray(spec['size'],float)
    low=np.asarray(spec['center'],float)-extent/2
    if (extent.shape!=(3,) or low.shape!=(3,) or not np.isfinite(extent+low).all() or min(extent)<=0
        or not 1<=frames<=240 or not 0<rate<=240 or not 8<=count<=21845 or grid not in (64,128,256)
        or len(spec['cameras'])<3 or not 0<=tolerance<len(spec['cameras'])//2):
        raise ValueError('Check bounds, recording length, camera count, tolerance, grid or splat budget')
    if path.exists() or path.with_suffix('.html').exists() or path.with_suffix('.capture.json').exists() or path.suffix!='.rigs':
        raise ValueError('Choose an unused .rigs output path')
    path.parent.mkdir(parents=True,exist_ok=True)
    cams=[];samples=[]
    try:
        for camera in spec['cameras']:
            cams.append(Camera(camera,manifest.parent,rate,frames))
        if np.linalg.matrix_rank(np.diff([c.origin for c in cams],axis=0),tol=1e-5)<2:
            raise ValueError('Need cameras surrounding the subject')
        for t in range(frames):
            for c in cams:c.advance()
            sample=reconstruct(cams,low,extent,grid,count,tolerance)
            samples.append(sample)
            print(f'Frame {t+1}/{frames}, direct color coverage {sample[-1]:.1%}',flush=True)
    finally:
        for c in cams:
            for stream in c.streams:stream.release()
    encode(samples,rate,path,spec.get('name','Recorded volume'),cams)
    stats=dict(cameras=len(cams),frames=frames,splats=count,direct_color_fraction=[s[-1] for s in samples],bytes=path.stat().st_size)
    path.with_suffix('.capture.json').write_text(json.dumps(stats,indent=2))
    print(path,stats['bytes'])

if __name__=='__main__':
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('manifest',type=Path)
    parser.add_argument('output',type=Path)
    args=parser.parse_args()
    run(args.manifest,args.output)
