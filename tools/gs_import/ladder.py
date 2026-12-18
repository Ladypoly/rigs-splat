"""Insert levels between the existing ones of a spatial archive. New levels start as the strongest splats of
the next finer level, slightly enlarged. Run refine_scans.py on the result before using it."""
import json,struct,sys,zlib
from pathlib import Path
from concurrent.futures import ThreadPoolExecutor
import numpy as np
from refine import Archive

def insert(source,dest,totals):
    a=Archive(source);old=a.counts.sum(1).tolist();levels=[a.level(l) for l in range(a.levels)]
    names=sorted(set(old)|set(totals));tiers=[];counts=[];blocks=[]
    for n in names:
        if n in old:
            l=old.index(n);c=a.counts[l];rows=levels[l];tiers.append(l)
        else:
            hi=int(np.searchsorted(old,n));lo=hi-1;up,down=a.counts[hi],a.counts[lo]
            # Geometric mean per cell, then scaled so the level has exactly n splats.
            f=np.log(n/old[lo])/np.log(old[hi]/old[lo])
            want=np.exp((1-f)*np.log(np.maximum(down,.5))+f*np.log(np.maximum(up,.5)));want*=n/want.sum()
            c=np.clip(np.rint(want).astype(int),down,up)
            while c.sum()!=n:
                d=n-int(c.sum());ok=np.flatnonzero(c<up if d>0 else c>down);ok=ok[np.argsort(-c[ok],kind='stable')][:abs(d)];c[ok]+=np.sign(d)
            src=levels[hi];h=src[:,20:28].copy().view('<f2').astype('f');s=np.sort(h[:,:3],1);power=h[:,3]*np.exp(np.clip(s[:,1]+s[:,2],-30,10))
            at=np.r_[0,np.cumsum(up)];rows=[]
            for i in range(a.cells):
                k=np.sort(at[i]+np.argsort(-power[at[i]:at[i+1]],kind='stable')[:c[i]]);r=src[k].copy()
                if c[i] and c[i]<up[i]:
                    z=r[:,20:26].copy().view('<f2').astype('f')+.4*np.log(up[i]/c[i]);r[:,20:26]=z.astype('<f2').view('u1')
                rows.append(r)
            rows=np.concatenate(rows);tiers.append(3 if hi==4 else hi)  # the last class is reserved for the original splats
        assert len(rows)==n==c.sum();counts.append(c)
        cut=np.r_[0,np.cumsum(c)];groups=[rows] if n==names[0] else [rows[cut[i]:cut[i+1]] for i in range(a.cells)]
        with ThreadPoolExecutor(12) as pool:blocks.append(list(pool.map(lambda r:zlib.compress(r.T.tobytes(),2),groups)))
        print('level',n,'tier',tiers[-1],'MB',round(sum(map(len,blocks[-1]))/1e6,1),flush=True)
    h=dict(a.h);h.update(levels=len(names),tiers=tiers,counts=np.concatenate(counts).tolist(),sizes=[len(b) for q in blocks for b in q])
    meta=json.dumps(h,separators=(',',':')).encode()
    with Path(dest).open('wb') as g:
        g.write(struct.pack('<4sII',b'RGS6',len(meta),zlib.crc32(meta)));g.write(meta)
        for q in blocks:
            for b in q:g.write(b)
if __name__=='__main__':insert(sys.argv[1],sys.argv[2],list(map(int,sys.argv[3:])))
