"""Rebuild the local sharpness dashboard from the Unity and reference outputs."""
import sys,json,shutil,cv2
from pathlib import Path
import numpy as np
from close_quality import out,score
root=Path(__file__).resolve().parents[1]
sys.path.insert(0,str(root/'research'))
from progress import report
from steady_metrics import measure

def walk(name):
    folder=out/'Walk'
    trace=np.genfromtxt(folder/f'{name}.csv',names=True,delimiter=',')
    assert len(trace)==1332 and trace['missing'][-1]==0 and max(trace['selected'])<=62500
    assert min(trace['target'])>=50000 and max(trace['target'])<=62500
    results={'peak':int(trace['selected'].max()),'cut':int(trace['interrupted'][-1]),'bytes':int(trace['bytes'][-1])}
    for eye,step,suffix in [('left',1,''),('right',6,'-right')]:
        frames=np.arange(-354,972,step)
        raw=np.memmap(folder/(name+suffix+'.raw'),dtype='u1',mode='r',shape=(len(frames),2,824,750))
        updates=[]
        for a,b in raw[(354//step):(1074//step)]:
            delta=cv2.absdiff(a,b)[41:-41,38:-38]
            updates.append([(delta>5).sum(),(delta>20).sum(),delta.mean(),cv2.boxFilter(delta,cv2.CV_32F,(32,32)).max()])
        x=np.array(updates)
        results[eye]=dict(small=x[:,0].mean(),large=x[:,1].mean(),mae=x[:,2].mean(),patch95=np.percentile(x[:,3],95),peak=x[:,1].max())
    results['corner']=score(cv2.imread(str(out/'ref5.png')),cv2.imread(str(folder/f'{name}360.png'))).tolist()
    print(name,results,flush=True)
    (folder/(name+'.json')).write_text(json.dumps(results,indent=2))

def load(f):
    return json.loads(f.read_text('utf-8'))
def publish(preset):
    data={}
    for name in ('Steady',preset):
        data[name]=load(out/f'{name}-quality.json')
        data[name]['pages']=6144 if name=='Steady' else 12288
        archive=Path('outputs/Steady/Church-Nested.rigs') if name=='Steady' else out/'Church-Refit.rigs'
        data[name]['size']=archive.stat().st_size/1e9
        path=Path('outputs/Steady')/('Nested.json' if name=='Steady' else name+'.json')
        info=load(path)
        for eye in ('left','right'):info[eye].pop('curve',None)
        data[name]['route']=info
        data[name]['walk']=load(out/'Walk'/f'{name}.json')
    (out/'stats.js').write_text('window.detail='+json.dumps(data)+';window.preset='+json.dumps(preset)+';')
    shutil.copyfile(root/'tests/detail.html',out/'index.html')
    state=root/'progress-data.js'
    views=json.loads(state.read_text('utf8')[14:-2]).get('views',[]) if state.exists() else []
    key='DetailPC/index.html?v2'
    report('Church Detail | PC comparison ready','Drag the divider at the grass corner. Select another view to inspect stonework, the approach and the wider route.',
      done=['Tested six close views, a 720-frame approach and the 1,800-frame Church route on PC.'],
      views=[['Church Detail',key]]+[x for x in views if x[1].split('?')[0]!=key.split('?')[0]],active=key,
      summary='Church Detail · PC stereo · 750 × 824 per eye · 50–62.5k')
if __name__=='__main__':
    for name in sys.argv[2:]:
        {'walk':walk,'route':measure,'report':publish}[sys.argv[1]](name)
