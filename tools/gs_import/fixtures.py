"""Cross-codec oracle from a known asymmetric shape, plus negative cases."""
import numpy as np
from pathlib import Path
import tempfile,json,struct,zlib
from convert import bake,transform,check
root=Path(__file__).resolve().parents[2]
out=root/'outputs/Formats'
out.mkdir(parents=True,exist_ok=True)
def write_ply(path,rows):
    fields='x y z rot_0 rot_1 rot_2 rot_3 scale_0 scale_1 scale_2 opacity f_dc_0 f_dc_1 f_dc_2'.split()
    if rows.shape[1]>14:fields+=['f_rest_'+str(i) for i in range(rows.shape[1]-14)]
    with path.open('wb') as f:
        f.write(('ply\nformat binary_little_endian 1.0\nelement vertex '+str(len(rows))+'\n'+''.join('property float '+s+'\n' for s in fields)+'end_header\n').encode())
        f.write(rows.astype('<f4').tobytes())

def scene():
    a,b=np.meshgrid(np.linspace(0,2*np.pi,160,endpoint=False),np.linspace(0,2*np.pi,32,endpoint=False))
    a=a.ravel();b=b.ravel()
    xyz=np.column_stack(((1+.25*np.cos(b))*np.cos(a),(.7+.24*np.cos(b))*np.sin(a),.24*np.sin(b)+.35*np.cos(a*3)))
    q=np.column_stack((np.cos(a*.5),0*a,0*a,np.sin(a*.5)))
    scales=np.tile([.021,.031,.013],(len(a),1))
    opacity=(.62+.2*np.sin(2*a))[:,None]
    rgb=np.column_stack((.57+.32*np.cos(a),.54+.34*np.sin(a),.42+.3*np.sin(b)))
    return np.column_stack((xyz,q,np.log(scales),np.log(opacity/(1-opacity)),(rgb-.5)/.2820947918))

def unpack(path):
    raw=path.read_bytes()
    sig,l,crc=struct.unpack_from('<4sII',raw)
    assert sig==b'RGS6' and zlib.crc32(raw[12:12+l])==crc
    meta=json.loads(raw[12:12+l]);n=meta['counts'][0]
    data=zlib.decompress(raw[12+l:])
    buf=np.frombuffer(data,dtype='u1',offset=32*((n+63)//64)).reshape(-1,n).T.copy()
    def read(offset,count,dtype):
        return buf[:,offset:offset+np.dtype(dtype).itemsize*count].copy().view(dtype).astype('f8')
    return read(0,3,'<f4'),read(12,4,'<i2')/32767,read(20,3,'<f2'),read(26,1,'<f2'),read(28,3,'<f2'),meta

def main():
    report={};rows=scene()
    with tempfile.TemporaryDirectory(dir=out) as d:
        d=Path(d);src=d/'ring.ply';write_ply(src,rows)
        packed=np.zeros((len(rows),32),dtype='u1')
        packed[:,:24]=np.column_stack((rows[:,:3],np.exp(rows[:,7:10]))).astype('<f4').view('u1')
        packed[:,24:27]=np.rint((rows[:,11:]*.2820947918+.5)*255)
        packed[:,27]=np.rint(255/(1+np.exp(-rows[:,10])))
        packed[:,28:]=np.clip(np.rint(rows[:,3:7]*128+128),0,255)
        (d/'ring.splat').write_bytes(packed.tobytes())
        for name,ext,flags in [('ref','ply',[]),('binary','splat',[]),('chunks','compressed.ply',[]),('v3','spz',['--spz-version','3']),('v4','spz',['--spz-version','4']),('web','sog',['-g','cpu'])]:
            source=d/('ring.'+ext)
            if flags or ext=='compressed.ply':transform(src,source,*flags)
            tag='ring-'+name
            dest=d/(tag+'.rigs')
            meta=bake(source,dest)
            assert meta['sourceCount']==len(rows)
            xyz,q,s,a,c,_=unpack(dest)
            if name=='ref':
                for i,p in enumerate(xyz):
                    if i==0:lookup={tuple(r[:3].astype('f4')):r for r in rows}
                    orig=lookup[tuple(p)]
                    assert abs(abs(q[i]@orig[3:7])-1)<.0001 and abs(a[i,0]-1/(1+np.exp(-orig[10])))<.0005
                    assert np.max(abs(s[i]-orig[7:10]))<.003 and np.max(abs(c[i]-orig[11:]))<.002
            report[tag]=meta
            (out/dest.name).write_bytes(dest.read_bytes())
        for degree,k in [(1,3),(2,8),(3,15)]:
            extra=np.zeros((len(rows),k*3))
            for channel in range(3):extra[:,channel*k+k-1]=.8*(-1 if channel==1 else 1)
            tag='ring-sh'+str(degree)
            src=d/(tag+'.ply')
            write_ply(src,np.column_stack((rows,extra)))
            dest=d/(tag+'.rigs')
            meta=bake(src,dest)
            assert meta['rest']==k*3 and meta['sourceCount']==len(rows)
            report[tag]=meta
            (out/dest.name).write_bytes(dest.read_bytes())
        negative=[]
        for tag in ['mesh','truncated','nan','rotation','badSplat','unknown']:
            test=d/(tag+('.splat' if tag=='badSplat' else '.abc' if tag=='unknown' else '.ply'))
            r=rows[:3].copy()
            if tag=='rotation':r[0,3:7]=0
            if tag=='nan':r[1,0]=np.nan
            write_ply(test,r)
            if tag=='mesh':test.write_bytes(b'ply\nformat ascii 1.0\nelement vertex 1\nproperty float x\nproperty float y\nproperty float z\nend_header\n0 0 0\n')
            if tag=='truncated':test.write_bytes(test.read_bytes()[:-4])
            if tag=='badSplat':test.write_bytes(bytes(31))
            try:bake(test,d/(tag+'.rigs'))
            except ValueError:negative.append(tag);continue
            raise AssertionError(tag+' should fail')
        report['rejected']=negative
        (out/'fixtures.json').write_text(json.dumps(report,indent=2))
        print('Fixtures passed',list(report),negative)
if __name__=='__main__':main()
