"""Church alone against Church with twelve objects on one resting Quest 2, in the order alone, objects, objects, alone.
Installs the test build and copies the objects first. The viewer draws nothing until the headset counts as worn.
--results only prints what was recorded."""
import argparse,csv,json,re,subprocess as sp,time
from pathlib import Path
import numpy as np
root=Path(__file__).resolve().parents[1];package='com.sidequest.rigs'
media='/sdcard/Android/media/'+package+'/RIGS/props/';data='/sdcard/Android/data/'+package+'/files/abFlowChurch.csv'
objects={'lioness.rigs':'outputs/Motion/scans/lioness.rigs','sh3.rigs':'outputs/Formats/sh3.rigs','ring-sh3.rigs':'outputs/Formats/ring-sh3.rigs'}
def main(serial,apk,out,order,key='props'):
    base=['adb','-s',serial]
    def adb(*a,timeout=60):return sp.check_output(base+list(a),text=True,errors='replace',timeout=timeout).strip()
    def alive():return sp.run(base+['shell','pidof',package],capture_output=True).stdout.strip()
    def heat():return int(re.search(r'temperature: (\d+)',adb('shell','dumpsys battery'))[1])/10
    assert adb('shell','getprop ro.product.model')=='Quest 2'
    if alive():raise RuntimeError('Viewer already running')
    assert 'Success' in adb('install','-r',str(apk),timeout=180)
    adb('shell','mkdir -p '+media)
    for name,path in objects.items():adb('push',str(root/path),media+name,timeout=300)
    first=None
    for n,props in enumerate(order):
        tag=f'{n}-{props}';log=out/(tag+'.log');out.mkdir(parents=True,exist_ok=True)
        if (out/(tag+'.csv')).exists():continue
        level=int(re.search(r'level: (\d+)',adb('shell','dumpsys battery'))[1]);began=time.time()
        while first and heat()>first+1 and time.time()-began<240:time.sleep(5)
        warm=heat();first=first or warm
        if level<6 or warm>=44:raise RuntimeError(f'Battery {level}%, {warm} C')
        print('Starting',tag,level,'%',warm,'C',flush=True)
        adb('shell','rm -f '+data)
        with log.open('wb') as f:
            proc=sp.Popen(base+['logcat','-T','1','-v','threadtime','-s','Unity:V','VrApi:I','AndroidRuntime:E','Vulkan_Utils:W','Adreno-GSL:W'],stdout=f,stderr=sp.STDOUT)
            try:
                adb('shell','am','start','-n',package+'/com.unity3d.player.UnityPlayerGameActivity','--es','hausTest','abFlowChurch','--es','timingOnly','yes','--es',key,str(props))
                start=time.time()
                while 'Quest comparison complete' not in (text:=log.read_text(errors='replace')):
                    time.sleep(1)
                    if 'VK_ERROR' in text or 'log_gpu_snapshot' in text:raise RuntimeError('GPU health check failed '+tag)
                    if time.time()-start>10 and not alive():raise RuntimeError('Viewer stopped '+tag)
                    if 'FATAL EXCEPTION' in text or 'RIGS prop failed' in text or time.time()-start>240:raise RuntimeError('Incomplete '+str(log))
            finally:
                proc.terminate();proc.wait(timeout=6);adb('shell','am','force-stop',package)
        adb('pull',data,str(out/(tag+'.csv')))
        (out/(tag+'.json')).write_text(json.dumps(dict(start=warm,end=heat(),battery=level)))
def results(out):
    for p in sorted(out.glob('*-*.csv')):
        a=list(csv.DictReader(p.open()));ms=np.array([float(r['ms']) for r in a]);total=np.array([int(r['all']) for r in a])
        text=p.with_suffix('.log').read_text(errors='replace')
        # VrApi writes one line a second. Keep those inside the timed route.
        lines=text.splitlines();begin=next(i for i,l in enumerate(lines) if 'Haus route begin' in l);end=next(i for i,l in enumerate(lines) if 'Haus route complete' in l)
        gpu=[float(m[1]) for l in lines[begin:end] if (m:=re.search(r'App=([\d.]+)ms',l))];cpu=[float(m[1]) for l in lines[begin:end] if (m:=re.search(r'CPU&GPU=([\d.]+)ms',l))]
        print(p.stem,dict(frames=len(a),fps=round(len(a)*1000/ms.sum(),1),p95=round(float(np.percentile(ms,95)),1),late=int((ms>20.8).sum()),width=sorted({int(r['width']) for r in a}),
            world=round(np.mean([int(r['selected']) for r in a])),all=round(total.mean()),most=int(total.max()),gpu=round(np.mean(gpu),2) if gpu else None,both=round(np.mean(cpu),2) if cpu else None))
if __name__=='__main__':
    p=argparse.ArgumentParser(description=__doc__);p.add_argument('--serial');p.add_argument('--resting',action='store_true');p.add_argument('--results',action='store_true')
    p.add_argument('--apk',type=Path,default=root/'outputs/Scene/RIGS-scene.apk');p.add_argument('--out',type=Path,default=root/'outputs/Scene/quest');p.add_argument('--order',default='0,12,12,0')
    p.add_argument('--heads',action='store_true',help='the numbers in --order are lioness heads in a ring around the start');o=p.parse_args()
    if o.serial:
        assert o.resting,'Run only with the headset awake and off-head';main(o.serial,o.apk.resolve(strict=True),o.out,[int(x) for x in o.order.split(',')],'heads' if o.heads else 'props')
    results(o.out)
