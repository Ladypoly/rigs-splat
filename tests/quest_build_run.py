"""Compare two builds of the app on the same Church on one resting Quest 2, in the order old, new, new, old.
Ends with the new build installed. The viewer draws nothing until the headset counts as worn."""
import argparse,json,re,subprocess as sp,sys,time
from pathlib import Path
root=Path(__file__).resolve().parents[1];sys.path[:0]=[str(root/'research'),str(root/'tests')]
import quest_silk_run as runner
import quest_refine_run as refine
def main(serial,old,new):
    def adb(*a,timeout=60):return sp.check_output(['adb','-s',serial,*a],text=True,timeout=timeout).strip()
    assert adb('shell','getprop ro.product.model')=='Quest 2'
    def heat():return int(re.search(r'temperature: (\d+)',adb('shell','dumpsys battery'))[1])/10
    def alive():return sp.run(['adb','-s',serial,'shell','pidof',runner.package],capture_output=True).stdout.strip()
    def install(apk):
        assert 'Success' in adb('install','-r',str(apk),timeout=180),apk
        # The headset can drop a launch right after an install. Open the app once before the timed run.
        for _ in range(3):
            adb('shell','am','start','-n',runner.package+'/com.unity3d.player.UnityPlayerGameActivity');began=time.time()
            while not alive() and time.time()-began<20:time.sleep(.5)
            if alive():
                time.sleep(5);ok=alive();adb('shell','am','force-stop',runner.package)
                if ok:return
        raise RuntimeError('The app does not start, look for a dialog in the headset')
    saved=refine.out/'temps.json';temps=json.loads(saved.read_text()) if saved.exists() else {};installed=None
    try:
        for n,(which,apk) in enumerate((('old',old),('new',new),('new',new),('old',old))):
            # A restarted comparison keeps the runs that finished.
            if (refine.out/f'{n}-{which}'/f"FlowChurch{'' if n<2 else 2}.csv").exists():continue
            if installed!=apk:install(apk);installed=apk
            # Start every run at a similar temperature. Give up waiting after four minutes.
            first=temps.get('0-old');began=time.time()
            while first and heat()>first+1 and time.time()-began<240:time.sleep(5)
            tag=f'{n}-{which}';run=refine.out/tag;run.mkdir(parents=True,exist_ok=True);temps[tag]=heat()
            runner.out=run;runner.run(serial,['FlowChurch' if n<2 else 'FlowChurch2']);temps[tag+'-end']=heat();saved.write_text(json.dumps(temps,indent=1))
    finally:install(new)
if __name__=='__main__':
    p=argparse.ArgumentParser(description=__doc__);p.add_argument('--serial');p.add_argument('--resting',action='store_true')
    p.add_argument('--old',type=Path);p.add_argument('--new',type=Path);p.add_argument('--out',type=Path,default=root/'outputs/Refine/quest-far');o=p.parse_args()
    refine.out=o.out.resolve()
    if o.serial:
        assert o.resting,'Run only with the headset awake and off-head';main(o.serial,o.old.resolve(strict=True),o.new.resolve(strict=True))
    refine.results()
