"""Pick held-out close cameras on Haus and render the full scan from them."""
import sys;sys.path.insert(0,'tools/gs_import')
from refine_scans import *
a=Archive('outputs/Spatial/Haus-Spatial.rigs');rows=a.level(a.levels-1);q=unpack(rows,a.rest)
solid=q['xyz'][q['alpha'][:,0]>.5];rng=np.random.default_rng(99);out=[]
while len(out)<8:
    e=np.array([-2,1,3.4641])+[rng.uniform(-2.5,2.5),rng.uniform(-.7,.3),rng.uniform(-2.5,2.5)];yaw,pitch=rng.uniform(-180,180),rng.uniform(5,45);R=axes(yaw,pitch)
    p=(solid-torch.tensor(e*FLIP,dtype=torch.float32,device=dev))
    if (p.norm(dim=1)<.25).sum()>30:continue
    d=torch.tensor((R.T*[[1],[-1],[1]]*[1,-1,1])[2],dtype=torch.float32,device=dev);z=p@d;side=(p-z[:,None]*d).norm(dim=1)
    front=z[(z>.1)&(side<.25*z)]
    if len(front)<3000 or not .5<float(front.kthvalue(len(front)//20+1)[0])<1.0:continue
    cam=Camera((e-.032*R[:,0])*FLIP,R.T*[[1],[-1],[1]]*[1,-1,1])
    with torch.no_grad():im=(render(q,cam).clamp(0,1).permute(1,2,0).cpu().numpy()[:,:,::-1]*255+.5).astype('u1')
    if gradient(im).mean()<6:continue
    cv2.imwrite(f'outputs/Refine/close-ref-{len(out)}.png',im);out.append([*e,yaw,pitch])
np.savetxt('outputs/Refine/close.txt',np.array(out),fmt='%.6f')
cv2.imwrite('outputs/Refine/close-refs.png',np.vstack([np.hstack([cv2.resize(cv2.imread(f'outputs/Refine/close-ref-{i}.png'),None,fx=.5,fy=.5) for i in range(j,j+4)]) for j in (0,4)]))
