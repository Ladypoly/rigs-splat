"""Include the distant sky samples within the pinned 50k budget. Zero upgrades for the far cell."""
from surface import *
from surface_far import shell
sky=shell(Path('outputs/Residency/Church-Spatial.rigs'))
with (out/'Church-Surface.rigs').open('rb') as f:
    h=json.loads(f.read(struct.unpack('<4sII',f.read(12))[1]))
    cells=h['cells']; sizes=h['sizes']
    p=np.frombuffer(zlib.decompress(f.read(sizes[0])),'u1').reshape(84,-1).T
    counts=np.array(h['counts']).reshape(4,cells)
    keep=np.ones(len(p),bool)
    # Discard the lowest contribution proxies in oversized cells first.
    boxes=np.array(h['boxes']).reshape(-1,10)
    attr=p[:,20:34].copy().view('<f2').astype('f')
    xyz=p[:,:12].copy().view('<f4')
    start=np.r_[0,np.cumsum(counts[0])]
    importance=attr[:,3]*np.clip(np.exp(np.sort(attr[:,:3])[:,1:].sum(1))/(.01+np.sum(xyz*xyz,1)),1e-8,.004)
    importance[np.linalg.norm(xyz,axis=1)>42]*=.06
    losing=[]
    for i in range(cells):
        lo,hi=start[i:i+2]
        discard=np.argsort(importance[lo:hi])[:max(1,(hi-lo)//3)]+lo
        losing.extend(discard)
    losing=np.array(losing)
    keep[losing[np.argsort(importance[losing])[:len(sky)]]]=False
    counts[0]=np.add.reduceat(keep.astype(int),start[:-1])
    counts=np.column_stack([counts,[len(sky),0,0,0]])
    assert counts[0].sum()==50000 and counts[3].sum()==h['sourceCount']
    h['counts']=counts.flatten().tolist()
    h['cells']+=1
    h['boxes']+=[-160,-160,-160,160,50,160,0,-130,0,260]
    base=pack(np.concatenate([p[keep],sky]))
    empty=zlib.compress(b'')
    h['sizes']=[len(base)]
    for j in range(3):h['sizes']+=sizes[1+j*cells:1+(j+1)*cells]+[len(empty)]
    meta=json.dumps(h,separators=(',',':'),allow_nan=False).encode()
    with (out/'Church-Fine.rigs').open('wb') as g:
        g.write(struct.pack('<4sII',b'RGS6',len(meta),zlib.crc32(meta)));g.write(meta);g.write(base)
        for j in range(3):
            for size in sizes[1+j*cells:1+(j+1)*cells]:
                data=f.read(size)
                assert len(data)==size
                g.write(data)
            g.write(empty)
        assert not f.read(1) and g.tell()==12+len(meta)+sum(h['sizes'])
        print(g.tell())
