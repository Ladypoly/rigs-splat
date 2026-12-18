"""PC depth and view-dependent illumination comparisons for Church."""
import json,shutil,sys,cv2,numpy as np
from flow_report import root,folder,out,load,walk,curves,video,report,measure,close
dest=root/'outputs/SilkPC'
names=('Flow','Silk')
def lighting():
    data={}
    for name in names:
        stats=[]
        for i in range(6):
            frames=np.memmap(dest/f'{name}{i}.luma',dtype='uint8',mode='r',shape=(144,824,750))
            im=cv2.imread(str(out/f'{name}{i}.png')).astype('uint32')
            baseline=((29*im[:,:,0]+150*im[:,:,1]+77*im[:,:,2])>>8).astype('uint8')[::-1]
            assert np.all(frames[-6:]==baseline), f'Lighting did not return to the settled image for {name} {i}'
            diffs=[cv2.absdiff(x,y)[41:-41,38:-38] for x,y in zip(frames[12:107],frames[13:108])]
            stats.append([np.mean(diffs),np.mean([(d>1).sum() for d in diffs]),np.mean([cv2.boxFilter(d,cv2.CV_32F,(32,32)).max() for d in diffs])])
        data[name]=dict(mean=np.mean(stats,axis=0).tolist(),views=np.array(stats).tolist())
        print(name,data[name]['mean'],flush=True)
    (dest/'lighting.json').write_text(json.dumps(data,indent=2))

def publish():
    result=[]
    light=load(dest/'lighting.json')
    for name in names:
        route=load(root/'outputs/Steady'/f'{name}.json')
        for eye in ('left','right'):route[eye].pop('curve',None)
        w=load(folder/f'{name}.json')
        assert w['peak']<=62500 and route['peak']<=62500 and w['cut']==route['cut']==0
        result.append(dict(route=route,walk=w,curve=load(folder/f'{name}-curve.json'),light=light[name],close=load(out/f'{name}-quality.json')))
    (dest/'stats.js').write_text('window.flow='+json.dumps(result)+';')
    shutil.copyfile(root/'tests/silk.html',dest/'index.html')
    state=root/'progress-data.js'
    views=json.loads(state.read_text('utf8')[14:-2]).get('views',[]) if state.exists() else []
    key='SilkPC/index.html?v2'
    report('Church Silk | PC comparison ready','Compare crossings in motion and inspect the lighting measurements below. Silk is a PC experiment. Quest 2 has the five-scene Flow build installed.',
      done=['Verified Quest 2 Flow install and archive. Compared PC depth and lighting against Flow.'],
      views=[['Church Silk',key]]+[x for x in views if x[1].split('?')[0]!=key.split('?')[0]],active=key,
      summary='Silk vs Flow · PC stereo · 750 × 824 per eye · 50–62.5k')

if __name__=='__main__':
    dest.mkdir(exist_ok=True,parents=True)
    for op in sys.argv[1:]:
        if op=='lighting':lighting()
        elif op=='walk':
            for n in names:walk(n);curves(n)
        elif op=='route':measure('Silk')
        elif op=='close':
            for n in names:close(n)
        elif op=='video':video(dest,names)
        elif op=='report':publish()
        else:raise ValueError(op)
