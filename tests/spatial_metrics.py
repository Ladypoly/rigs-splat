"""Report pooled RGB PSNR and per-view SSIM for the fixed Haus test route."""
from pathlib import Path
import numpy as np, csv, json
from PIL import Image
from skimage.metrics import structural_similarity
root=Path(__file__).resolve().parents[1]/'outputs'/'Spatial'
def rgb(p):
    im=np.asarray(Image.open(p).convert("RGB"))
    assert im.shape==(576,576,3) and im.std()>10
    return im

def compare(folder,mode):
    f=root/('quest' if folder=='fast' else folder)
    if folder=='fast' and mode=='spatial': mode='fast'
    with (f/(mode+'.csv')).open() as source:
        rows=[{k:int(v) for k,v in row.items()} for row in csv.DictReader(source)]
    assert len(rows)==4
    for i,row in enumerate(rows):
        assert i==row['view'] and 0<row['selected']<=row['budget']<=200000
        assert row['process']>0 and row['loads']-row['evictions']==row['resident']
        if mode=='spatial' and folder!='quest50':
            assert row['originals']>0 and row['budget']==200000
        x=rgb(f/f'{mode}{i}.png')
        y=rgb(root/'reference'/f'{i%3}.png')
        row['mse']=float(np.mean((x.astype('f8')-y)**2))
        row['psnr']=float(10*np.log10(65025/row['mse']))
        row['ssim']=float(structural_similarity(x,y,channel_axis=2,data_range=255))
    if mode=='spatial':
        rgb(f/'cold.png')
        assert rows[-1]['bytes']<(root/'Haus-Spatial.rigs').stat().st_size
    return dict(psnr=float(10*np.log10(65025/np.mean([r['mse'] for r in rows[:3]]))),
        ssim=float(np.mean([r['ssim'] for r in rows[:3]])),
        process=max(r['process'] for r in rows),gpu=rows[0]['gpu'],selected=max(r['selected'] for r in rows),
        total=rows[-1]['bytes'],revisit=rows[-1]['bytes']-rows[-2]['bytes'],rows=rows)
report={}
for device in ['pc','quest','quest50','fast']:
    report[device]=[compare(device,m) for m in ['baseline','spatial']]
    for item in report[device]:
        print(device,round(item['psnr'],3),round(item['ssim'],4),item['process'],item['gpu'],item['selected'],item['total'],item['revisit'])
(root/'metrics.json').write_text(json.dumps(report,indent=2))
(root/'metrics.js').write_text('window.haus='+json.dumps(report)+';')
