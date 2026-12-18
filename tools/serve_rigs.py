"""Serve one immutable clip to the loopback player."""
import argparse, hashlib, re, time
from pathlib import Path
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer

class Handler(BaseHTTPRequestHandler):
    protocol_version = 'HTTP/1.1'
    def log_message(self, *args):
        pass
    def do_GET(self):
        if self.path not in ('/quest.rigs', '/scene.rigs'):
            return self.send_error(404)
        if self.headers.get('If-Match', tag) != tag:
            return self.send_error(412)
        match = re.fullmatch(r'bytes=(\d+)-(\d+)', self.headers.get('Range',''))
        if not match:
            return self.send_error(416)
        start, end = map(int, match.groups())
        if not 0 <= start <= end < len(clip):
            return self.send_error(416)
        self.send_response(206)
        self.send_header('Content-Range', f'bytes {start}-{end}/{len(clip)}')
        self.send_header('Content-Length', str(end-start+1))
        self.send_header('Content-Type', 'application/octet-stream')
        self.send_header('ETag', tag)
        self.send_header('Accept-Ranges', 'bytes')
        self.end_headers()
        self.wfile.write(memoryview(clip)[start:end+1])
        if audit:
            audit.write(f'{time.time():.3f},{self.path},{start},{end-start+1}\n')

if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    here = Path(__file__).resolve().parent
    parser.add_argument('file', nargs='?', type=Path, default=here/'Perch-v6.rigs' if (here/'Perch-v6.rigs').exists() else here.parent/'outputs/V6/Perch-v6.rigs')
    parser.add_argument('--log', type=Path)
    parser.add_argument('--port', type=int, default=8797)
    args = parser.parse_args()
    clip = args.file.read_bytes()
    tag = '"'+hashlib.sha256(clip).hexdigest()+'"'
    audit = args.log.open('a', buffering=1) if args.log else None
    with ThreadingHTTPServer(('127.0.0.1',args.port),Handler) as server:
        print(f'http://127.0.0.1:{args.port}/scene.rigs  {len(clip)} bytes',flush=True)
        server.serve_forever()
