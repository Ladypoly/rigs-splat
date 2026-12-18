"""Update the open dashboard atomically without reloading the WebGL player."""
import argparse
import datetime
import json
from pathlib import Path


def report(stage,detail,done=(),mint=None,views=None,active=None,summary=None):
    path=Path(__file__).resolve().parents[1]/'progress-data.js'
    data=json.loads(path.read_text('utf8')[14:-2]) if path.exists() else {'done':[], 'mint':''}
    data.update(stage=stage,detail=detail,updated=datetime.datetime.now().strftime('%H:%M:%S'))
    if mint:
        data['mint']=mint
    for key,value in [('views',views),('active',active),('summary',summary)]:
        if value is not None:
            data[key]=value
    data['done']=list(dict.fromkeys(data['done']+list(done)))
    import os
    tmp=path.with_suffix(f'.{os.getpid()}.tmp')
    tmp.write_text('window.report('+json.dumps(data,ensure_ascii=True,indent=2)+');',encoding='utf8')
    tmp.replace(path)


if __name__=='__main__':
    p=argparse.ArgumentParser()
    p.add_argument('stage')
    p.add_argument('detail')
    p.add_argument('--done',action='append',default=[])
    p.add_argument('--mint')
    report(**vars(p.parse_args()))
