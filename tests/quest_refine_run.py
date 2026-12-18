"""Compare the original and refitted Church on one resting Quest 2, in the order old, new, new, old.
Needs the refitted file active as Church-Refit.rigs, or Church-Refit.new, and the original as Church-Refit.old.
Ends with the refitted one active. The viewer draws nothing until the headset's wear sensor is covered."""
import argparse,json,re,subprocess as sp,sys,time
from pathlib import Path
root=Path(__file__).resolve().parents[1];sys.path[:0]=[str(root/'research'),str(root/'tests')]
import numpy as np,cv2
import quest_silk_run as runner
from progress import report
out=root/'outputs/Refine/quest';folder='/sdcard/Android/media/com.sidequest.rigs/RIGS/'
def main(serial):
    def sh(cmd):return sp.check_output(['adb','-s',serial,'shell',cmd],text=True,timeout=60).strip()
    assert sh('getprop ro.product.model')=='Quest 2'
    names=sh('ls '+folder).split()
    if 'Church-Refit.new' not in names and {'Church-Refit.old','Church-Refit.rigs'}<=set(names):
        sh(f'mv {folder}Church-Refit.rigs {folder}Church-Refit.new');names=sh('ls '+folder).split()
    assert {'Church-Refit.old','Church-Refit.new'}<=set(names) and 'Church-Refit.rigs' not in names
    temps={}
    def heat():return int(re.search(r'temperature: (\d+)',sh('dumpsys battery'))[1])/10
    try:
        for n,which in enumerate(('old','new','new','old')):
            # Start every run at a similar temperature. Give up waiting after four minutes.
            first=temps.get('0-old');began=time.time()
            while first and heat()>first+1 and time.time()-began<240:time.sleep(10)
            run=out/f'{n}-{which}';run.mkdir(parents=True,exist_ok=True);temps[f'{n}-{which}']=heat()
            sh(f'mv {folder}Church-Refit.{which} {folder}Church-Refit.rigs')
            try:
                runner.out=run
                runner.run(serial,['FlowChurch' if n<2 else 'FlowChurch2'])
            finally:sh(f'mv {folder}Church-Refit.rigs {folder}Church-Refit.{which}')
            temps[f'{n}-{which}-end']=heat()
    finally:sh(f'mv {folder}Church-Refit.new {folder}Church-Refit.rigs')
    (out/'temps.json').write_text(json.dumps(temps,indent=1))
def results():
    import quest_silk_results as q
    from steady_quality import gradient
    data={}
    for n,which in enumerate(('old','new','new','old')):
        q.out=out/f'{n}-{which}';r=q.timing('FlowChurch' if n<2 else 'FlowChurch2')
        if n<2:
            a=np.genfromtxt(q.out/'FlowChurch-quality.csv',names=True,delimiter=',');assert len(a)==144 and max(a['selected'])<=62500
            r.update(over5=float(a['over5'].mean()),over20=float(a['over20'].mean()));e=[]
            for j in range(3):
                for f in (0,24,48):
                    g,h=[gradient(cv2.imread(str(p))) for p in (root/f'outputs/QuestSilk/refChurch-{j}-{f}.png',q.out/f'FlowChurch-{j}-{f}.png')];m=g>12
                    e.append(100*np.minimum(g[m],h[m]).sum()/g[m].sum())
            r['edge']=float(np.mean(e))
        r={k:(round(float(v),2) if isinstance(v,(float,int,np.number)) else v) for k,v in r.items() if k!='trend'};data[f'{n}-{which}']=r;print(n,which,r)
    (out/'results.json').write_text(json.dumps(data,indent=1))
if __name__=='__main__':
    p=argparse.ArgumentParser(description=__doc__);p.add_argument('--serial');p.add_argument('--resting',action='store_true');p.add_argument('--results',action='store_true');o=p.parse_args()
    if o.serial:
        assert o.resting,'Run only with the headset awake and off-head';main(o.serial)
    results()
