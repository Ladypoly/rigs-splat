"""Serve only the viewer and the selected take, or build a self-contained offline copy."""
from http.server import BaseHTTPRequestHandler,ThreadingHTTPServer
import argparse
import base64
import json
from pathlib import Path
import re
from urllib.parse import urlsplit

WEB = Path(__file__).resolve().parents[1]/'web'


def metadata(folder):
    clip=json.loads((folder/'clip.json').read_text('utf8'))
    clip['name']=clip['name'].removesuffix('Capture') or 'Capture'
    rig=json.loads((folder/'multivideo'/'rig.json').read_text('utf8'))
    clip.update({k:rig[k] for k in ('cameras','width','height')})
    return clip


def standalone(folder,dest):
    if folder and folder.resolve()==dest.resolve():
        raise ValueError('Choose a separate HTML output')
    if folder is None or folder.suffix=='.rigs':
        js=(WEB/'rigs-bundle.js').read_text('utf8')
        data=json.dumps(base64.b64encode(folder.read_bytes()).decode() if folder else 'picker')
        page=(WEB/'index.html').read_text('utf8').replace('>null</script>','>'+data+'</script>')
        dest.write_text(page.replace('<script src="bundle.js"></script>','<script>'+js+'</script>'),encoding='utf8')
        return
    js=(WEB/'bundle.js').read_text('utf8')
    data=json.dumps(dict(clip=metadata(folder),blob=base64.b64encode((folder/'scene.4dgs').read_bytes()).decode()))
    page=(WEB/'index.html').read_text('utf8').replace('>null</script>','>'+data.replace('<',r'\u003c')+'</script>')
    page=page.replace('<script src="bundle.js"></script>','<script>'+js+'</script>')
    notices='\n'.join((WEB/f).read_text('utf8') for f in ('NOTICE-4dgs.txt','LICENSE-4dgs.txt'))
    dest.write_text(page+'\n<!-- Bundled 4dgs TypeScript decoder\n'+notices+'\n-->',encoding='utf8')


def serve(folder,port):
    native=folder.suffix=='.rigs'
    routes={'/':('text/html; charset=utf-8',WEB/'index.html'),
            '/bundle.js':('text/javascript; charset=utf-8',WEB/('rigs-bundle.js' if native else 'bundle.js'))}
    if native:
        routes['/scene.rigs']=('application/octet-stream',folder)
    else:
        routes.update({
            '/clip.json':('application/json',json.dumps(metadata(folder)).encode()),
            '/scene.4dgs':('application/octet-stream',folder/'scene.4dgs')})
    class Handler(BaseHTTPRequestHandler):
        def do_GET(self):
            path=urlsplit(self.path).path
            if path not in routes:
                return self.send_error(404)
            mime,file=routes[path]
            size=len(file) if isinstance(file,bytes) else file.stat().st_size
            start,end=0,size-1
            header=self.headers.get('Range')
            if header:
                match=re.fullmatch(r'bytes=(\d{0,18})-(\d{0,18})',header)
                if match and any(match.groups()):
                    a,b=match.groups()
                    if a:
                        start=int(a)
                        if b:
                            end=min(end,int(b))
                    else:
                        start=max(0,size-int(b))
                else:
                    start=size
                if start>end:
                    self.send_response(416)
                    self.send_header('Content-Range',f'bytes */{size}')
                    self.end_headers()
                    return
            self.send_response(206 if header else 200)
            self.send_header('Content-Type',mime)
            self.send_header('Accept-Ranges','bytes')
            self.send_header('Content-Length',str(end-start+1))
            if header:
                self.send_header('Content-Range',f'bytes {start}-{end}/{size}')
            self.end_headers()
            if self.command=='HEAD':
                return
            if isinstance(file,bytes):
                return self.wfile.write(file[start:end+1])
            with file.open('rb') as f:
                f.seek(start)
                remaining=end-start+1
                while remaining:
                    data=f.read(min(remaining,65536))
                    if not data:
                        break
                    self.wfile.write(data)
                    remaining-=len(data)
        do_HEAD=do_GET
    server=ThreadingHTTPServer(('127.0.0.1',port),Handler)
    print(f'http://127.0.0.1:{port}/',flush=True)
    server.serve_forever()


if __name__=='__main__':
    p=argparse.ArgumentParser()
    p.add_argument('folder',type=Path,nargs='?',help='4DGS folder or a single .rigs file')
    p.add_argument('--player',type=Path,help='Build a local RIGS file picker and player')
    p.add_argument('--offline',type=Path)
    p.add_argument('--port',type=int,default=8794)
    args=p.parse_args()
    if args.player:
        standalone(None,args.player)
    elif not args.folder:
        p.error('Choose a clip or use --player')
    elif args.offline:
        standalone(args.folder,args.offline)
    else:
        serve(args.folder,args.port)
