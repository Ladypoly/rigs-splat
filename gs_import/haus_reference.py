"""Independent offline CPU reference from the original Gaussian PLY, without runtime LOD."""
import numpy as np, math, sys
from pathlib import Path
from PIL import Image
from numba import njit
from convert import read

@njit
def smooth(a,b,v):
    t=min(1.,max(0.,(v-a)/(b-a)))
    return t*t*(3-2*t)

@njit
def draw(data,order,cam,view,size=576,width=0,fov=62):
    if not width:width=size
    rgb=np.zeros((size,width,3),dtype=np.float32)
    f=.5*size/math.tan(.5*fov*math.pi/180)
    church=data.shape[1]==38
    for i in order:
        row=data[i]
        p=row[:3].astype(np.float64)-cam
        u,v,d=view@p
        if d<=.01 or abs(u)>d*1.35 or abs(v)>d*1.35: continue
        k0=7 if church else 55
        sx,sy,sz=math.exp(row[k0]),math.exp(row[k0+1]),math.exp(row[k0+2])
        near=max(.01,4*max(sx,sy))
        if d<=near:continue
        q0=3 if church else 58
        w,x,y,z=row[q0:q0+4]/np.linalg.norm(row[q0:q0+4])
        rot=np.array([[1-2*(y*y+z*z),2*(x*y-z*w),2*(x*z+y*w)],
                      [2*(x*y+z*w),1-2*(x*x+z*z),2*(y*z-x*w)],
                      [2*(x*z-y*w),2*(y*z+x*w),1-2*(x*x+y*y)]],dtype=np.float64)
        rot[:,0]*=sx;rot[:,1]*=sy;rot[:,2]*=sz
        dx=((view[0]-view[2]*(u/d))@rot)*(f/d)
        dy=((view[1]-view[2]*(v/d))@rot)*(f/d)
        a=math.sqrt(dx@dx+.25)
        b=(dx@dy)/a;c=math.sqrt(max(.25,dy@dy+.25-b*b))
        extent=max(a,math.sqrt(b*b+c*c))/min(width,size)
        if extent>=.15:continue
        opacity=row[10] if church else 1/(1+math.exp(-row[54]))
        alpha=smooth(near,near*1.5,d)*(1-smooth(.085,.15,extent))*opacity
        if alpha<.0039:continue
        cx=(width-1)*.5+f*u/d;cy=(size-1)*.5+f*v/d
        x0=max(0,math.ceil(cx-3*a));x1=min(width,math.floor(cx+3*a)+1)
        if x1<=x0 or cy+3*(abs(b)+c)<0 or cy-3*(abs(b)+c)>size-1:continue
        x,y,z=p/np.linalg.norm(p)
        sh=np.array([-.488602512*y,.488602512*z,-.488602512*x,1.09254843*x*y,-1.09254843*y*z,
            .315391565*(3*z*z-1),-1.09254843*x*z,.546274215*(x*x-y*y),-.59004359*y*(3*x*x-y*y),
            2.89061144*x*y*z,-.45704580*y*(5*z*z-1),.37317633*z*(5*z*z-3),-.45704580*x*(5*z*z-1),
            1.44530572*z*(x*x-y*y),-.59004359*x*(x*x-3*y*y)])
        col=np.zeros(3)
        for k in range(3):
            dc=11 if church else 6
            rest=8 if church else 15
            val=.5+.2820947918*row[dc+k]
            for j in range(rest):val+=sh[j]*row[dc+3+k*rest+j]
            col[k]=min(1.,max(0.,val))
        for px in range(x0,x1):
            t=(px-cx)/a
            mid=cy+t*b
            for py in range(max(0,math.ceil(mid-3*c)),min(size,math.floor(mid+3*c)+1)):
                q=(py-mid)/c
                al=alpha*math.exp(-.5*(q*q+t*t))
                if al>.0039:
                    for k in range(3):rgb[py,px,k]+=al*(col[k]-rgb[py,px,k])
    return (rgb*255+.5).astype(np.uint8)

def main(path,size=576):
    out=Path('outputs/Spatial/reference' if size==576 else f'outputs/Motion/detail/ref{size}');out.mkdir(parents=True,exist_ok=True)
    table=read(path)
    assert len(table)==3000000 and table.dtype.itemsize==248 and table.dtype.names[54]=='opacity'
    points=np.array(table.view('<f4').reshape(-1,62))
    for i,(eye,target) in enumerate([([-2,1,3.4641],[.5,.5,0]),([0,1,4],[1.25,.5,0]),([0,0,0],[0,0,1])]):
        pos=np.array(eye,dtype=float);f=np.array(target)-pos;f/=np.linalg.norm(f)
        right=np.cross([0,1,0],f);right/=np.linalg.norm(right)
        view=np.array([right,-np.cross(f,right),f])*[1,-1,1]
        cam=pos*[1,-1,1]
        depth=(points[:,:3]-cam)@view[2]
        order=np.argsort(-depth)
        im=draw(points,order,cam,view,size)
        Image.fromarray(im).save(out/f'{i}.png')
        print(i,im.mean(),flush=True)
if __name__=='__main__':main(Path(sys.argv[1]),int(sys.argv[2]) if len(sys.argv)>2 else 576)
