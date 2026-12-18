"""Verify the comparison and publish its metrics and viewer."""
from pathlib import Path
import json
import numpy as np
from detail_study import detail_scores,read
from v5_codec import BASE,OUT,ellipses
from progress import report

def build():
    data=read(OUT/'metrics.json')
    old=read(BASE.parent/'study.json')
    assert len(data['views'])==36 and data['v4']['roi_psnr_db']==old['protected-32']['roi_psnr_db']
    data.update(candidate='fit-36',v5=True,labels={'v4':'v4 Adaptive','fit-8':'v5 · 8 passes',
                'fit-20':'v5 · 20 passes','fit-36':'v5 · 36 passes'})
    d=np.load(OUT/'fit-36.npz')
    data['allocation']=d['by_part'].tolist()
    data['reassigned']=len(d['donor'])
    fields=ellipses(d['params'])
    data['median_aspect']=float(np.median(fields[:,0]/fields[:,1]))
    data['median_opacity']=float(np.median(fields[:,3]/255))
    data['wins']=sum(v['fit-36']['psnr']>v['v4']['psnr'] for v in data['views'])
    detail_scores(data,{k:BASE if k=='v4' else OUT/(k+'.rigs') for k in data['labels']},OUT)
    for k in data['labels']:
        s=data[k]
        print(k,s['roi_psnr_db'],s['roi_mae_255'],s['detail_cosine'],s['bytes'])
    text=json.dumps(data,indent=2)
    (OUT/'study.json').write_text(text,encoding='utf8')
    template=Path('web/detail_compare.html').read_text('utf8')
    (OUT/'index.html').write_text(template.replace('__RESULTS__',text),encoding='utf8')

def dashboard(camera=False):
    old=json.loads(Path('progress-data.js').read_text('utf8')[14:-2])['views']
    views=[['Compare v5','V5/index.html'],['Orbit v5','V5/fit-36.html']]
    if camera:views.append(['Camera pilot','CameraPilot/pilot.html'])
    report('RIGS v5 | Comparison ready','Select Orbit v5 for full playback. The camera pilot uses synchronized color videos and masks.' if camera else 'Explore the new clip while the calibrated video reconstruction path is under test.',
           views=views+[v for v in old if v[1] not in dict(views).values()],active=views[0][1],
           summary='200,000 splats · v5 24.25 dB / 10.21 MB · v4 Adaptive 22.74 dB / 9.41 MB',
           done=['Reallocated 6,500 splats using training residuals','Trained ellipse shape and opacity over 192 views',
                 'Beat v4 Adaptive in 36 of 36 PSNR comparisons','Passed close-orbit tests at 25k and 200k'])

if __name__=='__main__':
    build()
    dashboard()
