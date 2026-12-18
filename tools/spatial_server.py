"""Two immutable local RGS6 clips. No directory access. Supports Quest USB reverse."""
from http.server import BaseHTTPRequestHandler,ThreadingHTTPServer
import hashlib,mmap,time
from pathlib import Path
import re,sys
root=Path(__file__).resolve().parents[1]
def clip(file):
    with file.open('rb') as f: data=mmap.mmap(f.fileno(),0,access=mmap.ACCESS_READ)
    return data,'"'+hashlib.sha256(data).hexdigest()+'"'
base=root/'outputs' if (root/'outputs/Spatial/Haus-Spatial.rigs').exists() else root
clips={'/spatial.rigs':clip(base/'Spatial/Haus-Spatial.rigs'),'/baseline.rigs':clip(base/'Formats/haus.rigs')}
port=8807 if '--quest' in sys.argv else 8806
if port==8807:
    flow=base/'DetailPC/Church-Refit.rigs'
    if flow.is_file():clips['/church-refit.rigs']=clip(flow)
    clips['/tree.rigs']=clip(base/'V6/Perch-v6.rigs')
    for url,rel in [('/lioness-spatial.rigs','Motion/scans/Lioness-Spatial.rigs'),('/mma.rigs','MMA/mma.rigs'),('/church-fine.rigs','Surface/Church-Fine.rigs'),('/church-spatial.rigs','Residency/Church-Spatial.rigs')]:
        if (base/rel).is_file():clips[url]=clip(base/rel)
    for name in ('lioness','church'):
        path=base/'Motion/scans'/(name+'.rigs')
        if path.is_file():clips['/'+name+'.rigs']=clip(path)
class Handler(BaseHTTPRequestHandler):
    protocol_version='HTTP/1.1'
    disable_nagle_algorithm=True
    def log_message(self,*args):pass
    def do_GET(self):
        if self.path not in clips:return self.send_error(404)
        data,tag=clips[self.path]
        if self.headers.get('If-Match',tag)!=tag:return self.send_error(412)
        bounds=re.fullmatch(r'bytes=(\d+)-(\d+)',self.headers.get('Range',''))
        if not bounds:return self.send_error(416)
        a,b=map(int,bounds.groups())
        if not 0<=a<=b<len(data):return self.send_error(416)
        self.send_response(206)
        self.send_header('Content-Range',f'bytes {a}-{b}/{len(data)}')
        self.send_header('Content-Length',str(b-a+1))
        self.send_header('ETag',tag)
        self.send_header('Content-Type','application/octet-stream')
        self.send_header('Accept-Ranges','bytes')
        self.end_headers()
        self.wfile.write(memoryview(data)[a:b+1])
        if audit:audit.write(f'{time.time():.3f},{self.path},{a},{b-a+1}\n')
audit=(base/'Spatial/requests.csv').open('a',buffering=1) if '--log' in sys.argv else None
with ThreadingHTTPServer(('127.0.0.1',port),Handler) as server:
    print(f'Haus spatial streaming ready on 127.0.0.1:{port}',flush=True)
    server.serve_forever()
