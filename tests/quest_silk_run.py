"""Launch explicit off-head routes on one verified Quest 2. Run only with the headset resting."""
import argparse, csv, re, subprocess as sp, sys, time
from pathlib import Path
sys.path.insert(0,str(Path(__file__).resolve().parents[1]/'research'))
from progress import report

out=Path('outputs/QuestSilk')
package='com.sidequest.rigs'
device_dir='/sdcard/Android/data/'+package+'/files/'
def run(serial,names):
    base=['adb','-s',serial]
    def adb(*args):
        return sp.check_output(base+list(args),timeout=30,text=True,errors='replace').strip()
    if adb('shell','getprop','ro.product.model')!='Quest 2':raise ValueError('Quest 2 required')
    out.mkdir(exist_ok=True,parents=True)
    for tag in names:
        if any(sp.run(base+['shell','pidof',p],capture_output=True).stdout.strip() for p in (package,'com.rigs.haus')):
            raise RuntimeError('Viewer already running')
        parsed=re.fullmatch(r'(Flow|Silk|High|Ultra|Range|Fov)(Church|Haus|Lioness)(2?)',tag)
        if not parsed:raise ValueError(tag)
        mode,scene,repeat=parsed.groups()
        test='ab'+mode+scene
        stats=adb('shell','dumpsys','battery')
        level=int(re.search(r'level: (\d+)',stats)[1])
        print('Starting',tag,level,'%',flush=True)
        if level<6 or int(re.search(r"temperature: (\d+)",stats)[1])>=440:raise RuntimeError('Battery or thermal pause')
        report(f'Quest 2 | {scene} · {mode}',f'Running the 1,800-frame stereo route. Measurements use local archives.')
        log=out/(tag+'.log')
        shots=not repeat and mode in ('Flow','Silk','Range','Fov')
        with log.open('wb') as f:
            proc=sp.Popen(base+['logcat','-T','1','-v','threadtime','-s','Unity:I','VrApi:I','AndroidRuntime:E','Vulkan_Utils:W','Adreno-GSL:W'],stdout=f,stderr=sp.STDOUT)
            try:
                adb('shell','am','start','-n',package+'/com.unity3d.player.UnityPlayerGameActivity','--es','hausTest',test,'--es','timingOnly','no' if shots else 'yes')
                start=time.time()
                route=False
                while True:
                    time.sleep(1)
                    text=log.read_text(errors='replace')
                    if 'Quest comparison complete '+test in text:break
                    if 'VK_ERROR' in text or 'log_gpu_snapshot' in text or (text.count('RIGS sample mode=')>=3 and 'RIGS instances=' not in text):
                        raise RuntimeError('GPU health check failed '+tag)
                    if time.time()-start>10 and not sp.run(base+['shell','pidof',package],capture_output=True).stdout.strip():
                        raise RuntimeError('Viewer stopped '+tag)
                    if not route and 'Haus route complete '+test in text:
                        route=True
                        if shots:report('Quest 2 | '+tag,'Timing recorded. Measuring brightness changes at matched camera poses on the headset.')
                    if 'FATAL EXCEPTION' in text or ' E Unity' in text and 'Exception:' in text or time.time()-start>165 or (time.time()-start>42 and 'Haus route begin '+test not in text):
                        raise RuntimeError('Incomplete route '+tag+' see '+str(log))
            finally:
                proc.terminate();proc.wait(timeout=6)
                adb('shell','am','force-stop',package)
        def pull(suffix):
            dest=out/(tag+suffix)
            adb('pull',device_dir+test+suffix,str(dest))
            return dest
        a=list(csv.DictReader(pull('.csv').open()))
        assert len(a)==1800 and all(50000<=int(r['target'])<=62500 and 0<int(r['selected'])<=62500 for r in a)
        widths={int(r['width']) for r in a}
        fps=len(a)*1000/sum(float(r['ms']) for r in a)
        if mode in ('Flow','Silk','Range','Fov'):assert widths=={750},widths
        print(tag,round(fps,2),widths,flush=True)
        if shots:
            pull('-quality.csv')
            for n in range(3):
                for frame in (0,24,48):pull(f'-{n}-{frame}.png')
        report('Quest 2 | '+tag+' recorded',f'{fps:.1f} fps average at {min(widths)}px per eye. Checking the next run.',done=[f'{tag} · {fps:.1f} fps · {min(widths)}px · 1,800 frames'])
if __name__=='__main__':
    parser=argparse.ArgumentParser()
    parser.add_argument('--serial',required=True)
    parser.add_argument('--resting',required=True,action='store_true')
    parser.add_argument('names',nargs='+')
    opts=parser.parse_args()
    # Only one host process may issue routes, including across package changes.
    out.mkdir(exist_ok=True,parents=True)
    import msvcrt
    with (out/'routes.lock').open('a+b') as lock:
        lock.seek(0)
        msvcrt.locking(lock.fileno(),msvcrt.LK_NBLCK,1)
        run(opts.serial,opts.names)
