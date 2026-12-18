"""Lossless RGS3 -> RGS4 transcode. The original lighting and all splat IDs survive."""
import argparse
from concurrent.futures import ThreadPoolExecutor
import json
from pathlib import Path
import zlib

import numpy as np
from scipy.spatial import cKDTree
from scipy.sparse import csr_matrix
from scipy.sparse.csgraph import minimum_spanning_tree, depth_first_order

from rigs import HEADER, MAX_HEADER, unpack, write_blocks

BASE = Path('outputs/SurfaceStudy/Perch-200k.rigs')
ROOT = Path('outputs/Temporal')
CLIP = ROOT/'Perch-v4.rigs'


def read_blocks(path, version):
    with path.open('rb') as f:
        magic, length, crc = HEADER.unpack(f.read(HEADER.size))
        if magic != f'RGS{version}'.encode() or not 0 < length <= MAX_HEADER:
            raise ValueError(f'Expected RGS{version}')
        text = f.read(length)
        if zlib.crc32(text) != crc:
            raise ValueError('Bad header checksum')
        m = json.loads(text)
        if (not 8 <= m['count'] <= 200000 or sum(m['layers']) != m['count']
                or len(m['layers']) != 4 or min(m['layers']) < 1
                or not 1 <= m['vertices'] <= 65535 or not 1 <= len(m['keyframes']) <= 64
                or not 1 <= m['frames'] or len(m['sizes']) != 5 + (version >= 4) + m['frames']
                or any(not isinstance(n, int) or n <= 0 for n in m['sizes'])
                or sum(m['sizes']) + f.tell() != path.stat().st_size):
            raise ValueError('Invalid surface directory or over 200,000 splats')
        return m, [f.read(n) for n in m['sizes']]


def source(path):
    meta, blocks = read_blocks(path, 3)
    v = meta['vertices']
    stride = 11 + 3*len(meta['keyframes'])
    layers = [unpack(b,n,stride) for b,n in zip(blocks[1:5],meta['layers'])]
    used = np.unique(np.concatenate([a[:,:6].copy().view('<u2') for a in layers]))
    if used[-1] >= v:
        raise ValueError('Bad support vertex')
    poses = np.empty((meta['frames'],len(used),5),dtype='i4')
    for pose, data in zip(poses,blocks[5:]):
        a = unpack(data,v,8)
        xyz = a[:,:6].copy().view('<u2')
        pose[:,:3] = xyz.cumsum(0,dtype='<u2')[used]
        pose[:,3:] = a[used,6:]
    return meta, blocks[0], layers, used, poses


def motion_tree(x):
    """Build one parent table for the clip. Prefer vertices that move together."""
    frames,n,_ = x.shape
    if n == 1:
        return np.array([0]), np.array([0])
    xyz = x[:,:,:3]
    samples = np.linspace(0,frames-1,min(frames,5),dtype=int)
    coords = xyz[samples].transpose(1,0,2).reshape(n,-1)
    # Include source neighbors to connect components, even for coincident seams.
    # Packed edge IDs can exceed signed int32 once a clip uses >46,340 supports.
    u = np.arange(n-1,dtype=np.int64)
    edges = [u*n + u+1]
    for features in [xyz[0], coords - np.tile(xyz[0],(1,len(samples)))]:
        near = cKDTree(features).query(features,k=min(n,7))[1]
        ids = np.arange(n,dtype=np.int64)[:,None]
        edges.append((np.minimum(ids,near)*n+np.maximum(ids,near)).ravel())
    a,b = np.divmod(np.unique(np.concatenate(edges)),n)
    cost = np.ones(len(a))
    for j in np.linspace(1,frames-1,min(16,frames-1),dtype=int):
        delta = xyz[j]-xyz[j-1]
        cost += np.log1p(np.abs(delta[a]-delta[b])).sum(1)
    cost += .08*np.log1p(np.abs(xyz[0,a]-xyz[0,b])).sum(1)
    tree = minimum_spanning_tree(csr_matrix((cost,(a,b)),shape=(n,n)))
    order, parent = depth_first_order(tree,0,directed=False)
    assert len(order)==n
    parent[0]=0
    return order, np.argsort(order)[parent[order]]


def references(frames,span):
    """Hierarchical B frames. Two independent boundary poses per interval."""
    refs = [None]*frames
    def split(a,b):
        if b-a <= 1:
            return
        i = (a+b)//2
        refs[i] = (a,b)
        split(a,i)
        split(i,b)
    for a in range(0,frames-1,span):
        split(a,min(a+span,frames-1))
    return refs


def predict(x,i,ref):
    a,b = ref
    return (x[a]*(b-i)+x[b]*(i-a)+(b-a)//2)//(b-a)


def pack(a):
    return zlib.compress(a.view('u1').reshape(len(a),-1).T.tobytes(),6)


def pose_block(x,i,ref,parent):
    d = x[i] if ref is None else x[i]-predict(x,i,ref)
    r = d.copy()
    r[1:,:3] -= d[parent[1:],:3]
    # Signed residuals are modular in 16 and 8 bits respectively.
    q = r[:,:3].astype('<i2')
    h = r[:,3:].astype('i1')
    xyz = ((q<<1) ^ (q>>15)).view('u1')
    uv = ((h<<1) ^ (h>>7)).view('u1')
    return pack(np.column_stack([xyz,uv]))


def encode(src,target,span=24):
    if not 2 <= span <= 32:
        raise ValueError('Span must be 2..32')
    m,atlas,layers,used,x = source(src)
    order,parent = motion_tree(x)
    n = len(order)
    mapping = np.zeros(m['vertices'],dtype='<u2')
    mapping[used[order]] = np.arange(n)
    x = x[:,order].copy()
    blocks = [atlas]
    for a in layers:
        a[:,:6] = mapping[a[:,:6].copy().view('<u2')].view('u1')
        rgb = a[:,11:].reshape(len(a),-1,3)
        rgb[:,:,0] -= rgb[:,:,1]
        rgb[:,:,2] -= rgb[:,:,1]
        rgb[:,1:] = rgb[:,1:]-rgb[:,:1]
        blocks.append(pack(a))
    blocks.append(pack((np.arange(n)-parent).astype('<u2')))
    refs = references(len(x),span)
    with ThreadPoolExecutor(max_workers=6) as pool:
        blocks.extend(pool.map(lambda i: pose_block(x,i,refs[i],parent),range(len(x))))
    m.update(vertices=n,span=span)
    target.parent.mkdir(exist_ok=True,parents=True)
    write_blocks(target,m,blocks,4)
    print(target, target.stat().st_size, 'bytes;', n,'support vertices;',sum(m['sizes'][5:]),'motion bytes')


if __name__ == '__main__':
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument('source',type=Path,nargs='?',default=BASE)
    p.add_argument('target',type=Path,nargs='?',default=CLIP)
    p.add_argument('--span',type=int,default=24)
    args = p.parse_args()
    encode(args.source,args.target,args.span)
