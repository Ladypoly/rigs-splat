"""RGS3 surface samples, angular light probe atlas and independently addressable deformation frames."""
import json
import numpy as np
from pathlib import Path
from rigs import HEADER,pack,unpack,write_blocks,Reader
from rigs2 import layer_ids
from surface_model import ROOT,Model,read,interp
from progress import report


def octets(n):
    v=n[:,:2]/np.abs(n).sum(1,keepdims=True).clip(1e-10)
    v=np.where(n[:,2:]<0,(1-np.abs(v[:,::-1]))*np.where(v<0,-1,1),v)
    return np.rint(127.5*(v+1)).clip(0,255).astype('u1')


def encode(root,target,model=None,fit_path=None):
    m=model or Model(root)
    info=read(root/'info.json')
    fit=np.load(fit_path or root/'budget.npz')
    count=len(fit['face'])
    if not 8<=count<=200000:
        raise ValueError('Final clip must have at most 200,000 splats')
    assert m.p.shape[1]<=65535
    levels=layer_ids(count)
    # Triangle indices, barycentric UV, number of edge divisions, material and local gain.
    key=info['train']
    rgb=np.rint(np.sqrt(fit['colors'].clip(0,1))*255).astype('u1')
    attr=np.empty((count,11+3*len(key)),'u1')
    attr[:,:6]=m.f[fit['face']].astype('<u2').view('u1')
    attr[:,6:8]=fit['uv'][:,:2]
    attr[:,8]=fit['div']
    attr[:,9]=fit['materials']
    attr[:,10]=np.rint(fit['gains']*128)
    attr[:,11:]=rgb.transpose(1,0,2).reshape(count,-1)
    atlas=fit['atlas']
    tex=np.rint(np.sqrt(atlas.clip(0,6)/6)*255).astype('u1')
    blocks=[pack(tex.reshape(-1,3))]
    for ids in levels:
        blocks.append(pack(attr[ids]))
    low=m.p.min((0,1)).astype(float)
    step=(m.p.max((0,1))-low)/65535
    for i,xyz in enumerate(m.p):
        if i%18==0:
            report('Encoding animated surfaces',f'Pose {i+1} of {len(m.p)} · {count:,} surface-bound splats and six fitted light maps.')
        pos=np.rint((xyz-low)/step).astype('<u2')
        pos[1:]=pos[1:]-pos[:-1]
        blocks.append(pack(np.column_stack([pos.view('u1'),octets(m.normals[i])])))
    v2=Reader('outputs/Progressive/Perch.rigs').meta
    meta={k:v2[k] for k in ('width','height','cameras','radius','orbitScale','center','frames','fps')}
    meta.update(name='Tree creature',count=count,divisionScale=16,vertices=m.p.shape[1],keyframes=key,atlas=list(atlas.shape[:3]),
                ambient=atlas.reshape(6,5,*atlas.shape[1:]).mean((1,2,3)).tolist(),
                layers=list(map(len,levels)),low=low.tolist(),step=step.tolist())
    write_blocks(target,meta,blocks,3)
    print(target,target.stat().st_size,meta['layers'],meta['sizes'][:6],flush=True)


def decode_positions(path,frames):
    """Read centers from the actual delivered payload, independent of the browser."""
    with Path(path).open('rb') as f:
        magic,n,crc=HEADER.unpack(f.read(12))
        import zlib
        text=f.read(n)
        assert magic==b'RGS3' and zlib.crc32(text)==crc
        m=json.loads(text)
        offsets=np.r_[0,np.cumsum(m['sizes'])]+n+12
        def block(i,count,stride):
            f.seek(int(offsets[i]))
            return unpack(f.read(m['sizes'][i]),count,stride)
        attr=np.empty((m['count'],11+3*len(m['keyframes'])),'u1')
        for j,ids in enumerate(layer_ids(m['count'])):
            attr[ids]=block(1+j,len(ids),attr.shape[1])
        tri=attr[:,:6].copy().view('<u2')
        bary=attr[:,6:8].astype('f4')/255
        bary=np.column_stack([bary,1-bary.sum(1)])
        assert np.all(bary>=-1e-6) and tri.max()<m['vertices']
        for i in frames:
            xyz=block(5+i,m['vertices'],8)[:,:6].copy().view('<u2')
            xyz=(np.cumsum(xyz,axis=0,dtype='<u2')*m['step']+m['low']).astype('f4')
            yield interp(xyz,tri,bary)


if __name__=='__main__':
    encode(ROOT,ROOT/'Perch-200k.rigs')
