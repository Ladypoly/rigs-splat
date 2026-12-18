"""Persistent 3DGS from a calibrated reference capture and rigid Blender transforms."""
import argparse
import json
from pathlib import Path
import numpy as np
import fourdgs as gs
from reconstruct import project, read_view, fuse, save_ply, normalized
from progress import report
from rigs import xyzw, encode as encode_rigs


def make_layer(groups,fps,count):
    entries,tracks=[],[]
    for group in groups:
        oid=group['id']
        mats=np.asarray(group['matrices'])
        if mats.shape!=(count,4,4) or not np.isfinite(mats).all():
            raise ValueError(f'Bad transforms for group {oid}')
        R=mats[:,:3,:3]
        if (not np.allclose(mats[0],np.eye(4),atol=2e-5) or
            not np.allclose(R.transpose(0,2,1)@R,np.eye(3),atol=2e-5) or np.any(np.linalg.det(R)<0)):
            raise ValueError(f'Expected rigid poses relative to the first frame for group {oid}')
        entries.append(gs.ObjectTableEntry(object_id=oid,label=', '.join(group['names'])))
        tracks.append(gs.ObjectTrack(object_id=oid,times=((np.arange(count)+.5)/fps).tolist(),
                      rotations=[xyzw(m) for m in R],translations=mats[:,:3,3].tolist()))
    return gs.ObjectLayer(gs.ObjectTable(entries=entries),tracks)


def bind(folder,info,groups,pitch):
    samples,labels=zip(*(project(info,c,*read_view(folder,info,c,0,with_ids=True)) for c in info['cameras']))
    samples,labels=np.concatenate(samples),np.concatenate(labels)
    if not np.isin(labels,[g['id'] for g in groups]).all():
        raise ValueError('Some visible surfaces have no known motion group')
    rows,ids=[],[]
    for group in groups:
        part=samples[labels==group['id']]
        if len(part)==0:
            raise ValueError(f"No reference samples for group {group['id']}")
        # Keep adjacent moving pieces separate even when they share a voxel.
        rows.append(fuse(part,pitch))
        ids.append(np.full(len(rows[-1]),group['id'],np.uint32))
    return np.concatenate(rows),np.concatenate(ids)


def persistent(rows,ids,duration):
    n=len(rows)
    def full(value):
        return np.full(n,value,np.float32)
    return gs.GaussianSet(positions=rows[:,:3],scales=np.exp(rows[:,10:13]),
             rotations=rows[:,[14,15,16,13]],
             colors=np.column_stack([np.clip(.5+.28209479177387814*rows[:,6:9],0,1),
                                     1/(1+np.exp(-rows[:,9]))]),
             motions=np.zeros((n,3),np.float32),mu_t=full(duration/2),sigma_t=full(np.inf),
             win_lo=full(0),win_hi=full(duration),object_id=ids,source_group=ids.astype(np.int32),
             source_index=np.arange(n,dtype=np.int32))


def posed_rows(scene,t,*,source_order=False):
    g=scene.gaussians
    s=gs.state_at_with_objects(g,scene.objects,t,scene.header.cutoff)
    idx=s['indices']
    p=np.clip(s['opacity'],1e-6,1-1e-6)
    rows=np.column_stack([s['centers'],np.zeros_like(s['centers']),
        (g.colors[idx,:3]-.5)/.28209479177387814,np.log(p/(1-p)),np.log(g.scales[idx]),
        s['orientations'][:,[3,0,1,2]]]).astype('<f4')
    if source_order:
        ids=g.source_index[idx]
        order=np.argsort(ids)
        if not np.array_equal(ids[order],np.arange(len(g.positions))):
            raise ValueError('Expected every persistent ID exactly once')
        return rows[order]
    return rows


def refine(rows,ids,groups,info,count,capture,pitch,update):
    """Reproject each ID into original training images, never the evaluation cameras."""
    src=json.loads((capture/'rig.json').read_text('utf8'))
    if not (capture/'complete').is_file() or src['count']!=count or any(
        src[k]!=info[k] for k in ('width','height','first','fps','meters_per_unit','cameras')):
        raise ValueError('Refinement requires the corresponding calibrated RGB-D take')
    accum=np.zeros((len(rows),3),np.float64)
    weights=np.zeros(len(rows),np.float64)
    points=np.empty_like(rows[:,:3])
    normals=np.empty_like(points)
    for i in range(0,count,max(1,count//8)):
        if update:
            update('Sampling surface colors',f'Checking visibility in the training cameras at frame {i+1} of {count}.')
        for g in groups:
            mask=ids==g['id']
            m=np.asarray(g['matrices'][i],dtype=np.float32)
            points[mask]=rows[mask,:3]@m[:3,:3].T+m[:3,3]
            normals[mask]=rows[mask,3:6]@m[:3,:3].T
        for camera in info['cameras']:
            rgb,alpha,z,norm=read_view(capture,src,camera,i)
            m=np.asarray(camera['c2w'],dtype=np.float32)
            rel=points-m[:3,3]
            view=rel@m[:3,:3]
            depth=-view[:,2]
            facing=-np.sum(normalized(rel)*normals,axis=1)
            x=np.floor(camera['cx']+camera['fx']*view[:,0]/depth.clip(1e-6)).astype(int)
            y=np.floor(camera['cy']-camera['fy']*view[:,1]/depth.clip(1e-6)).astype(int)
            k=np.where((depth>0)&(facing>.35)&(x>=0)&(x<info['width'])&(y>=0)&(y<info['height']))[0]
            pix=y[k],x[k]
            agree=np.sum(normals[k]*normalized(norm[pix]),axis=1)
            valid=(alpha[pix]>.98)&(abs(z[pix]-depth[k])<pitch)&(agree>.85)
            k=k[valid]
            w=facing[k]**2*agree[valid]**4
            accum[k]+=rgb[y[k],x[k]]*w[:,None]
            weights[k]+=w
    # One prior observation retains detail when later views are unreliable.
    color=.5+rows[:,6:9]*.28209479177387814
    rows[:,6:9]=((accum+color)/(weights[:,None]+1)-.5)/.28209479177387814
    rows[:,10:13]=np.log(pitch*np.array([.59,.59,.16]))


def canonical(folder,info,groups,pitch,frames,update=None,budget=None):
    """Pool visible pixels from multiple poses in their fitted local frames."""
    pieces={g['id']:[] for g in groups}
    for i in frames:
        if update:
            update('Fusing tracked surfaces',f"Sampling pose {i+1} of {info['count']} from all training cameras.")
        views=[project(info,c,*read_view(folder,info,c,i,with_ids=True)) for c in info['cameras']]
        samples,labels=map(np.concatenate,zip(*views))
        order=np.argsort(labels)
        labels=labels[order]
        for g in groups:
            k=g['id']
            lo,hi=np.searchsorted(labels,[k,k+1])
            if lo==hi:
                continue
            p=samples[order[lo:hi]]
            m=np.asarray(g['matrices'][i],np.float32)
            p[:,:3]=(p[:,:3]-m[:3,3])@m[:3,:3]
            p[:,3:6]=p[:,3:6]@m[:3,:3]
            pieces[k].append(p)
    samples={k:np.concatenate(v) for k,v in pieces.items() if v}
    best=None
    for attempt in range(6 if budget else 1):
        merged={k:fuse(p,pitch) for k,p in samples.items()}
        count=sum(map(len,merged.values()))
        error=abs(count-(budget or count))
        if best is None or error<best[0]:
            best=error,pitch,merged
        if not budget or error<=budget*.002:
            break
        if update:
            update('Matching the splat budget',f'{count:,} splats at {pitch:.5f} m. Target {budget:,}.')
        # Surface occupancy varies approximately as inverse pitch squared.
        pitch*=np.clip((count/budget)**.5,.65,1.6)
    _,pitch,merged=best
    rows,ids=[],[]
    for k,s in merged.items():
        s[:,10:13]=np.log(pitch*np.array([.59,.59,.16]))
        rows.append(s)
        ids.append(np.full(len(s),k,np.uint32))
    return np.concatenate(rows),np.concatenate(ids),pitch


def build(folder,out,pitch,export_ply=False,update=None,refinement=None,pose_frames=None,budget=None,rigs=False):
    if budget is not None and (not pose_frames or budget<=0):
        raise ValueError('A positive budget requires segmented --poses')
    source=folder/('train' if pose_frames else 'bind')
    if pitch<=0 or (not pose_frames and not (source/'complete').is_file()):
        raise ValueError('Expected completed reference capture and positive voxel pitch')
    info=json.loads((source/'rig.json').read_text('utf8'))
    motion=json.loads((folder/'tracks.json').read_text('utf8'))
    count,groups,fps=motion['count'],motion['groups'],info['fps']
    duration=count/fps
    if update:
        update('Fusing the reference frame',f'{len(groups)} rigid motion groups at {pitch*1000:g} mm spacing.')
    layer=make_layer(groups,fps,count)
    if pose_frames:
        if min(pose_frames)<0 or max(pose_frames)>=count or refinement:
            raise ValueError('Use valid zero-based training frames without --refine-from')
        rows,ids,pitch=canonical(source,info,groups,pitch,pose_frames,update,budget)
    else:
        rows,ids=bind(source,info,groups,pitch)
    if refinement is not None:
        refine(rows,ids,groups,info,count,refinement,pitch,update)
    g=persistent(rows,ids,duration)
    out.mkdir(parents=True,exist_ok=False)
    path=out/'scene.4dgs'
    opts=gs.WriteOptions(preserve_source_ids=True,objects=layer,metadata={'fps':str(fps),'motion':'rigid'})
    gs.write(str(path),g,duration,options=opts)
    scene=gs.read(str(path),recover_truncated=False)
    if len(scene.objects.tracks)!=len(groups) or not np.array_equal(np.sort(scene.gaussians.source_index),np.arange(len(ids))):
        raise ValueError('Lost object tracks or persistent IDs on round trip')
    meta=dict(name='Refined' if refinement else 'Tracked',frames=count,fps=fps,center=info['target'],radius=info['bounds_radius'],
              counts=[len(ids)]*count,views=len(info['cameras']),pitch=pitch,
              groups={int(k):int(np.sum(ids==k)) for k in np.unique(ids)})
    if pose_frames:
        meta.update(name=out.name,pose_frames=pose_frames,orbitScale=1.95)
    (out/'clip.json').write_text(json.dumps(meta,indent=2))
    (out/'multivideo').mkdir()
    info['count']=count
    (out/'multivideo'/'rig.json').write_text(json.dumps(info,indent=2),encoding='utf8')
    if rigs:
        # Use the original fitted geometry before 4DGS quantization.
        native=np.column_stack((g.positions,g.scales,g.rotations,g.colors))
        encode_rigs(out/'scene.rigs',{**info,**meta},native,ids,groups,version=2 if rigs==2 else 1)
    if export_ply:
        (out/'ply').mkdir()
        for i in range(count):
            save_ply(out/'ply'/f'{i:06d}.ply',posed_rows(scene,(i+.5)/fps))
    summary=f'{len(ids):,} persistent IDs, {path.stat().st_size:,} bytes, {count} frames'
    print(summary)
    if update:
        update('Tracked file encoded',summary)


if __name__=='__main__':
    p=argparse.ArgumentParser()
    p.add_argument('capture',type=Path)
    p.add_argument('output',type=Path)
    p.add_argument('--voxel',type=float,default=.015)
    p.add_argument('--ply',action='store_true')
    codec=p.add_mutually_exclusive_group()
    codec.add_argument('--rigs',action='store_const',const=1,help='Also encode scene.rigs in v1')
    codec.add_argument('--rigs2',action='store_const',dest='rigs',const=2,help='Also encode progressive scene.rigs in v2')
    p.add_argument('--refine-from',type=Path,help='Registered multi-frame training take for visibility-tested color fusion')
    p.add_argument('--poses',type=int,nargs='+',help='Zero-based frames to combine from the segmented train capture')
    p.add_argument('--budget',type=int,help='Approximate visible splat count for --poses')
    p.add_argument('--dashboard',action='store_true')
    a=p.parse_args()
    build(a.capture,a.output,a.voxel,a.ply,report if a.dashboard else None,a.refine_from,a.poses,a.budget,a.rigs)
