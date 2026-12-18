"""Check persisted identity and motion against independent matrix application."""
import sys
import json
from pathlib import Path
import numpy as np
import fourdgs as gs
from fourdgs.indexed_reader import open_indexed,read_chunk,read_objects
from fourdgs.readable import FileReadable
from fourdgs.stream_reader import _assemble
sys.path.insert(0,str(Path(__file__).resolve().parents[1]/'research'))
from tracking import xyzw,posed_rows
from types import SimpleNamespace


def check(path,source):
    clip=json.loads((path/'clip.json').read_text())
    motion=json.loads((source/'tracks.json').read_text())
    scene=gs.read(str(path/'scene.4dgs'),recover_truncated=False)
    g=scene.gaussians
    assert np.array_equal(np.sort(g.source_index),np.arange(g.count))
    assert np.array_equal(g.source_group,g.object_id)
    assert np.isinf(g.sigma_t).all() and not np.any(g.motions)
    assert len(scene.objects.tracks)==len(motion['groups'])
    assert len(clip['counts'])==motion['count']
    assert scene.summary_crc_ok
    peak=0.
    for i in range(clip['frames']):
        t=(i+.5)/clip['fps']
        state=gs.state_at_with_objects(g,scene.objects,t)
        assert np.array_equal(state['indices'],np.arange(g.count))
        assert np.allclose(np.linalg.norm(state['orientations'],axis=1),1,atol=2e-6)
        mat=np.zeros((1+len(motion['groups']),4,4))
        for group in motion['groups']:
            mat[group['id']]=group['matrices'][i]
        m=mat[g.object_id]
        truth=np.einsum('ijk,ik->ij',m[:,:3,:3],g.positions)+m[:,:3,3]
        peak=max(peak,float(np.max(np.linalg.norm(truth-state['centers'],axis=1))))
    assert peak<.0001,peak
    print(path,g.count,'IDs,',len(scene.objects.tracks),'tracks, max transform error in m',peak)


def indexed(path):
    source=FileReadable(str(path/'scene.4dgs'))
    index=open_indexed(source)
    t=.03125
    g=_assemble([read_chunk(source,index,e) for e in index.chunks_for_time(t)],index.windows,index.header)
    ref=gs.read(str(path/'scene.4dgs'),recover_truncated=False)
    fast=SimpleNamespace(header=index.header,gaussians=g,objects=read_objects(source,index))
    assert np.allclose(posed_rows(ref,t),posed_rows(fast,t))
    print(path,'indexed and full decoded PLY agree')


if __name__=='__main__':
    for name in ['Tracked','Refined']:
        check(Path('outputs')/name,Path('outputs/Motion'))
    for name in ['Studio','Refined']:
        indexed(Path('outputs')/name)
    for version in ('Whirlwind','Matched'):
        if (Path('outputs')/version/'scene.4dgs').exists():
            check(Path('outputs')/version,Path('outputs/RobotMotion'))
