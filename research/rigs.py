"""RIGS v1 and progressive v2. Seekable rigid Gaussian animation with NumPy."""
import argparse
import json
from pathlib import Path
import struct
import zlib

import numpy as np


HEADER = struct.Struct('<4sII')
MAGIC = b'RGS1'
MAX_HEADER = 8 << 20


def pack(values):
    """Shuffle each byte lane into a contiguous plane, then compress."""
    raw = values.view('u1').reshape(len(values), -1).T.tobytes()
    return zlib.compress(raw, 9)


def unpack(blob, count, stride):
    size = stride*count
    decoder = zlib.decompressobj()
    raw = decoder.decompress(blob, size+1)
    if len(raw) != size or not decoder.eof or decoder.unused_data:
        raise ValueError('Invalid RIGS block')
    return np.frombuffer(raw, 'u1').reshape(stride, count).T.copy()


def quantize(a):
    low, high = a.min(axis=0), a.max(axis=0)
    step = (high-low)/65535
    code = np.rint((a-low)/np.where(step > 0, step, 1)).clip(0, 65535)
    return code.astype('<u2'), [low.tolist(), step.tolist()]


def expand(code, bounds):
    low, step = map(np.asarray, bounds)
    return (low+code*step).astype('f4')


def unit(q):
    n = np.linalg.norm(q, axis=-1, keepdims=True)
    if np.any(n < 1e-8):
        raise ValueError('Invalid quaternion')
    return q/n


def qcode(q):
    q = unit(q)
    return np.rint(np.where(q[:, 3:4]<0, -q, q)*32767).astype('<i2')


def mul(q, r):
    a, b = q[:, :3], r[:, :3]
    return np.column_stack((q[:, 3:]*b+r[:, 3:]*a+np.cross(a,b),
                            q[:, 3]*r[:, 3]-(a*b).sum(axis=1)))


def xyzw(r):
    # Largest diagonal gives the best-conditioned component, even at 180 degrees.
    x,y,z = np.diag(r)
    a,b,c = r[2,1]-r[1,2], r[0,2]-r[2,0], r[1,0]-r[0,1]
    d,e,f = r[0,1]+r[1,0], r[0,2]+r[2,0], r[1,2]+r[2,1]
    outer = np.array([[1+x-y-z,d,e,a],[d,1-x+y-z,f,b],[e,f,1-x-y+z,c],[a,b,c,1+x+y+z]])
    return unit(outer[np.argmax(outer.diagonal())]).tolist()


def encode(path, clip, rows, ids, groups, block=16, *, version=1):
    """Rows are XYZ, positive scales, XYZW, RGBA. Row index is the stable ID."""
    n, frames = len(rows), clip['frames']
    if not (0 < n <= 5_000_000 and 0 < len(groups) <= 65536 and
            0 < frames <= 10_000_000 and 0 < block <= 256 and clip['fps'] > 0):
        raise ValueError('Invalid RIGS dimensions')
    rows = np.asarray(rows, dtype='f8')
    if (rows.shape != (n,14) or not np.isfinite(rows).all() or
            np.any(rows[:,3:6]<=0) or np.any((rows[:,10:]<0)|(rows[:,10:]>1))):
        raise ValueError('Expected finite XYZ, scales, XYZW and normalized RGBA')
    keys = [int(g['id']) for g in groups]
    if len(set(keys)) != len(keys) or np.shape(ids) != (n,) or not np.isin(ids, keys).all():
        raise ValueError('Missing or ambiguous motion group')
    lookup = np.argsort(keys)
    slots = lookup[np.searchsorted(np.sort(keys),ids)].astype('<u2')
    static = np.empty((n,26), 'u1')
    pos, bounds = quantize(np.column_stack((rows[:,:3], np.log(rows[:,3:6]))))
    static[:,:12] = pos.view('u1')
    static[:,12:20] = qcode(rows[:,6:10]).view('u1')
    static[:,20:24] = np.rint(rows[:,10:]*255)
    static[:,24:] = slots.reshape(-1,1).view('u1')
    mats = np.asarray([g['matrices'] for g in groups], dtype='f8')
    if mats.shape != (len(keys),frames,4,4) or not np.isfinite(mats).all():
        raise ValueError('Expected one 4x4 matrix per group and frame')
    poses = mats.transpose(1,0,2,3).reshape(-1,4,4)
    rot = poses[:,:3,:3]
    if (not np.allclose(rot.transpose(0,2,1)@rot, np.eye(3), atol=2e-5)
            or np.any(np.linalg.det(rot)<0) or not np.allclose(poses[:,3], [0,0,0,1])):
        raise ValueError('RIGS v1 supports rigid transforms only')
    trans, motion = quantize(poses[:,:3,3])
    animated = np.empty((len(poses),14), 'u1')
    animated[:,:6] = trans.view('u1')
    animated[:,6:] = qcode(np.array([xyzw(r) for r in rot])).view('u1')
    stride = len(keys)*block
    blocks = [pack(static)] + [pack(animated[i:i+stride]) for i in range(0,len(poses),stride)]
    meta = {k:clip[k] for k in ('name','frames','fps','center','radius','width','height','cameras')}
    meta.update(orbitScale=clip.get('orbitScale',2.52), count=n, tracks=keys, block=block,
                bounds=bounds, motion=motion, sizes=list(map(len,blocks)))
    if version==2:
        from rigs2 import compress
        blocks = compress(meta,blocks)
    return write_blocks(path,meta,blocks,version)


def write_blocks(path,meta,blocks,version):
    if version not in (1,2,3,4,5,6):
        raise ValueError('Unsupported RIGS version')
    meta['sizes']=list(map(len,blocks))
    head = json.dumps(meta, separators=(',',':'), allow_nan=False).encode()
    if len(head)>MAX_HEADER:
        raise ValueError('RIGS directory too large')
    with Path(path).open('xb') as f:
        f.write(HEADER.pack(f'RGS{version}'.encode(), len(head), zlib.crc32(head)))
        f.write(head)
        for data in blocks:
            f.write(data)
    return meta


class Reader:
    def __init__(self, path, level=None):
        self.path = Path(path)
        with self.path.open('rb') as f:
            prefix = f.read(HEADER.size)
            if len(prefix) != HEADER.size:
                raise ValueError('Truncated RIGS header')
            magic, length, crc = HEADER.unpack(prefix)
            if magic not in (MAGIC,b'RGS2') or not 0 < length <= MAX_HEADER:
                raise ValueError('Unsupported RIGS file')
            self.version = 1 if magic==MAGIC else 2
            head = f.read(length)
            if len(head) != length or zlib.crc32(head) != crc:
                raise ValueError('Invalid RIGS header checksum')
            self.meta = m = json.loads(head)
        n, b, frames = m['count'], m['block'], m['frames']
        self.tracks = len(m['tracks'])
        self.layers = len(m['layers']) if self.version==2 else 1
        self.level = self.layers if level is None else level
        if not (0<n<=5_000_000 and 0<self.tracks<=65536 and 0<b<=256 and 0<frames<=10_000_000
                and 1<=self.level<=self.layers<=4 and m['fps']>0 and len(m['sizes']) == self.layers+(frames+b-1)//b):
            raise ValueError('Invalid RIGS dimensions')
        self.offsets = [HEADER.size+length]
        for size in m['sizes']:
            if not isinstance(size,int) or size <= 0:
                raise ValueError('Invalid RIGS block size')
            self.offsets.append(self.offsets[-1]+size)
        if self.offsets[-1] != self.path.stat().st_size:
            raise ValueError('Truncated or trailing RIGS data')
        if self.version==2:
            from rigs2 import decode_geometry
            decode_geometry(self,self.level)
        else:
            self.ids=np.arange(n)
            self._legacy(n,m)
        if self.slots.max() >= self.tracks:
            raise ValueError('Invalid track index')
        self.current = None

    def _legacy(self,n,m):
        raw = unpack(self.read(0), n, 26)
        rest = expand(raw[:,:12].view('<u2'), m['bounds'])
        rest[:,3:] = np.exp(rest[:,3:])
        q = unit(raw[:,12:20].view('<i2').astype('f4'))
        self.base = np.column_stack((rest,q,raw[:,20:24].astype('f4')/255))
        self.slots = raw[:,24:].view('<u2').ravel().copy()

    def read(self, index):
        with self.path.open('rb') as f:
            f.seek(self.offsets[index])
            return f.read(self.meta['sizes'][index])

    def frame(self, i):
        m = self.meta
        if not 0 <= i < m['frames']:
            raise IndexError(i)
        block, local = divmod(i,m['block'])
        if block != self.current:
            size = min(m['block'],m['frames']-block*m['block'])
            raw = unpack(self.read(block+self.layers),size*self.tracks,14)
            if self.version==2:
                from rigs2 import predict
                raw=predict(raw.view('<u2'),self.tracks,True).view('u1')
            self.poses = raw.reshape(size,self.tracks,14)
            self.current = block
        raw = self.poses[local]
        t = expand(raw[:,:6].view('<u2'),m['motion'])[self.slots]
        q = unit(raw[:,6:].view('<i2').astype('f4'))[self.slots]
        rows = self.base.copy()
        p, a = self.base[:,:3], q[:,:3]
        rows[:,:3] = p+2*np.cross(a,np.cross(a,p)+q[:,3:]*p)+t
        rows[:,6:10] = mul(q,self.base[:,6:10])
        return rows


def ply_rows(rows):
    p = rows[:,13].clip(1e-6,1-1e-6)
    return np.column_stack((rows[:,:3],np.zeros_like(rows[:,:3]),(rows[:,10:13]-.5)/.28209479177387814,
                            np.log(p/(1-p)),np.log(rows[:,3:6]),rows[:,[9,6,7,8]])).astype('<f4')


def from_tracked(folder, motion, dest, block):
    """Optional migration adapter for already captured project assets."""
    import fourdgs as gs
    from viewer import metadata
    clip = metadata(folder)
    tracks = json.loads((motion/'tracks.json').read_text('utf8'))
    scene = gs.read(str(folder/'scene.4dgs'), recover_truncated=False)
    g = scene.gaussians
    order = np.argsort(g.source_index)
    if (not scene.summary_crc_ok or not np.array_equal(g.source_index[order],np.arange(g.count))
            or tracks['count'] != clip['frames'] or scene.objects is None or np.any(g.motions)
            or not np.isinf(g.sigma_t).all() or clip['counts'] != [g.count]*clip['frames']):
        raise ValueError('Expected persistent rigid capture and matching tracks')
    rows = np.column_stack((g.positions,g.scales,g.rotations,g.colors))[order]
    return encode(dest,clip,rows,g.object_id[order],tracks['groups'],block)


if __name__ == '__main__':
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument('folder',type=Path)
    p.add_argument('motion',type=Path)
    p.add_argument('output',type=Path)
    p.add_argument('--block',type=int,default=16)
    a = p.parse_args()
    meta = from_tracked(a.folder,a.motion,a.output,a.block)
    reader = Reader(a.output)
    for i in range(0,meta['frames'],meta['block']):
        reader.frame(i)
    print(a.output, a.output.stat().st_size, 'bytes;', meta['count'], 'IDs;', len(meta['tracks']), 'tracks;',meta['sizes'])
