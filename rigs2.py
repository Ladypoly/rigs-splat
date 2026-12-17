"""RGS2 geometry layering and compression. Transcode existing RGS1 clips without rerendering."""
import argparse
import json
from pathlib import Path
import zlib
import numpy as np

from rigs import HEADER, MAX_HEADER, Reader, expand, unit, pack, unpack


def layer_ids(count):
    # A rotated residue per eight original IDs avoids locking onto a fixed grid pattern.
    ids = np.arange(count)
    if count < 8:
        return [ids]
    group = ids >> 3
    lane = (ids + group*5 + (group >> 3)) & 7
    return [ids[lane==0],ids[lane==4],ids[(lane&3)==2],ids[(lane&1)==1]]


def predict(a, step, reverse=False):
    """Modular 16-bit differencing, with an independent predictor per track or axis."""
    if reverse:
        return np.add.accumulate(a.reshape(-1,step,a.shape[1]),axis=0,dtype='<u2').reshape(a.shape)
    out = a.copy()
    out[step:] -= a[:-step]
    return out


def grid_for(values):
    # Detect existing coarse position grids to avoid rounding them a second time.
    vals = np.unique(values).astype(float)
    if len(vals)<2:
        return 65535
    k = round(65535/np.median(np.diff(vals))) if len(vals)>32 else 0
    if len(vals)>8192:
        return 8191
    for candidate in range(max(1,int(k*.96)),min(8191,int(k*1.04))+1):
        err = np.abs(np.rint(vals*candidate/65535)*65535/candidate-vals)
        if err.max() < 0.65:
            return candidate
    return 8191


def disc_code(q):
    # Equal tangent radii make twist unobservable. Encode the unoriented normal.
    x,y,z,w = unit(q.astype(float)).T
    v = np.stack((2*(x*z+w*y),2*(y*z-w*x),1-2*(x*x+y*y)),axis=1)
    v *= np.where(v[:,2:]<0,-1,1)
    a,b,_ = (v/np.abs(v).sum(1,keepdims=True)).T
    return np.rint((np.column_stack((a+b,a-b))+1)*127.5).clip(0,255).astype('u1')


def disc_quat(raw):
    a,b = (raw.astype(float)/255).T
    x,y = a+b-1,a-b
    v = unit(np.column_stack((x,y,np.maximum(0,1-np.abs(x)-np.abs(y)))))
    return unit(np.column_stack((-v[:,1],v[:,0],np.zeros(len(v)),1+v[:,2]))).astype('f4')


def geometry(raw, meta):
    pos = raw[:,:6].view('<u2')
    grid = np.array([grid_for(c) for c in pos.T])
    meta['grid'] = grid.tolist()
    pos = np.rint(pos.astype(float)*grid/65535).astype('<u2')
    bounds = meta['bounds']
    disc = bounds[0][3]==bounds[0][4] and bounds[1][3]==bounds[1][4] and np.array_equal(raw[:,6:8],raw[:,8:10])
    meta['disc'] = disc
    orient = disc_code(raw[:,12:20].view('<i2')) if disc else raw[:,12:20]
    colors = raw[:,20:24].copy()
    colors[:,0] -= colors[:,1]
    colors[:,2] -= colors[:,1]
    layers = layer_ids(len(raw))
    meta['layers'] = list(map(len,layers))
    for ids in layers:
        delta = predict(pos[ids],1)
        yield pack(np.column_stack((delta.view('u1'),raw[ids,6:12],orient[ids],colors[ids],raw[ids,24:])))


def decode_layer(raw, m):
    p = predict(raw[:,:6].view('<u2'),1,True)
    p = np.rint(p.astype(float)*65535/np.array(m['grid']))
    rest = expand(np.column_stack((p,raw[:,6:12].view('<u2'))),m['bounds'])
    rest[:,3:] = np.exp(rest[:,3:])
    q = disc_quat(raw[:,12:14]) if m['disc'] else unit(raw[:,12:20].view('<i2').astype('f4'))
    colors = raw[:,-6:-2].copy()
    colors[:,0] += colors[:,1]
    colors[:,2] += colors[:,1]
    return np.column_stack((rest,q,colors.astype('f4')/255)),raw[:,-2:].view('<u2').ravel()


def decode_geometry(reader,level):
    m = reader.meta
    ids = layer_ids(m['count'])
    if (m['layers'] != list(map(len,ids)) or not 1<=level<=len(ids) or
            len(m['grid'])!=3 or not all(0<k<=65535 for k in m['grid'])):
        raise ValueError('Invalid RIGS geometry directory or level')
    indices = np.concatenate(ids[:level])
    rows = np.empty((len(indices),14),'f4')
    slots = np.empty(len(indices),'<u2')
    start = 0
    for j,part in enumerate(ids[:level]):
        raw = unpack(reader.read(j),len(part),20 if m['disc'] else 26)
        rows[start:start+len(part)],slots[start:start+len(part)] = decode_layer(raw,m)
        start += len(part)
    order = np.argsort(indices)
    reader.ids = indices[order]
    reader.base = rows[order]
    reader.slots = slots[order]
    reader.base[:,3:5] *= (2**(len(ids)-level))**.5


def compress(meta, blocks):
    raw = unpack(blocks[0],meta['count'],26)
    packed = list(geometry(raw,meta))
    g = len(meta['tracks'])
    for i,block in enumerate(blocks[1:]):
        frames = min(meta['block'],meta['frames']-i*meta['block'])
        poses = unpack(block,g*frames,14).view('<u2')
        packed.append(pack(predict(poses,g)))
    return packed


def transcode(source,dest):
    reader = Reader(source)
    if reader.version!=1:
        raise ValueError('Transcode expects an RGS1 source')
    m = dict(reader.meta)
    blocks = compress(m,[reader.read(i) for i in range(len(m['sizes']))])
    from rigs import write_blocks
    return write_blocks(dest,m,blocks,2)


if __name__=='__main__':
    p=argparse.ArgumentParser(description=__doc__)
    p.add_argument('source',type=Path)
    p.add_argument('dest',type=Path)
    args=p.parse_args()
    m=transcode(args.source,args.dest)
    print(args.dest,args.dest.stat().st_size,m['grid'],m['layers'],m['sizes'])
