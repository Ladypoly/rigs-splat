"""PC stereo audit. Compare successive selections at the exact same camera pose."""
from steady_quality import out, quality
import cv2,numpy as np,json,sys
snaps=np.array([576,864,1152,1440])
def pairs(name,right=False):
    frames=np.arange(-354,2052,6 if right else 1)
    raw=np.memmap(out/(name+('-right' if right else '')+'.raw'),dtype='u1',mode='r',shape=(len(frames),2,824,750))
    stats=[]
    for a,b in raw:
        delta=cv2.absdiff(a,b)[41:-41,38:-38]
        hist=cv2.calcHist([delta],[0],None,[256],[0,256]).ravel()
        stats.append([delta.mean(),hist[3:].sum(),hist[6:].sum(),hist[21:].sum(),cv2.boxFilter(delta,cv2.CV_32F,(32,32)).max()])
    stats=np.asarray(stats,dtype=float)
    results={}
    moving=(frames>=0)&(frames<1800)&~np.isin(frames,np.r_[snaps,snaps+1])
    for key,sel in [('load',frames<0),('moving',moving),('settle',frames>=1800),('tail',frames>=2016)]:
        x=stats[sel]
        results[key]=dict(samples=len(x),mae=x[:,0].mean(),tiny=x[:,1].mean(),small=x[:,2].mean(),large=x[:,3].mean(),
             peak=x[:,3].max(),patch95=np.percentile(x[:,4],95),patchMax=x[:,4].max(),p99=np.percentile(x[:,3],99),
             worst=int(frames[sel][np.argmax(x[:,3])]))
    results['turns']=stats[np.isin(frames,snaps),3].tolist()
    results['after']=stats[np.isin(frames,snaps+1),3].tolist()
    if not right:
        sample=moving&(((frames>=40)&(frames<160))|((frames>=550)&(frames<640))|((frames>=1125)&(frames<1220)))
        results['legacy301']=stats[sample,3].mean()
        results['curve']=[round(float(row[4]),2) if ok else None for row,ok in zip(stats, moving)][354:2154]
    return results

def measure(name):
    trace=np.genfromtxt(out/f'{name}.csv',names=True,delimiter=',')
    assert len(trace)==2412 and np.all(trace['selected']<=62500) and np.all(trace['drawn']<=trace['selected'])
    assert trace['missing'][-1]==0 and trace['target'][-1]==62500 and np.all((trace['target']>=50000)&(trace['target']<=62500))
    t=trace[360:2160]
    last=t[-1]
    result=dict(peak=int(trace['selected'].max()),drawn=t['drawn'].mean(),pending=t['missing'].mean(),
      ready=100*last['ready']/last['entries'],loads=int(last['loads']),traffic=last['bytes']/1e6,
      outside=100*np.ptp(t['offscreen'])/np.ptp(t['loads']),switch=int(np.ptp(t['changes'])),jumps=int(np.ptp(t['changes']-t['blends'])),cut=int(np.ptp(t['interrupted'])))
    result['snapDraws']=t['drawn'][snaps].tolist()
    result['quality']=quality(name,out)
    result['low']=sum(int((cv2.imread(str(out/f'{name}{i}-alpha.png'),-1)[:,:,3]<128).sum()) for i in [11,431,1007,1583])
    result['left']=pairs(name)
    result['right']=pairs(name,True)
    print(name,result['quality']['mean'],result['left']['moving'],result['right']['moving']['large'],result['jumps'],result['cut'],result['low'],flush=True)
    (out/f'{name}.json').write_text(json.dumps(result,indent=2))
    return result
if __name__=='__main__':
    for name in sys.argv[1:]:measure(name)
    summary={p.stem:json.loads(p.read_text()) for p in out.glob('*.json') if p.stem in ('Smooth','Stable','Nested','Stages','Crisp','D20')}
    (out/'stats.js').write_text('window.stats='+json.dumps(summary)+';')
