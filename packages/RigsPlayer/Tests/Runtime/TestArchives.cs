using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Threading.Tasks;
using UnityEngine;

namespace RigsV6.Tests
{
    // Small generated archives, one per profile. No scan data ships with the package.
    internal static class TestArchives
    {
        static byte[] spatial;
        internal static byte[] SharedSpatial=>spatial??=Spatial();

        internal static uint Crc(byte[] bytes){
            uint crc=0xffffffff;
            foreach(byte v in bytes){
                crc^=v;
                for(int bit=0;bit<8;bit++)crc=(crc>>1)^((crc&1)!=0?0xedb88320u:0);
            }
            return ~crc;
        }
        static byte[] Join(RigsClip.Header header,IEnumerable<byte[]> blocks){
            var json=Encoding.UTF8.GetBytes(JsonUtility.ToJson(header));
            var file=new MemoryStream();var w=new BinaryWriter(file);
            w.Write(0x36534752);w.Write(json.Length);w.Write(Crc(json));w.Write(json);
            foreach(var b in blocks)w.Write(b);
            return file.ToArray();
        }
        static byte[] Zlib(byte[] raw){
            var result=new MemoryStream();
            result.WriteByte(0x78);result.WriteByte(0x9c);
            using(var zip=new DeflateStream(result,System.IO.Compression.CompressionLevel.Fastest,true))zip.Write(raw,0,raw.Length);
            uint a=1,b=0;
            foreach(byte v in raw){a=(a+v)%65521;b=(b+a)%65521;}
            foreach(uint v in new[]{b>>8,b&255,a>>8,a&255})result.WriteByte((byte)v);
            return result.ToArray();
        }
        // Byte planes of fixed-size records, after optional leading bytes.
        static byte[] Planes(byte[] rows,int stride,byte[] lead=null){
            int n=rows.Length/stride,at=lead?.Length??0;
            var raw=new byte[at+rows.Length];
            if(at>0)Buffer.BlockCopy(lead,0,raw,0,at);
            for(int k=0;k<stride;k++)for(int i=0;i<n;i++)raw[at++]=rows[i*stride+k];
            return Zlib(raw);
        }
        // The same splats as a compact page. Written apart from the converters, as a second opinion on the layout.
        // With entries above zero the page is "zlib-quant-2": splat i names entry i modulo entries of Shared().
        static byte[] Compact(byte[] rows,int rest,byte[] lead=null,int entries=0){
            int stride=36+4*((rest+1)/2),n=rows.Length/stride,runs=(n+63)/64,room=lead?.Length??0,page=room+24*runs,at=page+24;
            var raw=new byte[at+n*(entries>0?22:20+rest)];
            if(room>0)Buffer.BlockCopy(lead,0,raw,0,room);
            void Put(int offset,float v)=>Buffer.BlockCopy(BitConverter.GetBytes(v),0,raw,offset,4);
            float Half(int i,int k)=>Mathf.HalfToFloat(BitConverter.ToUInt16(rows,i*stride+20+2*k));
            int Step(double v,double lo,double step,int top)=>(int)Math.Max(0,Math.Min(top,Math.Floor((v-lo)/step+.5)));
            // halves 0-2 are scales, 3 opacity, 4-6 colour, 7 unused, then the harmonics
            (float,float) Range(int first,int count,int top,int slot){
                float lo=float.MaxValue,hi=float.MinValue;
                for(int i=0;i<n;i++)for(int k=0;k<count;k++){float v=Half(i,first+k);lo=Math.Min(lo,v);hi=Math.Max(hi,v);}
                if(count==0)lo=hi=0;
                float step=(hi-lo)/top;if(!(step>0))step=1;
                Put(page+8*slot,lo);Put(page+8*slot+4,step);
                return (lo,step);
            }
            var scale=Range(0,3,1023,0);var colour=Range(4,3,255,1);var wave=Range(8,entries>0?0:rest,255,2);
            for(int i=0;i<n;i++){
                int g=i/64,o=i*stride;
                for(int d=0;d<3;d++){
                    if(i%64==0){
                        float lo=float.MaxValue,hi=float.MinValue;
                        for(int j=i;j<Math.Min(n,i+64);j++){float v=BitConverter.ToSingle(rows,j*stride+4*d);lo=Math.Min(lo,v);hi=Math.Max(hi,v);}
                        float step=(hi-lo)/16383;if(!(step>0))step=1;
                        Put(room+24*g+4*d,lo);Put(room+24*g+12+4*d,step);
                    }
                    int t=Step(BitConverter.ToSingle(rows,o+4*d),BitConverter.ToSingle(raw,room+24*g+4*d),BitConverter.ToSingle(raw,room+24*g+12+4*d),16383);
                    raw[at+2*d*n+i]=(byte)t;raw[at+(2*d+1)*n+i]=(byte)(t>>8);
                }
                var q=new double[4];int big=0;double length=0;
                for(int k=0;k<4;k++){q[k]=BitConverter.ToInt16(rows,o+12+2*k);length+=q[k]*q[k];if(Math.Abs(q[k])>Math.Abs(q[big]))big=k;}
                length=Math.Sqrt(length)*(q[big]<0?-1:1);
                uint word=(uint)big;
                for(int k=0,shift=2;k<4;k++)if(k!=big){word|=(uint)Step(q[k]/length/Math.Sqrt(2)+.5,0,1.0/1023,1023)<<shift;shift+=10;}
                for(int b=0;b<4;b++)raw[at+(6+b)*n+i]=(byte)(word>>(8*b));
                for(int k=0;k<3;k++){int t=Step(Half(i,k),scale.Item1,scale.Item2,1023);raw[at+(10+2*k)*n+i]=(byte)t;raw[at+(11+2*k)*n+i]=(byte)(t>>8);}
                raw[at+16*n+i]=(byte)Step(Half(i,3),0,1.0/255,255);
                for(int k=0;k<3;k++)raw[at+(17+k)*n+i]=(byte)Step(Half(i,4+k),colour.Item1,colour.Item2,255);
                if(entries>0){raw[at+20*n+i]=(byte)(i%entries);raw[at+21*n+i]=(byte)(i%entries>>8);}
                else for(int k=0;k<rest;k++)raw[at+(20+k)*n+i]=(byte)Step(Half(i,8+k),wave.Item1,wave.Item2,255);
            }
            return Zlib(raw);
        }
        // Harmonics repeat every Entries splats, so a palette of that many entries holds all of them.
        internal const int Entries=1000;
        static float Wave(int entry,int k)=>.6f*Mathf.Repeat((entry+1)*(k+13)*.61803399f,1)-.3f;
        static RigsClip.Palette Shared(int rest){
            var p=new RigsClip.Palette{count=Entries,low=new float[rest],step=new float[rest]};var raw=new byte[Entries*rest];
            for(int k=0;k<rest;k++){
                float lo=float.MaxValue,hi=float.MinValue;
                for(int e=0;e<Entries;e++){lo=Math.Min(lo,Wave(e,k));hi=Math.Max(hi,Wave(e,k));}
                p.low[k]=lo;p.step[k]=(hi-lo)/255;
                for(int e=0;e<Entries;e++)raw[k*Entries+e]=(byte)Math.Round((Wave(e,k)-lo)/p.step[k]);
            }
            p.data=Convert.ToBase64String(Zlib(raw));
            return p;
        }
        static byte[] Bytes(Array values,int size){var b=new byte[size];Buffer.BlockCopy(values,0,b,0,size);return b;}
        static uint Float(float v)=>(uint)BitConverter.SingleToInt32Bits(v);
        static uint Pair(float lo,float hi)=>(uint)(Mathf.FloatToHalf(lo)|Mathf.FloatToHalf(hi)<<16);

        // Round splats with one colour. "varied" gives every splat its own turn, size, opacity, colour and harmonics.
        static byte[] Scan(Vector3[] points,float size,int rest,bool varied=false){
            int words=9+(rest+1)/2;
            var rows=new uint[points.Length*words];
            float log=Mathf.Log(size);
            for(int i=0;i<points.Length;i++){
                int d=i*words;
                for(int k=0;k<3;k++)rows[d+k]=Float(points[i][k]);
                rows[d+3]=32767; // rotation w
                rows[d+5]=Pair(log,log);rows[d+6]=Pair(log,.9f);
                rows[d+7]=Pair(1,.5f);
                if(!varied)continue;
                float F(int k)=>Mathf.Repeat((i+1)*(k+1)*.61803399f,1);
                var q=new Quaternion(F(1)-.5f,F(2)-.5f,F(3)-.5f,F(4)-.5f).normalized;
                uint Short(float v)=>(ushort)(short)Mathf.RoundToInt(v*32767);
                rows[d+3]=Short(q.w)|Short(q.x)<<16;rows[d+4]=Short(q.y)|Short(q.z)<<16;
                rows[d+5]=Pair(log+F(5),log-F(6));rows[d+6]=Pair(log+2*F(7),F(8));
                rows[d+7]=Pair(2*F(9)-1,2*F(10)-1);rows[d+8]=Pair(2*F(11)-1,0);
                for(int k=0;k<rest;k++)rows[d+9+k/2]|=(uint)Mathf.FloatToHalf(Wave(i%Entries,k))<<(16*(k&1));
            }
            return Bytes(rows,rows.Length*4);
        }
        static Vector3[] Sphere(int n,float radius){
            var points=new Vector3[n];
            for(int i=0;i<n;i++){
                float z=1-2*(i+.5f)/n,r=Mathf.Sqrt(1-z*z),a=i*2.39996323f;
                points[i]=radius*new Vector3(r*Mathf.Cos(a),r*Mathf.Sin(a),z);
            }
            return points;
        }
        internal static byte[] Static(int source=120000,int rest=0,RigsClip.Collision collider=null,bool compact=false,bool varied=false,bool shared=false){
            var blocks=new List<byte[]>();var counts=new List<int>{Math.Min(200000,source)};
            if(source>50000)counts.Add(50000);
            foreach(int n in counts){
                var points=Sphere(n,2);
                var bounds=new float[(n+63)/64*8];
                for(int g=0;g<bounds.Length/8;g++){
                    var box=new UnityEngine.Bounds(points[g*64],Vector3.zero);
                    for(int i=g*64;i<Math.Min(n,g*64+64);i++)box.Encapsulate(points[i]);
                    for(int k=0;k<3;k++){bounds[g*8+k]=box.min[k]-.05f;bounds[g*8+4+k]=box.max[k]+.05f;}
                }
                var rows=Scan(points,.02f,rest,varied);var lead=Bytes(bounds,bounds.Length*4);
                blocks.Add(compact||shared?Compact(rows,rest,lead,shared?Entries:0):Planes(rows,36+4*((rest+1)/2),lead));
            }
            return Join(new RigsClip.Header{profile="static-gs-1",codec=shared?RigsQuant.Shared:compact?RigsQuant.Codec:"zlib-planes",palette=shared?Shared(rest):null,space="PLY",frames=1,fps=1,rest=rest,
                sourceCount=source,radius=2,center=new float[3],collider=collider,counts=counts.ToArray(),sizes=blocks.ConvertAll(b=>b.Length).ToArray()},blocks);
        }
        // A ground square one unit below the origin. Archives have y pointing down, and the face looks up.
        internal static RigsClip.Collision Ground(ushort last=3){
            var v=new ushort[]{0,0,0, 65535,0,0, 65535,0,65535, 0,0,65535};
            var t=new ushort[]{0,1,2, 0,2,last};
            return new RigsClip.Collision{low=new[]{-2f,1,-2},step=new[]{4f/65535,1f/65535,4f/65535},
                vertices=Convert.ToBase64String(Bytes(v,24)),triangles=Convert.ToBase64String(Bytes(t,12))};
        }
        // 4 x 4 x 8 cells with a patch of surface in each.
        internal static byte[] Spatial(bool compact=false,bool shared=false){
            const int cells=128,levels=4;
            int[] totals={50000,150000,375000,750000};
            var counts=new int[cells*levels];var boxes=new float[cells*10];
            Vector3 Corner(int i)=>new Vector3(i%4-2,i/4%4-2,i/16-4);
            for(int i=0;i<cells;i++){
                for(int l=0;l<levels;l++)counts[l*cells+i]=totals[l]*(i+1)/cells-totals[l]*i/cells;
                var lo=Corner(i);var mid=lo+Vector3.one*.5f;
                for(int k=0;k<3;k++){boxes[i*10+k]=lo[k];boxes[i*10+3+k]=lo[k]+1;boxes[i*10+6+k]=mid[k];}
                boxes[i*10+9]=.5f;
            }
            Vector3[] Patch(int id){
                int n=counts[id],side=Mathf.CeilToInt(Mathf.Sqrt(n));
                var points=new Vector3[n];var lo=Corner(id%cells);
                for(int i=0;i<n;i++)points[i]=lo+new Vector3((i%side+.5f)/side,.5f,(i/side+.5f)/side);
                return points;
            }
            var coarse=new List<Vector3>();
            for(int i=0;i<cells;i++)coarse.AddRange(Patch(i));
            var blocks=new byte[1+cells*(levels-1)][];
            Parallel.For(0,blocks.Length,j=>{
                var rows=Scan(j==0?coarse.ToArray():Patch(cells+j-1),j==0?.04f:.01f,24,compact||shared);
                blocks[j]=compact||shared?Compact(rows,24,null,shared?Entries:0):Planes(rows,84);
            });
            return Join(new RigsClip.Header{profile="spatial-gs-1",codec=shared?RigsQuant.Shared:compact?RigsQuant.Codec:"zlib-planes",palette=shared?Shared(24):null,space="PLY",frames=1,fps=1,rest=24,sourceCount=totals[3],
                cells=cells,levels=levels,tiers=new[]{0,1,2,3},radius=4,center=new float[3],counts=counts,boxes=boxes,
                sizes=Array.ConvertAll(blocks,b=>b.Length)},blocks);
        }
        // A ball that moves along x.
        internal static byte[] Frames(int count=2000,int frames=24){
            var data=new uint[3*count*frames];
            var points=Sphere(count,.4f);
            uint U(float v)=>(uint)Mathf.Clamp(Mathf.RoundToInt((v+1.5f)*21845),0,65535);
            for(int t=0,at=0;t<frames;t++)for(int i=0;i<count;i++){
                var p=points[i]+Vector3.right*(.5f*t/frames);
                data[at++]=U(p.x)|U(p.y)<<16;
                data[at++]=U(p.z)|(uint)Mathf.FloatToHalf(.01f)<<16;
                data[at++]=0xff80c0ff;
            }
            return Join(new RigsClip.Header{profile="frame-gs-1",codec="xyz16-r16-rgba8",count=count,frames=frames,fps=24,radius=1,center=new float[3]},
                new[]{Bytes(data,data.Length*4)});
        }
        // Three segments. All splats share one motion curve.
        internal static byte[] Curves(int count=30000,string profile="anim-1"){
            int[] sizes={4,4,3};
            var points=Sphere(count,.3f);
            var blocks=new List<byte[]>();
            var layers=new int[3];var counts=new int[3];
            uint[] Place(Vector3 p){
                uint U(float v)=>(uint)Mathf.RoundToInt(Mathf.Clamp01(v)*2097151);
                uint x=U(p.x),y=U(p.y),z=U(p.z);
                return new[]{x<<1|(y&1023)<<22,y>>10|z<<11};
            }
            for(int s=0;s<3;s++){
                int T=sizes[s];
                var table=new List<uint>(new uint[32]);
                uint Add(params uint[] words){uint at=(uint)table.Count;table.AddRange(words);return at;}
                var curve=new List<uint>();
                for(int t=0;t<T;t++)curve.AddRange(Place(new Vector3(.5f,.5f,.5f+.02f*(4*s+t))));
                table[0]=Add(curve.ToArray());
                table[1]=Add(new uint[2*T*5]);
                var opacity=new uint[(5*T+1)/2];
                for(int t=0;t<T;t++)opacity[5*t/2]|=(uint)Mathf.FloatToHalf(.9f)<<(16*(5*t&1));
                table[2]=Add(opacity);
                table[3]=Add(new uint[30]);
                table[4]=Add(new uint[30*T]);
                table[5]=Add(new uint[10*T]);
                table[6]=Add(Float(.01f));
                table[7]=Add(Float(.8f));
                table[8]=Add(new uint[T]);table[9]=Add(new uint[2*T]);
                table[10]=(uint)table.Count;table[11]=(uint)count;table[12]=(uint)T;
                table[13]=1;table[14]=5;table[15]=5;table[16]=1;table[17]=1;table[18]=5;table[19]=1;table[20]=1;
                table[21]=Float(-1);table[22]=Float(1);table[23]=Float(1);
                var rows=new uint[count*26];
                for(int i=0;i<count;i++){
                    int d=26*i;var p=Place((points[i]+Vector3.one)*.5f);
                    rows[d]=p[0];rows[d+1]=p[1];rows[d+2]=512u<<20|512u<<10|512u;
                    rows[d+4]=255u<<24;
                    rows[d+9]=(uint)Mathf.FloatToHalf(1)<<16;
                    rows[d+25]=Pair(1,1);
                }
                layers[s]=table.Count;counts[s]=count;
                blocks.Add(Bytes(table.ToArray(),table.Count*4));blocks.Add(Bytes(rows,rows.Length*4));
            }
            return Join(new RigsClip.Header{profile=profile,codec="curves-26w",count=count,frames=11,fps=24,span=4,radius=1,
                center=new float[3],axes=new float[]{1,0,0,0,1,0,0,0,1},sizes=sizes,counts=counts,layers=layers},blocks);
        }
        // A bending sheet with 64 groups in four detail pages.
        internal static byte[] Surface(){
            const int count=4096,groups=count/64,side=17,vertices=side*side,frames=9,span=4;
            int Layer(int id){int g=id>>3,k=(id+g*5+(g>>3))&7;return k==0?0:k==4?1:(k&1)==1?3:2;}
            byte[] Record(int i){
                var r=new byte[33];
                int cell=i%256,x=cell%16,y=cell/16,v=y*side+x;
                int[] corner=i/256%2==0?new[]{v,v+1,v+side}:new[]{v+1,v+side+1,v+side};
                for(int k=0;k<3;k++){r[2*k]=(byte)corner[k];r[2*k+1]=(byte)(corner[k]>>8);}
                r[6]=(byte)(40+20*(i/512%4));r[7]=(byte)(40+15*(i/2048%2));
                r[8]=2;r[10]=128;r[12]=200;r[29]=r[30]=128;r[32]=240;
                return r;
            }
            byte[] Records(List<int> list){
                var rows=new byte[33*list.Count];
                for(int i=0;i<list.Count;i++)Buffer.BlockCopy(Record(list[i]),0,rows,33*i,33);
                return Planes(rows,33);
            }
            var ids=new List<int>[4];for(int l=0;l<4;l++)ids[l]=new List<int>();
            var small=new List<int>();var directory=new uint[count];
            for(int i=0;i<count;i++){
                ids[Layer(i)].Add(i);
                if(Layer(i)<2)small.Add(i);
                directory[i]=(uint)i|0x80000000u; // two fine records each
            }
            var atlas=new byte[30*96*192*3];Array.Fill(atlas,(byte)200);
            var blocks=new List<byte[]>{Planes(atlas,3)};
            foreach(var l in ids)blocks.Add(Records(l));
            var parent=new byte[2*vertices];
            for(int i=1;i<vertices;i++)parent[2*i]=1;
            blocks.Add(Planes(parent,2));
            for(int t=0;t<frames;t++){
                var rows=new byte[8*vertices];
                int px=0,py=0,pz=0;
                // Frames between the keyframes have no residual, so they follow the prediction.
                if(t%span==0)for(int i=0;i<vertices;i++){
                    int x=i%side*4000,y=30000+(i%side)*t*100,z=i/side*4000; // archives are z up
                    void Put(int at,int delta){
                        int d=(short)delta,n=(d<<1)^(d>>31);
                        rows[8*i+at]=(byte)n;rows[8*i+at+1]=(byte)(n>>8);
                    }
                    Put(0,x-px);Put(2,y-py);Put(4,z-pz);px=x;py=y;pz=z;
                    rows[8*i+6]=255; // normal along -y
                }
                blocks.Add(Planes(rows,8));
            }
            blocks.Add(Planes(Bytes(directory,4*count),4));
            var box=new byte[14*groups];
            for(int g=0;g<groups;g++){
                for(int k=0;k<3;k++){box[14*g+2*k]=1;box[14*g+6+2*k]=box[14*g+7+2*k]=255;}
                box[14*g+13]=16;
            }
            for(int t=0;t<frames;t++)blocks.Add(Planes(box,14));
            blocks.Add(Records(small));
            for(int page=0;page<groups/16;page++){
                var fine=new List<int>();
                for(int i=0;i<2048;i++)fine.Add(page*1024+i/2);
                blocks.Add(Records(fine));
            }
            return Join(new RigsClip.Header{count=count,vertices=vertices,frames=frames,span=span,radius=4,fps=24,divisionScale=1,
                center=new float[3],low=new[]{-3.2f,-3f,-3.2f},step=new[]{.0001f,.0001f,.0001f},
                layers=new[]{count/8,count/8,count/4,count/2},keyframes=new[]{0,1,3,5,7,8},atlas=new[]{30,96,192},
                sizes=blocks.ConvertAll(b=>b.Length).ToArray(),
                hierarchy=new RigsClip.Tree{source=2*count,cluster=64,page=16,mobile=true}},blocks);
        }
    }
}
