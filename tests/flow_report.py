"""Paired Unity walk-through. Encode only the replay, measure raw frames."""
import json,shutil,subprocess,sys
from pathlib import Path
import cv2,numpy as np
from detail_report import root,load,report,out,walk,measure
from close_quality import measure as close
folder=out/'Walk'
dest=root/'outputs/FlowPC'

def video(destination=dest, names=('Control','Flow')):
    destination.mkdir(exist_ok=True,parents=True)
    inputs=[]
    for name in names:
        path=folder/(name+'.rgba')
        assert path.stat().st_size==360*824*750*4
        x=np.memmap(path,dtype='uint8',mode='r',shape=(360,824,750,4))
        for i in [0,180,360,540]:
            assert np.array_equal(x[i//2,::-1,:,:3],cv2.imread(str(folder/f'{name}{i}.png'))[:,:,::-1])
        inputs+=['-f','rawvideo','-pixel_format','rgba','-framerate','36','-video_size','750x824','-i',str(path)]
    subprocess.run(['ffmpeg','-loglevel','error','-y',*inputs,'-filter_complex','[0:v][1:v]hstack=inputs=2,vflip,format=yuv420p',
      '-c:v','libx264','-preset','fast','-crf','15','-movflags','+faststart',str(destination/'walk.mp4')],check=True)

def curves(name):
    raw=np.memmap(folder/(name+'.raw'),dtype='uint8',mode='r',shape=(1326,2,824,750))
    patches=[]
    for x,y in raw[354:1074]:
        delta=cv2.absdiff(x,y)[41:-41,38:-38]
        patches.append(round(float(cv2.boxFilter(delta,cv2.CV_32F,(32,32)).max()),3))
    (folder/(name+'-curve.json')).write_text(json.dumps(patches))

def isolate(track):
    end=720 if track=='Corner' else 1800
    results={}
    for name in ['Control','Flow']:
        directory=dest/track
        trace=np.genfromtxt(directory/(name+'.csv'),names=True,delimiter=',')
        baseline=folder/(name+'.csv') if track=='Corner' else root/'outputs/Steady'/('Refit.csv' if name=='Control' else 'Flow.csv')
        original=np.genfromtxt(baseline,names=True,delimiter=',')
        assert len(trace)==end+612 and np.all(trace['selected']<=62500)
        assert np.all((trace['target']>=50000)&(trace['target']<=62500))
        matches=np.count_nonzero(original['selected']==trace['selected'])
        results[name]={'matchingSelectionCounts':int(matches),'total':len(trace)}
        for side,step,suffix in [('left',1,''),('right',6,'-right')]:
            frames=np.arange(-354,end+252,step)
            pairs=np.memmap(directory/(name+suffix+'.raw'),dtype='uint8',mode='r',shape=(len(frames),2,824,750))
            metrics=[]
            for frame,(x,y) in zip(frames,pairs):
                if not 0<=frame<end or (end==1800 and frame in [576,577,864,865,1152,1153,1440,1441]):continue
                delta=cv2.absdiff(x,y)[41:-41,38:-38]
                hist=cv2.calcHist([delta],[0],None,[256],[0,256]).ravel()
                metrics.append([frame,hist[6:].sum(),hist[21:].sum(),delta.mean(),cv2.boxFilter(delta,cv2.CV_32F,(32,32)).max()])
            m=np.array(metrics,dtype=float)
            results[name][side]=dict(small=m[:,1].mean(),large=m[:,2].mean(),mae=m[:,3].mean(),patch95=np.percentile(m[:,4],95),
                peak=m[:,2].max(),worst=int(m[m[:,2].argmax(),0]),samples=len(m))
        print(track,name,results[name],flush=True)
    (directory/'isolation.json').write_text(json.dumps(results,indent=2))

def publish():
    dest.mkdir(exist_ok=True,parents=True)
    data=[]
    for name,run in [('Refit','Control'),('Flow','Flow')]:
        route=load(root/'outputs/Steady'/f'{name}.json')
        for side in ['left','right']:route[side].pop('curve',None)
        data.append(dict(close=load(out/f'{name}-quality.json'),route=route,walk=load(folder/f'{run}.json'),curve=load(folder/f'{run}-curve.json')))
        for track in ('Corner','Route'):
            isolated=load(dest/track/'isolation.json')[run]
            assert isolated['matchingSelectionCounts']==isolated['total']
            data[-1][track]=isolated
    (dest/'stats.js').write_text('window.flow='+json.dumps(data)+';')
    shutil.copyfile(root/'tests/flow.html',dest/'index.html')
    state=root/'progress-data.js'
    views=json.loads(state.read_text('utf8')[14:-2]).get('views',[]) if state.exists() else []
    key='FlowPC/index.html?v2'
    report('Church Flow | PC comparison ready','Play the approach or drag the timeline to inspect a transition. In Unity choose Flow and press G for the corner.',
      done=['Compared Church Detail and Flow on the same scan, with identical cameras and adaptive limits.'],
      views=[['Church Flow',key]]+[x for x in views if x[1].split('?')[0]!=key.split('?')[0]],active=key,
      summary='Church Flow · PC stereo · 750 × 824 per eye · 50–62.5k')

if __name__=='__main__':
    for op in sys.argv[1:]:
        if op in ('Corner','Route'):isolate(op)
        elif op=='walk':
            for n in ('Control','Flow'):walk(n);curves(n)
        elif op=='close':close('Flow')
        elif op=='route':measure('Flow')
        elif op=='video':video()
        elif op=='report':publish()
        else:raise ValueError(op)
