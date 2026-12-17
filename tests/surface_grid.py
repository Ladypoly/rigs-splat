import numpy as np, cv2
from pathlib import Path
out=Path('outputs/Surface/grid')
frames=[11,431,1007,1583]
def im(file):
    return cv2.imread(str(file)).astype('f')
def grad(a):
    g=cv2.cvtColor(a,cv2.COLOR_BGR2GRAY)
    return cv2.magnitude(cv2.Sobel(g,-1,1,0),cv2.Sobel(g,-1,0,1))
refs=[im(f'outputs/Residency/Haus-ref{f}.png') for f in frames]
y,x=np.ogrid[:824,:750]
center=(x-374.5)**2+(y-411.5)**2<(412*np.tan(np.deg2rad(12)))**2
def compare(i,j):
    results=[]
    for f,ref in zip(frames,refs):
        a=im(out/f'v{i}-{j}-{f}.png')
        d=(a-ref)**2
        results.append([d.mean(),d[center].mean(),abs(grad(a)-grad(ref)).mean(),grad(a).mean()])
    full,mid,edge,sharp=np.mean(results,axis=0)
    return np.round([10*np.log10(65025/full),10*np.log10(65025/mid),edge,sharp],3)
for i in range(9):
    print(i,compare(i,0),compare(i,1),compare(i,2),compare(i,3),compare(i,4),compare(i,5))
