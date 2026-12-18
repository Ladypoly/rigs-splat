"""Workspace integration cases. The source files stay outside this project."""
from pathlib import Path
from convert import bake
import json,time,sys
root=Path(__file__).resolve().parents[2];sys.path.insert(0,str(root/'research'))

out=root/'outputs/Formats'
downloads=Path.home()/'Downloads'
cases={'packed':'output.compressed.ply','spz3':'output(1).spz','spz4':'output.spz',
       'sog':'output.sog','plaza':'Historic Plaza with Grand Buildings(1).spz',
       'plain':'sample.ply','road':'Rural Road with Mountain Vista(1).spz',
       'stadium':'Stadium amidst Mountains and Plaza_nosky(1).splat',
       'sh3':'bassam.ply','panorama':'1nx_bbbf673f.ply'}
def main():
    from progress import report
    out.mkdir(parents=True,exist_ok=True)
    for i,(tag,name) in enumerate(cases.items(),1):
        save=out/(tag+'.json')
        if save.exists() and (out/(tag+'.rigs')).exists():continue
        report(f'GS imports | {i} of {len(cases)}',f'Converting {tag} and checking count, SH degree, bounds and tier sizes. Source files remain unchanged.')
        t=time.time()
        try:
            meta=bake(downloads/name,out/(tag+'.rigs'))
            meta.update(id=tag,source=name,seconds=round(time.time()-t,2))
            save.write_text(json.dumps(meta,indent=2))
            print(tag,meta['sourceCount'],meta['counts'],meta['rest'],meta['seconds'],flush=True)
        except Exception as e:
            print('FAIL',tag,str(e)[-500:],flush=True)
    missing=[tag for tag in cases if not (out/(tag+'.json')).exists()]
    if missing:raise SystemExit('Missing '+str(missing))
if __name__=='__main__':main()
