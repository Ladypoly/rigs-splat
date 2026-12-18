"""Sample the distant field in all directions around a scan, without route images."""
import numpy as np,struct,json,zlib
from pathlib import Path
from scipy.spatial.transform import Rotation
from haus_reference import draw
from scipy.ndimage import gaussian_filter
out=Path('outputs/Surface')
def shell(src,k=1536,near=42,rad=130):
    dest=out/(src.stem+'-far.npy')
    if dest.exists():return np.load(dest)
    with src.open('rb') as f:
        meta=json.loads(f.read(struct.unpack('<4sII',f.read(12))[1]))
        assert meta['rest']==24
        c=meta['cells'];off=f.tell()+np.r_[0,np.cumsum(meta['sizes'])]
        boxes=np.array(meta['boxes']).reshape(c,-1)
        rows=[]
        for i in np.flatnonzero(np.linalg.norm(np.maximum(abs(boxes[:,:3]),abs(boxes[:,3:6])),axis=1)>near):
            b=1+2*c+i;f.seek(off[b])
            a=np.frombuffer(zlib.decompress(f.read(meta['sizes'][b])),'u1').reshape(84,-1).T
            xyz=a[:,:12].copy().view('<f4')
            a=a[np.linalg.norm(xyz,axis=1)>near]
            rows.append(np.c_[a[:,:12].copy().view('<f4'),a[:,12:20].copy().view('<i2').astype('f')/32767,a[:,20:34].copy().view('<f2'),a[:,36:].copy().view('<f2')])
    a=np.concatenate(rows).astype('f')
    print('far samples',len(a),flush=True)
    j=np.arange(k)
    y=(j+.5)/k*1.17-.17
    phi=j*2.39996323
    r=np.sqrt(1-y*y)
    u=np.c_[np.sin(phi)*r,-y,np.cos(phi)*r]
    colors=np.zeros((k,3))
    for axis in range(3):
        for sign in [-1,1]:
            forward=sign*np.eye(3)[axis]
            ids=np.flatnonzero((np.argmax(abs(u),axis=1)==axis)&(u[:,axis]*sign>0))
            if not len(ids):continue
            local=np.array([np.roll(forward,1),np.roll(forward,2),forward])
            d=a[:,:3]@forward
            visible=np.flatnonzero(d>0)
            order=visible[np.argsort(-d[visible])]
            image=draw(a,order,np.zeros(3),local,384,384,90)
            rgb=gaussian_filter(image.astype('f')/255,(3,3,0))
            xy=u[ids]@local.T
            uv=np.clip((192*(1+xy[:,:2]/xy[:,2:])).astype(int),0,383)
            colors[ids]=rgb[uv[:,1],uv[:,0]]
    tangent=np.cross(u,[0,1,0]);tangent/=np.linalg.norm(tangent,axis=1,keepdims=True)
    q=Rotation.from_matrix(np.stack([tangent,np.cross(u,tangent),u],axis=2)).as_quat()[:,[3,0,1,2]]
    result=np.zeros((k,84),'u1')
    result[:,:12]=(u*rad).astype('<f4').view('u1')
    result[:,12:20]=np.rint(q*32767).astype('<i2',order='C').view('u1')
    sigma=rad*np.sqrt(7.35/k)*.79
    value=np.c_[np.tile(np.log([sigma,sigma,.2]),(k,1)),np.full(k,.99),(colors-.5)/.28209479]
    result[:,20:34]=value.astype('<f2').view('u1')
    np.save(dest,result)
    print('far mean',colors.mean(axis=0))
    return result
if __name__=='__main__':shell(Path('outputs/Residency/Church-Spatial.rigs'))
