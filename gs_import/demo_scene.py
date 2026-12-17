"""Generate a small, redistributable spatial RGS6 test scene with NumPy."""
import json,struct,zlib
from pathlib import Path
import numpy as np

def generate(dest):
    # 1,250 patches across a patterned floor and three walls. Each patch
    # stores independent levels, so changing angle exercises real page reads.
    patches=[]
    def plane(origin,u,v,n,m):
        for j in range(m):
            for i in range(n):
                patches.append((np.array(origin)+i*u+j*v,u,v,i,j))
    x,y,z=np.eye(3)*.65
    plane([-12,0,-13],x,z,30,20)
    plane([-12,0,0],x,y,30,10)
    plane([-12,0,-13],z,y,20,10)
    plane([7.5,0,-9.75],z,y,15,10)
    n=len(patches)
    assert n==1250
    sizes=[(8,5),(16,10),(24,15),(32,20)]
    boxes=[];counts=[];pages=[]
    for level,(nx,ny) in enumerate(sizes):
        u,v=np.meshgrid((np.arange(nx)+.5)/nx,(np.arange(ny)+.5)/ny)
        uv=np.stack((u.ravel(),v.ravel()),axis=1)
        rows=[]
        for origin,a,b,i,j in patches:
            xyz=(origin+uv[:,:1]*a+uv[:,1:]*b)*[1,-1,1]
            if level==0:
                center=(origin+.5*(a+b))*[1,-1,1]
                boxes.extend([*(center-.5),*(center+.5),*center,.92])
            # xyz32, quaternion16, log scale, opacity, DC and 24 SH2 values.
            raw=np.zeros((len(uv),84),'u1')
            raw[:,:12]=xyz.astype('<f4').view('u1')
            q=[1,0,0,0] if a[0] and b[1] else ([.7071,.7071,0,0] if a[0] else [.7071,0,.7071,0])
            raw[:,12:20]=np.rint(np.array(q)*32767).astype('<i2').view('u1')
            attr=raw[:,20:].view('<f2')
            attr[:,:3]=np.log([.46/nx,.46/ny,.006])
            attr[:,3]=.92
            tone=.76+.12*((i+j)%2)+.07*np.cos(uv[:,0]*12.566)*np.sin(uv[:,1]*12.566)
            color=[.42,.58,.61] if b[2] else ([.97,.64,.34] if i%5==1 or j==7 else [.48,.75,.73])
            attr[:,4:7]=(tone[:,None]*color-.5)/.28209479
            counts.append(len(raw))
            if level:pages.append(zlib.compress(raw.T.tobytes(),2))
            else:rows.append(raw)
        if level==0:pages.append(zlib.compress(np.concatenate(rows).T.tobytes(),2))
    h=dict(profile='spatial-gs-1',sourceCount=sum(counts[-n:]),rest=24,frames=1,fps=1,center=[0,0,0],radius=24,
           sizes=list(map(len,pages)),counts=counts,cells=n,boxes=boxes,space='PLY',codec='zlib-planes')
    meta=json.dumps(h,separators=(',',':'),allow_nan=False).encode()
    dest.parent.mkdir(parents=True,exist_ok=True)
    with dest.open('wb') as f:
        f.write(struct.pack('<4sII',b'RGS6',len(meta),zlib.crc32(meta)))
        f.write(meta)
        for block in pages:f.write(block)
    print(dest,dest.stat().st_size)
if __name__=='__main__':
    generate(Path(__file__).resolve().parents[1]/'outputs/Demo/Courtyard.rigs')
