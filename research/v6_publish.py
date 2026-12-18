"""Collect verified player measurements into a local comparison and the dashboard."""
import json,zipfile,sys
from pathlib import Path
from detail_study import detail_scores
from progress import report
from viewer import standalone
from surface_model import read

out=Path('outputs/V6')
clip=out/'Perch-v6.rigs'
clips={'v5':Path('outputs/V5/fit-36.rigs'),'v6':clip,'mobile':clip}

def study():
    data={}
    for k in ['wide','mid','close']:
        folder=out/k
        d=data[k]=read(folder/'metrics.json')
        detail_scores(d,clips,folder)
        for key in clips:
            counts=read(folder/key/'counts.json')
            assert len(counts)==len(d['views'])==36
            for v,s in zip(d['views'],counts):
                assert (v['frame'],v['view'])==(s['i'],s['j'])
                assert 0<s['actual']<=(50000 if key=='mobile' else 200000)
            d[key].update(draws=counts,peak=max(s['actual'] for s in counts))
            print(k,key,'PSNR %.4f  RGB %.3f  detail %.4f  peak %d  wins %d'%(
                d[key]['roi_psnr_db'],d[key]['roi_mae_255'],d[key]['detail_cosine'],d[key]['peak'],
                sum(v[key]['psnr']>v['v5']['psnr'] for v in d['views'])))
    text=json.dumps(data,indent=2,allow_nan=False)
    (out/'study.json').write_text(text,'utf8')
    template=Path('web/v6_compare.html').read_text('utf8')
    (out/'index.html').write_text(template.replace('__RESULTS__',text),'utf8')
    standalone(None,out/'Player.html')
    return data

def publish(data):
    cuts=read(out/'cuts.json')
    assert all(v['max']<=int(k) for k,v in cuts['summary'].items())
    old=json.loads(Path('progress-data.js').read_text('utf8')[14:-2])['views']
    views=[['Compare v6','V6/index.html'],['Orbit v6','V6/Perch-v6.html']]+[v for v in old if not v[1].startswith('V6/')]
    c=data['close']
    report('RIGS v6 | PC tests complete',
        '384,500 source splats, 200,000 visible maximum. Choose 4× to inspect detail or switch to the fitted 50k tier. Quest 2 performance awaits a device test.',
        done=['48 dense passes and 36 mobile passes, with 108 separate Blender reference views',
              'Verified 288 stereo selections across 72 poses at four budgets',
              'Checked local playback, HTTP pages and simulated WebXR stereo on PC'],
        views=views,active='V6/index.html',
        summary='4× against Blender · V5 %.2f dB · V6 %.2f dB · Mobile %.2f dB · %.2f MB'%(
            c['v5']['roi_psnr_db'],c['v6']['roi_psnr_db'],c['mobile']['roi_psnr_db'],clip.stat().st_size/1e6))

def package():
    files=[Path('docs/formats/RIGS6.md'),Path('research/viewer.py'),Path('web/index.html'),Path('web/rigs-bundle.js'),clip,out/'Perch-v6.html',
           out/'index.html',out/'study.json',out/'Player.html',out/'cuts.json']
    for k in ['wide','mid','close']:
        for name in ['reference',*clips]:files+=list((out/k/name).glob('*.png'))
    dest=out.parent/'RIGS-v6.zip'
    with zipfile.ZipFile(dest,'w') as z:
        for f in files:z.write(f)
    with zipfile.ZipFile(dest) as z:assert z.testzip() is None

if __name__=='__main__':
    data=study()
    if '--publish' in sys.argv:publish(data)
    if '--package' in sys.argv:package()
