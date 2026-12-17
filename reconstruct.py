"""Fuse synchronized visible surfaces into per-frame anisotropic 3DGS and indexed 4DGS."""
import argparse
import json
from pathlib import Path
import subprocess

import numpy as np
from PIL import Image
import OpenEXR
import fourdgs
from fourdgs.convert import convert_ply_sequence
from fourdgs.indexed_reader import open_indexed
from fourdgs.readable import FileReadable

FIELDS = 'x y z nx ny nz f_dc_0 f_dc_1 f_dc_2 opacity scale_0 scale_1 scale_2 rot_0 rot_1 rot_2 rot_3'.split()


def srgb(rgb):
    x = np.clip(rgb,0,1)
    return np.where(x < .0031308,12.92*x,1.055*x**(1/2.4)-.055)


def normalized(v):
    return v / np.maximum(np.linalg.norm(v,axis=-1,keepdims=True),1e-10)


def read_view(folder,info,cam,i,*,with_ids=False):
    path = folder/cam['name']/f'{i:06d}.exr'
    if not path.exists() and path.with_suffix('.f32').exists():
        if with_ids:
            raise ValueError('This engine capture has no motion-group IDs')
        # Engine interchange. RGB is display encoded. Geometry is already metric.
        geometry = np.fromfile(path.with_suffix('.f32'),dtype='<f4').reshape(info['height'],info['width'],4)
        with Image.open(path.with_suffix('.png')) as image:
            rgb = np.asarray(image.convert('RGB'),dtype=np.float32)/255
        if rgb.shape[:2] != geometry.shape[:2]:
            raise ValueError(f'Colour and depth dimensions differ at {path.stem}')
        z = geometry[:,:,0]
        return rgb, (z>0).astype(np.float32), z, geometry[:,:,1:]
    with OpenEXR.File(str(path),separate_channels=True) as f:
        channels = {k:v.pixels for part in f.parts for k,v in part.channels.items()}
        def plane(key):
            return channels[info['layer']+'.'+key]
        alpha = plane('Combined.A')
        depth = plane('Depth.Z')*info['meters_per_unit']
        rgb = np.stack([plane('Combined.'+c) for c in 'RGB'],axis=-1)
        normal = np.stack([plane('Normal.'+c) for c in 'XYZ'],axis=-1)
        if with_ids:
            key='Object Index.X' if info['layer']+'.Object Index.X' in channels else 'Material Index.X'
            ids = plane(key)
    if depth.shape != (info['height'],info['width']):
        raise ValueError(f'Unexpected dimensions in {path}')
    rgb = srgb(rgb / np.maximum(alpha[...,None],1e-6))
    return (rgb,alpha,depth,normal,ids) if with_ids else (rgb,alpha,depth,normal)


def project(info,cam,rgb,alpha,depth,normal,ids=None):
    # Pixel centres, local camera -Z forward and +Y up. Preserve unit axial Z.
    mat = np.array(cam['c2w'],dtype=np.float32)
    y,x = np.where((alpha>.65) & np.isfinite(depth) & (depth>0) &
                   (depth < np.linalg.norm(mat[:3,3]-info['target'])+info['bounds_radius']))
    rays = np.stack([(x+.5-cam['cx'])/cam['fx'],(cam['cy']-y-.5)/cam['fy'],-np.ones_like(x)],1)
    rays = rays.astype(np.float32) @ mat[:3,:3].T
    pos = mat[:3,3] + rays*depth[y,x,None]
    norm = normalized(normal[y,x])
    front = -np.sum(norm*normalized(rays),axis=1)
    keep = (front>.22) & (np.linalg.norm(pos-info['target'],axis=1)<=info['bounds_radius'])
    samples = np.column_stack([pos,norm,rgb[y,x],front**2])[keep]
    if ids is not None:
        return samples, ids[y,x][keep]
    return samples


def fuse(samples,pitch):
    if not len(samples) or not np.isfinite(samples).all():
        raise ValueError('Missing or non-finite samples. Check capture volume and EXR passes.')
    grid = np.floor(samples[:,:3]/pitch).astype(np.int64)
    grid -= grid.min(axis=0)
    key = np.ravel_multi_index(grid.T,grid.max(axis=0)+1)
    _,inv = np.unique(key,return_inverse=True)
    wt = samples[:,-1]
    values = np.stack([np.bincount(inv,weights=wt*x) for x in samples[:,:9].T],1)
    values /= np.bincount(inv,weights=wt)[:,None]
    values = values[np.linalg.norm(values[:,3:6],axis=1)>.25]
    n = normalized(values[:,3:6])
    # Disc symmetry lets us pick the normal hemisphere that avoids antipodal quaternions.
    axis = n*np.where(n[:,2:]<0,-1.,1.)
    quat = normalized(np.column_stack([1+axis[:,2],-axis[:,1],axis[:,0],np.zeros(len(n))]))
    scale = np.tile(np.log(np.array([.79,.79,.24])*pitch),(len(n),1))
    return np.column_stack([values[:,:3],n,(values[:,6:9]-.5)/.28209479177387814,
                            np.full(len(n),2.9),scale,quat]).astype('<f4')


def save_ply(path,rows):
    header = ['ply','format binary_little_endian 1.0',f'element vertex {len(rows)}']
    header += ['property float '+k for k in FIELDS]+['end_header','']
    with path.open('wb') as f:
        f.write(('\n'.join(header)).encode('ascii'))
        rows.tofile(f)


def calibration(info,out):
    out.mkdir(parents=True,exist_ok=True)
    cameras,images = [],[]
    for i,c in enumerate(info['cameras'],1):
        cameras.append(' '.join(map(str,[i,'PINHOLE',info['width'],info['height'],c['fx'],c['fy'],c['cx'],c['cy']])))
        images.append(' '.join(map(str,[i,*c['qvec'],*c['tvec'],i,c['name']+'.png']))+'\n')
    for file,items in [('cameras',cameras),('images',images),('points3D',[])]:
        (out/(file+'.txt')).write_text(''.join(line+'\n' for line in items),encoding='ascii')


def encode(directory,info):
    g,duration = convert_ply_sequence(str(directory/'ply'),fps=info['fps'])
    # Equal counts do not guarantee point correspondence between independent voxel grids.
    g.motions.fill(0)
    path = directory/'scene.4dgs'
    fourdgs.write(str(path),g,duration,options=fourdgs.WriteOptions(metadata={'fps':str(info['fps'])}))
    idx = open_indexed(FileReadable(str(path)))
    costs = [idx.bytes_for_time((i+.5)/info['fps']) for i in range(info['count'])]
    if not min(costs):
        raise ValueError('Missing indexed frames')
    print(f'{len(g.positions):,} records, {duration:.3f}s, {path.stat().st_size:,} bytes, '
          f'indexed read {min(costs):,}–{max(costs):,} bytes')


def build(folder,dest,pitch,movies,report=None):
    info = json.loads((folder/'rig.json').read_text('utf8'))
    if info['schema']!='splat-rig/1' or info['depth']!='axial Z in scene units' or not (folder/'complete').exists() or pitch<=0:
        raise ValueError('Expected a complete splat-rig/1 capture and a positive voxel size')
    if dest.exists() and any(dest.iterdir()):
        raise FileExistsError('Use an empty output folder')
    ply = dest/'ply'
    ply.mkdir(parents=True)
    handoff = dest/'multivideo'
    calibration(info,handoff/'sparse'/'0')
    (handoff/'images').mkdir()
    (handoff/'rig.json').write_text(json.dumps(info,indent=2),encoding='utf8')
    counts = []
    for i in range(info['count']):
        if report:
            report(f"Fusing frame {i+1} of {info['count']}",f'Building 3DGS in {dest.name}')
        samples = []
        for cam in info['cameras']:
            rgb,alpha,depth,norm = read_view(folder,info,cam,i)
            samples.append(project(info,cam,rgb,alpha,depth,norm))
            if i==0 or movies:
                frame = Image.fromarray(np.rint(rgb*alpha[...,None]*255).clip(0,255).astype('uint8'))
                if i==0:
                    frame.save(handoff/'images'/(cam['name']+'.png'))
                if movies:
                    camera_dir = dest/'rgb'/cam['name']
                    camera_dir.mkdir(parents=True,exist_ok=True)
                    frame.save(camera_dir/f'{i:06d}.png')
        rows = fuse(np.concatenate(samples),pitch)
        save_ply(ply/f'{i:06d}.ply',rows)
        counts.append(len(rows))
        print(f'{i+1}/{info["count"]}  {len(rows)} splats',flush=True)
    (dest/'clip.json').write_text(json.dumps(dict(name=folder.name,frames=len(counts),fps=info['fps'],
        center=info['target'],radius=info['bounds_radius'],counts=counts,views=len(info['cameras'])),indent=2))
    if movies:
        if report:
            report('Encoding synchronized video',f"Creating {len(info['cameras'])} streams in {dest.name}")
        streams = handoff/'streams'
        streams.mkdir()
        for cam in info['cameras']:
            subprocess.run(['ffmpeg','-loglevel','error','-framerate',str(info['fps']),'-i',
                str(dest/'rgb'/cam['name']/'%06d.png'),'-c:v','libx264','-preset','fast','-crf','12',
                '-pix_fmt','yuv420p','-movflags','+faststart',str(streams/(cam['name']+'.mp4'))],check=True)
    if report:
        report('Encoding indexed 4DGS',dest.name)
    encode(dest,info)
    if report:
        report('Encoding complete',f"{dest.name} contains {len(counts)} frames. The dashboard preview shows the original demo.")


if __name__=='__main__':
    parser = argparse.ArgumentParser()
    parser.add_argument('capture',type=Path)
    parser.add_argument('output',type=Path)
    parser.add_argument('--voxel',type=float,default=.019,help='Surface grid spacing in metres')
    parser.add_argument('--movies',action='store_true',help='Also make RGB frames and synchronized MP4s')
    parser.add_argument('--dashboard',action='store_true')
    args = parser.parse_args()
    report = None
    if args.dashboard:
        from progress import report
    try:
        build(args.capture,args.output,args.voxel,args.movies,report)
    except Exception as error:
        if report:
            report('Reconstruction stopped',str(error))
        raise
