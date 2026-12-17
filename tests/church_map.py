from pathlib import Path
import numpy as np,zipfile
import matplotlib.pyplot as plt
out=Path('outputs/Overdraw')
with zipfile.ZipFile(Path.home()/'Downloads/Church ruin (24M SH2).zip') as z,z.open('scene.ply') as f:
    a=np.lib.format.open_memmap(out/'church.npy',mode='w+',dtype='<f4',shape=(23925644,38))
    head=f.read(z.getinfo('scene.ply').file_size-a.nbytes)
    for j in range(0,len(a),250000):
        part=a[j:j+250000]
        assert f.readinto(part)==part.nbytes
x,y,z=a[::12,:3].T
fig,ax=plt.subplots(1,2,figsize=(12,6))
for t,k in zip(ax,[z,-y]):
    t.hist2d(x,k,bins=440,range=[[-18,18],[-18,18]],norm='log')
    t.grid(alpha=.3); t.set_aspect('equal')
plt.tight_layout()
plt.savefig(out/'plan.png')
