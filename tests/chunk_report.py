"""Summarise the logs of RigsV6.Editor.Checks.ChunkFlow. Usage: chunk_report.py name [name...]"""
import csv,sys
from pathlib import Path
import numpy as np
logs=Path(__file__).resolve().parents[1]/'outputs/Chunks/log'
def table(path):
    with open(path) as f:rows=list(csv.DictReader(f))
    return {k:np.array([r[k] if k=='path' else float(r[k]) for r in rows]) for k in rows[0]}
def report(name):
    a=table(logs/f'{name}.csv');w=table(logs/f'{name}-waits.csv')
    print(f'\n{name}')
    print(f"{'':8}{'frames with':>12}{'wait for load':>15}{'wait until shown':>18}{'detail not':>11}{'not yet':>9}{'cpu ms':>20}{'':>3}{'read':>7}{'reload':>7}{'evict':>6}{'cut':>5}{'pixels':>15}")
    print(f"{'path':8}{'chunks due':>12}{'p50 p95 max':>15}{'p50 p95 max':>18}{'on show %':>11}{'loaded %':>9}{'mean p95 max':>20}{'':>3}{'MB':>7}{'s':>7}{'ions':>6}{'fade':>5}{'>5 / >20':>15}")
    for path in dict.fromkeys(a['path']):
        # The first frames load the opening view.
        warm=a['path']==path;m=warm&(a['frame']>=0);v=w['path']==path
        c={k:x[m] for k,x in a.items()};d=lambda k:c[k][-1]-c[k][0]
        q=lambda x:' '.join(f'{y:.0f}' for y in (np.percentile(x,50),np.percentile(x,95),x.max()))
        p=c['over5']>=0
        print(f"{path:8}{(c['missing']>0).mean()*100:11.1f}%{q(w['load'][v]):>15}{q(w['show'][v]):>18}{100*c['late'].sum()/c['wanted'].sum():11.2f}{100*c['absent'].sum()/c['wanted'].sum():9.2f}"
              f"{c['ms'].mean():8.2f}{np.percentile(c['ms'],95):6.2f}{c['ms'].max():6.2f}   {d('bytes')/1e6:7.1f}{d('reloads'):7.0f}{d('evictions'):6.0f}{d('interrupted'):5.0f}{c['over5'][p].mean():9.1f}{c['over20'][p].mean():6.2f}")
for name in sys.argv[1:]:report(name)
