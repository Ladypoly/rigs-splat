"""Refresh the bundled tools from this repository, then write the plugin file to outputs/Converter.

python packages/RigsConverter/Build~/pack.py [--node "C:/Program Files/nodejs/node.exe"]

Run it after changing convert_mint.py, refine.py or refine_any.py, or the SplatTransform version in tools/gs_import.
node.exe goes into the plugin file only, not into Git."""
import argparse,hashlib,io,json,shutil,tarfile
from pathlib import Path
plugin=Path(__file__).resolve().parents[1];repo=plugin.parents[1]
# The official Windows x64 build from nodejs.org/dist/v22.22.0/SHASUMS256.txt
NODE='bae898add4643fcf890a83ad8ae56e20dce7e781cab161a53991ceba70c99ffb'
p=argparse.ArgumentParser();p.add_argument('--node',default='C:/Program Files/nodejs/node.exe');o=p.parse_args()

scripts=plugin/'Scripts~';scripts.mkdir(exist_ok=True)
for f in (repo/'tools/convert_mint.py',repo/'tools/gs_import/refine.py',repo/'tools/gs_import/refine_any.py'):shutil.copyfile(f,scripts/f.name)

src=repo/'tools/gs_import/node_modules/@playcanvas/splat-transform';dst=plugin/'Reader~/splat-transform'
shutil.rmtree(dst,ignore_errors=True)
for f in ['bin/cli.mjs','dist/cli.mjs','dist/worker.mjs','lib/webp.mjs','lib/webp.wasm','package.json','LICENSE',*(f'dist/{x.name}' for x in (src/'dist').glob('spz-*.js'))]:
    (dst/f).parent.mkdir(parents=True,exist_ok=True);shutil.copyfile(src/f,dst/f)
# Only rendering and compression use the 130 MB WebGPU module. Reading does not.
cli=dst/'dist/cli.mjs';text=cli.read_text(encoding='utf8');line="from 'webgpu';"
assert text.count(line)==1;cli.write_text(text.replace(line,"from './no-webgpu.mjs';"),encoding='utf8',newline='\n')
(dst/'dist/no-webgpu.mjs').write_text("// Stands in for the webgpu package, which this plugin leaves out.\nexport const globals = {};\nexport const create = () => { throw new Error('WebGPU is not bundled.'); };\n",encoding='utf8',newline='\n')
shutil.copyfile(repo/'tools/gs_import/node_modules/@adobe/spz/LICENSE',dst/'LICENSE-spz')
shutil.copyfile(repo/'tools/gs_import/node_modules/playcanvas/LICENSE',dst/'LICENSE-playcanvas')

node=Path(o.node).read_bytes();assert hashlib.sha256(node).hexdigest()==NODE,'Use node.exe 22.22.0 for Windows x64 from nodejs.org'
version=json.loads((plugin/'package.json').read_text())['version']
out=repo/f'outputs/Converter/com.sidequest.creator-sdk.rigs-converter-{version}.tgz';out.parent.mkdir(parents=True,exist_ok=True)
def own(i):
    if 'Build~' in i.name or '__pycache__' in i.name or i.name.endswith('.exe'):return None
    i.uid=i.gid=0;i.uname=i.gname='';return i
with tarfile.open(out,'w:gz') as t:
    t.add(plugin,'package',filter=own)
    i=tarfile.TarInfo('package/Reader~/node.exe');i.size=len(node);i.mode=0o755;t.addfile(i,io.BytesIO(node))
print(out,round(out.stat().st_size/1e6,1),'MB')
