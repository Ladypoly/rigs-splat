"""Independent 90-degree left-eye CPU reference from source data for the Quest replay."""
import os,sys,json,struct,tempfile,zipfile
from pathlib import Path
import cv2,numpy as np
from scipy.spatial.transform import Rotation
sys.path.insert(0,'tools/gs_import')
from haus_reference import read,draw
from scan_archives import lioness
out=Path('outputs/QuestSilk')
def axes(yaw,pitch=0):
    return Rotation.from_euler('YX',[yaw,pitch],degrees=True).as_matrix()
def unit(x):
    return x/np.linalg.norm(x)
def pose(scene,t):
    from numpy import sin,cos
    if scene=='Church':
        progress=.5-.5*cos(t*2*np.pi/25)
        pos=np.array([-8.1,2.2,-9.5])+[12*progress,.12*sin(1.35*t),3.7*progress+1.6*sin(.84*t)]
        rot=axes(15+27*sin(t*1.22)-38*progress,-15.5+7*sin(t*1.75))
        scale=.24
    elif scene=='Haus':
        start=np.array([-2,1,3.4641])
        f=unit(np.array([.5,.5,0])-start)
        right=unit(np.cross([0,1,0],f))
        base=np.stack([right,np.cross(f,right),f],axis=1)
        pos=start+base@np.array([1.05*sin(t*.84),.19*sin(t*1.35),.74*(1-cos(t*.83))])
        rot=base@axes(27*sin(t*1.22)+14*sin(t*.54),9*sin(t*1.75))
        scale=1
    else:
        with open('outputs/Motion/scans/lioness.rigs','rb') as f:
            n=struct.unpack('<4sII',f.read(12))[1];info=json.loads(f.read(n))
        scale=.094*5.9/info['radius']
        rot=axes(19+65*sin(.63*t)+8*sin(t*1.6)).T
        shift=np.array([.075*sin(1.7*t),.05*sin(.9*t),1.05-.16*(1-cos(.88*t))])
        pos=np.array(info['center'])*[1,-1,1]-rot@shift/scale
    return (pos-.032*rot[:,0]/scale)*[1,-1,1],rot.T*[[1],[-1],[1]]*[1,-1,1]
def render(scene,a):
    for frame in (0,24,48):
        for j,start in enumerate((0,5.4,13.6)):
            target=out/f'ref{scene}-{j}-{frame}.png'
            if target.is_file():continue
            eye,view=pose(scene,start+frame/72)
            depth=np.zeros(len(a),'f')
            for k in range(0,len(a),250000):
                u,v,d=(a[k:k+250000,:3]-eye).dot(view.T).T
                depth[k:k+len(d)]=np.where((d>.01)&(abs(u)<1.35*d)&(abs(v)<1.35*d),d,0)
            ids=np.flatnonzero(depth)
            order=ids[np.argsort(-depth[ids])]
            pic=draw(a,order,eye,view,824,750,90)
            assert pic.std()>5 and cv2.imwrite(str(target),pic[:,:,::-1])
            print(target,len(ids),flush=True)
def ply(path):
    x=read(path)
    try:
        # PLY property order and the optional normals differ across the two sources.
        a=np.zeros((len(x),62),'f')
        for index,key in enumerate(['x','y','z',None,None,None]+[f'f_dc_{i}' for i in range(3)]+[f'f_rest_{i}' for i in range(45)]+['opacity']+[f'scale_{i}' for i in range(3)]+[f'rot_{i}' for i in range(4)]):
            if key:a[:,index]=x[key]
        return a
    finally:
        x._mmap.close()
if __name__=='__main__':
    render('Church',np.load('outputs/Overdraw/church.npy',mmap_mode='r'))
    render('Haus',ply(Path(sys.argv[1])))
    with tempfile.TemporaryDirectory(dir=out) as folder,zipfile.ZipFile(sys.argv[2]) as z:
        src,n=lioness(z,Path(folder))
        render('Lioness',ply(src))
