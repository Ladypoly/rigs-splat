"""Summarize only the worn interval of this Quest 2 run and the three PSS snapshots per mode."""
import json,re,statistics
from pathlib import Path
out=Path('outputs/UnityStream')
def read(name):return (out/(name+'.txt')).read_text(encoding="utf-8-sig")
def memory(*runs):
    rows=[int(v) for run in runs for v in re.findall(r'TOTAL PSS:\s+(\d+)',read(run+'-ram'))]
    assert len(rows)==3
    return dict(pssKiB=rows,medianMiB=statistics.median(rows)/1024)
def interval(name):
    for line in read(name).splitlines():
        if '16:33:07' <= line.split()[1] < '16:33:27':yield line
fps=[int(re.search('FPS=(\d+)/',l)[1]) for l in interval('worn-fps')]
counts=[int(re.search('instances=(\d+)',l)[1]) for l in interval('worn') if 'vertices=6' in l]
poses=[float(re.search('poses=([0-9.]+)',l)[1]) for l in interval('worn') if 'single=True' in l]
assert len(fps)==20 and len(counts)==10 and 0<min(counts)<=max(counts)<=50000
a,b=memory('eager'),memory('worn','stream2')
report=dict(device="Quest 2",connection="USB loopback",build="Development, before controller update",eager=a,stream=b,
    reductionPercent=100*(1-b['medianMiB']/a['medianMiB']),steadySeconds=20,fps=fps,meanFPS=statistics.mean(fps),
    medianPoses=statistics.median(poses),selected=counts)
print(report)
(out/'quest.json').write_text(json.dumps(report,indent=2))
