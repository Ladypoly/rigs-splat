"""Encode fitted patches as RGS5, with persistent IDs and reset markers."""
from pathlib import Path
import argparse,base64,json
import numpy as np
from surface_codec import octets
from temporal import pose_block,references
from rigs import pack
from rigs2 import layer_ids
from v5_codec import write,ellipses
from video_fit import geometry
from video_stereo import PILOT,OUT
from viewer import standalone


def encode(manifest,out,key):
    spec=json.loads(manifest.read_text('utf8'))
    d=np.load(out/(key+'.npz'))
    tr=dict(np.load(out/'tracks.npz'))
    m=geometry(tr)
    frames,vertices=m.p.shape[:2]
    count=len(d['face'])
    assert count<=200000 and vertices<=65535 and frames==spec['frames']
    low=m.p.min((0,1)).astype(float)
    step=np.maximum(m.p.max((0,1))-low,1e-8)/65535
    x=np.array([np.column_stack([np.rint((p-low)/step),octets(n)]) for p,n in zip(m.p,m.normals)],dtype='i4')
    layers=layer_ids(count)
    attr=np.zeros((count,11+3*frames),'u1')
    attr[:,:6]=m.f[d['face']].astype('<u2').view('u1')
    attr[:,6:8]=d['uv'][:,:2]
    attr[:,8]=d['div']
    attr[:,9]=d['materials']
    attr[:,10]=np.rint(d['gains']*128).clip(0,255)
    rgb=np.rint(np.sqrt(d['colors'].clip(0,1))*255).astype('u1').transpose(1,0,2).copy()
    rgb[:,:,0]-=rgb[:,:,1]
    rgb[:,:,2]-=rgb[:,:,1]
    rgb[:,1:]=rgb[:,1:]-rgb[:,:1]
    attr[:,11:]=rgb.reshape(count,-1)
    atlas=d['atlas']
    tex=np.rint(np.sqrt(atlas.clip(0,6)/6)*255).astype('u1')
    blocks=[pack(tex.reshape(-1,3))]+[pack(attr[l]) for l in layers]
    parent=np.maximum(0,np.arange(vertices)-1)
    blocks.append(pack((np.arange(vertices)-parent).astype('<u2')))
    span=8
    blocks.extend(pose_block(x,i,ref,parent) for i,ref in enumerate(references(frames,span)))
    resets=[base64.b64encode(np.packbits(~link,bitorder='little')).decode('ascii') for link in tr['links'][1:]]
    from recorded_capture import extrinsic
    views=[]
    for i,src in enumerate(spec['cameras']):
        k=np.asarray(src['K'],float)
        c2w=extrinsic(src,k)@np.diag([1,-1,-1,1])
        views.append(dict(name=f'Pose {i+1:02d}',c2w=c2w.tolist(),fx=float(k[0,0])*960/min(src['width'],src['height'])))
    meta=dict(width=960,height=960,cameras=views,center=d['center'].tolist(),radius=float(d['radius']),
              orbitScale=2.25,frames=frames,fps=spec['fps'],name='Stereo · '+str(count//1000)+'k',count=count,
              divisionScale=16,span=span,vertices=vertices,keyframes=list(range(frames)),atlas=list(atlas.shape[:3]),
              ambient=atlas.reshape(6,5,*atlas.shape[1:]).mean((1,2,3)).tolist(),patchResets=resets,
              layers=list(map(len,layers)),low=low.tolist(),step=step.tolist())
    fields=ellipses(d['params'])
    path=out/(key+'.rigs')
    write(path,meta,blocks,fields)
    links=tr['links'][:,d['face']]
    stats=dict(count=count,bytes=path.stat().st_size,continuous=int(links.all(0).sum()),
               resets=(~links[1:]).sum(1).tolist(),median_opacity=float(np.median(fields[:,3]/255)),
               median_aspect=float(np.median(fields[:,0]/fields[:,1])))
    path.with_suffix('.json').write_text(json.dumps(stats,indent=2))
    print(key,stats)


if __name__=='__main__':
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--manifest',type=Path,default=PILOT)
    parser.add_argument('--out',type=Path,default=OUT)
    parser.add_argument('keys',nargs='*',default=['tracked-36'])
    args=parser.parse_args()
    for key in args.keys:encode(args.manifest,args.out,key)
    standalone(None,args.out/'Player.html')
