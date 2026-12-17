"""Write RGS5 surface ellipses. Reuse an existing RGS4 support stream exactly."""
from pathlib import Path
import numpy as np
from temporal import read_blocks
from rigs import pack,unpack,write_blocks
from rigs2 import layer_ids
from viewer import standalone

OUT=Path('outputs/V5')
BASE=Path('outputs/Detail/protected-32.rigs')


def ellipses(params):
    x,y,b,opacity=params.T
    avg=.5*(x+y)
    delta=np.hypot(.5*(x-y),b)
    angle=.5*np.arctan2(2*b,x-y)
    assert np.isfinite(params).all() and (avg>delta).all()
    return np.column_stack([np.rint((avg+delta)*128).clip(1,255),
                            np.rint((avg-delta)*128).clip(1,255),
                            np.rint(angle*256/np.pi)%256,np.rint(opacity*255).clip(0,255)]).astype('u1')


def write(path,meta,blocks,fields):
    assert fields.shape==(meta['count'],4) and meta['count']<=200000
    for j,ids in enumerate(layer_ids(meta['count']),1):
        a=unpack(blocks[j],len(ids),11+3*len(meta['keyframes']))
        blocks[j]=pack(np.column_stack([a,fields[ids]]))
    write_blocks(path,meta,blocks,5)
    standalone(path,path.with_suffix('.html'))


def encode(key):
    d=np.load(OUT/f'{key}.npz')
    m,b=read_blocks(BASE,4)
    attr=np.empty((m['count'],11+3*len(m['keyframes'])),'u1')
    levels=layer_ids(len(attr))
    for j,ids in enumerate(levels,1):
        attr[ids]=unpack(b[j],len(ids),attr.shape[1])
    # Motion indices already use v4's prediction-tree order.
    attr[d['donor'],:6]=attr[d['src'],:6]
    attr[:,6:8]=d['uv'][:,:2]
    attr[:,8]=d['div']
    attr[:,9]=d['materials']
    attr[:,10]=np.rint(d['gains']*128).clip(0,255)
    rgb=np.rint(np.sqrt(d['colors'].clip(0,1))*255).astype('u1').transpose(1,0,2).copy()
    rgb[:,:,0]-=rgb[:,:,1]
    rgb[:,:,2]-=rgb[:,:,1]
    rgb[:,1:]=rgb[:,1:]-rgb[:,:1]
    attr[:,11:]=rgb.reshape(len(attr),-1)
    for j,ids in enumerate(levels,1):
        b[j]=pack(attr[ids])
    fields=ellipses(d['params'])
    path=OUT/f'{key}.rigs'
    write(path,m,b,fields)
    print(key,path.stat().st_size,'aspect',np.percentile(fields[:,0]/fields[:,1],[10,50,90,100]),
          'opacity',np.percentile(fields[:,3]/255,[0,10,50,90,100]))


if __name__=='__main__':
    import sys
    for k in sys.argv[1:] or ['fit-36']:encode(k)
    standalone(None,OUT/'Player.html')
