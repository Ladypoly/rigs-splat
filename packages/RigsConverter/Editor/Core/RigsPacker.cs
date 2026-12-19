using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
namespace RigsV6.Convert
{
    public sealed class PackResult
    {
        // palette is the number of shared harmonics entries, or 0 when every splat keeps its own.
        public string profile;public int splats,skipped,harmonics,cells,palette;public int[] levels;public long bytes;
        // Says when an optional step was left out.
        public string note="";
    }
    // Writes RGS6 static and spatial archives. Scans from 750,000 splats become spatial and keep every splat
    // in the finest level. Smaller ones get the two fixed tiers the player expects.
    public static unsafe class RigsPacker
    {
        public const int SpatialMinimum=750000;
        const int Base=50000,Second=200000;
        internal struct Point { public float x,y,z;public int id; }

        // "threads" limits how many processor threads work at once, and "low" lets other programs go first. Neither changes the result.
        // "compact" writes the smaller pages that RIGS Player 0.1.15 and later read. Without it every player reads the file.
        // "palette" stores harmonics once in a shared table, which needs RIGS Player 0.1.16 and makes scans with
        // harmonics less than half the size again. It has no effect without compact or without harmonics.
        public static PackResult Pack(SplatSource src,string dest,float scale,CancellationToken stop,Action<string,float> report,int threads=0,bool low=false,bool compact=true,bool palette=true){
            if(threads<1)threads=Math.Max(1,Environment.ProcessorCount-2);
            if(!(scale>0)||float.IsInfinity(scale))throw new ArgumentException("Scale must be above zero.");
            long size=(long)src.Count*sizeof(Point);
            var memory=Marshal.AllocHGlobal((IntPtr)size);
            string payload=dest+".pages";
            try{
                var points=(Point*)memory;
                // Harmonics of evenly spread splats, to build the palette from.
                int readRest=Math.Min(src.Rest,45),every=Math.Max(1,(src.Count+SplatPalette.Samples-1)/SplatPalette.Samples),slots=(src.Count+every-1)/every;
                bool wanted=compact&&palette&&readRest>0;
                var sample=wanted?new float[(long)slots*readRest]:null;var taken=wanted?new bool[slots]:null;
                int n=Load(src,points,scale,stop,report,threads,low,sample,taken,every);
                if(n==0)throw new InvalidDataException("No usable splats in this file.");
                bool spatial=n>=SpatialMinimum;
                // The spatial player reads second or third degree harmonics only. Lower degrees are padded with zeros.
                int rest=Math.Min(src.Rest,45);if(spatial&&rest<24)rest=24;
                var result=new PackResult{splats=n,skipped=src.Count-n,harmonics=rest,profile=spatial?"spatial-gs-1":"static-gs-1"};
                SplatPalette pal=null;
                if(compact&&palette&&rest>0){
                    // Usable samples side by side, padded where the scan has fewer harmonics than the archive.
                    int rows=0;var from=new float[(long)Math.Max(1,slots)*rest];
                    if(sample!=null)for(int i=0;i<slots;i++)if(taken[i])Array.Copy(sample,(long)i*readRest,from,(long)rows++*rest,readRest);
                    if(rows==0)rows=1;
                    report("Building palette",0);
                    // A spatial archive stores every splat and about a third more in its coarser levels.
                    pal=SplatPalette.Train(from,rows,rest,SplatPalette.EntriesFor(spatial?n:Math.Min(n,Second)),f=>report("Building palette",f),stop);
                    result.palette=pal.count;
                }
                var work=new Work{pal=pal,src=src,points=points,n=n,rest=rest,scale=scale,stop=stop,report=report,dest=dest,payload=payload,threads=threads,low=low,compact=compact};
                if(spatial)work.Spatial(result);else work.Static(result);
                result.bytes=new FileInfo(dest).Length;
                return result;
            }finally{
                Marshal.FreeHGlobal(memory);
                if(File.Exists(payload))File.Delete(payload);
            }
        }
        static int Load(SplatSource src,Point* points,float scale,CancellationToken stop,Action<string,float> report,int threads,bool low,float[] sample,bool[] taken,int every){
            const int Block=65536;int blocks=(src.Count+Block-1)/Block,done=0;
            var kept=new int[blocks];
            Run(blocks,stop,threads,low,b=>{
                float* row=stackalloc float[SplatSource.Fixed+72];
                int from=b*Block,to=Math.Min(src.Count,from+Block),at=from;
                for(int i=from;i<to;i++){
                    int rest=Math.Min(src.Rest,45);
                    if(!src.Read(i,row,rest))continue;
                    if(sample!=null&&i%every==0){
                        for(int k=0;k<rest;k++)sample[(long)(i/every)*rest+k]=row[SplatSource.Fixed+k];
                        taken[i/every]=true;
                    }
                    points[at++]=new Point{x=row[0]*scale,y=row[1]*scale,z=row[2]*scale,id=i};
                }
                kept[b]=at-from;
                report("Reading splats",Interlocked.Increment(ref done)/(float)blocks);
            });
            int n=0;
            for(int b=0;b<blocks;b++){
                int from=b*Block;
                if(n!=from)for(int i=0;i<kept[b];i++)points[n+i]=points[from+i];
                n+=kept[b];
            }
            return n;
        }
        // Pool threads are shared with Unity, so each gets its priority back.
        static void Yielding(bool low,Action body){
            var t=Thread.CurrentThread;var old=t.Priority;
            if(low)t.Priority=ThreadPriority.BelowNormal;
            try{body();}finally{if(low)t.Priority=old;}
        }
        static void Run(int count,CancellationToken stop,int threads,bool low,Action<int> body){
            try{
                Parallel.For(0,count,new ParallelOptions{CancellationToken=stop,MaxDegreeOfParallelism=threads},i=>Yielding(low,()=>body(i)));
            }catch(AggregateException e){
                // Show the cause, not the wrapper.
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(e.Flatten().InnerExceptions[0]).Throw();
            }
        }

        // ---- Median tree --------------------------------------------------------------------------------

        static float Axis(Point* p,int d)=>d==0?p->x:d==1?p->y:p->z;
        static int Widest(Point* p,int n,bool robust){
            int best=0;float span=-1;
            int step=robust?Math.Max(1,n/512):1,count=(n+step-1)/step;
            float[] v=robust?new float[count]:null;
            for(int d=0;d<3;d++){
                float s;
                if(robust){
                    for(int i=0;i<count;i++)v[i]=Axis(p+i*step,d);
                    Array.Sort(v);s=Percentile(v,96)-Percentile(v,4);
                }else{
                    float lo=float.MaxValue,hi=float.MinValue;
                    for(int i=0;i<n;i++){float a=Axis(p+i,d);if(a<lo)lo=a;if(a>hi)hi=a;}
                    s=hi-lo;
                }
                if(s>span){span=s;best=d;}
            }
            return best;
        }
        // Smallest k values first along one axis.
        static void Select(Point* p,int n,int k,int d){
            int lo=0,hi=n-1;
            while(lo<hi){
                float a=Axis(p+lo,d),b=Axis(p+(lo+hi)/2,d),c=Axis(p+hi,d);
                float pivot=Math.Max(Math.Min(a,b),Math.Min(Math.Max(a,b),c));
                int i=lo,j=hi;
                while(i<=j){
                    while(Axis(p+i,d)<pivot)i++;
                    while(Axis(p+j,d)>pivot)j--;
                    if(i<=j){var t=p[i];p[i]=p[j];p[j]=t;i++;j--;}
                }
                if(k<=j)hi=j;else if(k>=i)lo=i;else return;
            }
        }
        static void Split(Point* p,int n,int depth,CancellationToken stop,int threads,bool low){
            if(depth==0)return;
            stop.ThrowIfCancellationRequested();
            int mid=n/2;Select(p,n,mid,Widest(p,n,true));
            if(n>100000&&threads>1){
                var left=Task.Run(()=>Yielding(low,()=>Split(p,mid,depth-1,stop,threads/2,low)));
                Split(p+mid,n-mid,depth-1,stop,threads-threads/2,low);
                left.GetAwaiter().GetResult();
            }else{Split(p,mid,depth-1,stop,1,low);Split(p+mid,n-mid,depth-1,stop,1,low);}
        }
        // Neighbours in space become neighbours in the list, down to groups of eight.
        internal static void Order(Point* p,int n){
            if(n<=8)return;
            int mid=n/2;Select(p,n,mid,Widest(p,n,n>4096));
            Order(p,mid);Order(p+mid,n-mid);
        }
        static float Percentile(float[] sorted,double q){
            double at=(sorted.Length-1)*q/100;int i=(int)at;
            return i+1<sorted.Length?(float)(sorted[i]+(sorted[i+1]-(double)sorted[i])*(at-i)):sorted[i];
        }

        // ---- Encoding -----------------------------------------------------------------------------------

        // IEEE half, rounding to nearest even like NumPy.
        internal static ushort Half(float value){
            uint f=*(uint*)&value,sign=(f>>16)&0x8000;int e=(int)((f>>23)&255);uint m=f&0x7fffff;
            if(e==255)return (ushort)(sign|0x7c00|(m!=0?0x200u:0));
            e-=112;
            if(e>=31)return (ushort)(sign|0x7bff);
            if(e<=0){
                if(e<-10)return (ushort)sign;
                m|=0x800000;int s=14-e;uint half=m>>s,left=m&((1u<<s)-1),mid=1u<<(s-1);
                if(left>mid||left==mid&&(half&1)!=0)half++;
                return (ushort)(sign|half);
            }
            uint r=((uint)e<<10)|(m>>13),low=m&0x1fff;
            if(low>0x1000||low==0x1000&&(r&1)!=0)r++;
            return (ushort)(sign|(r>=0x7c00?0x7bffu:r));
        }
        static int Stride(int rest)=>36+4*((rest+1)/2);
        static void Write(float* r,int rest,byte* o){
            for(int k=0;k<3;k++)((float*)o)[k]=r[k];
            for(int k=0;k<4;k++)((short*)(o+12))[k]=(short)Math.Round((double)(r[3+k]*32767f));
            var h=(ushort*)(o+20);
            for(int k=0;k<7;k++)h[k]=Half(r[7+k]);
            h[7]=0;
            for(int k=0;k<rest;k++)h[8+k]=Half(r[14+k]);
            if((rest&1)!=0)h[8+rest]=0;
        }
        // ---- Compact pages ("zlib-quant-1") --------------------------------------------------------------
        //
        // A compact page holds, before compression:
        //   room               bytes the caller fills in (the group boxes of a static tier)
        //   24 bytes per run   for every 64 splats: lowest x y z, then the step of x y z, as float32
        //   24 bytes           lowest value and step of the log scales, the DC colours and the harmonics, as float32
        //   20 + rest planes   one byte plane per byte of a splat:
        //     0-5    position, three uint16 from 0 to 16383: value = lowest + number * step of its run
        //     6-9    rotation, one uint32: bits 0-1 name the largest of w x y z, which is left out and positive,
        //            then three 10 bit numbers for the others in order: value = (number / 1023 - 0.5) * sqrt(2)
        //     10-15  log scales, three uint16 from 0 to 1023
        //     16     opacity, 0 to 255
        //     17-19  DC colours, 0 to 255
        //     20-    harmonics, 0 to 255
        // All arithmetic is in doubles on float inputs, so every converter writes the same bytes.
        // With a palette the codec is "zlib-quant-2": two planes from 20 hold the uint16 number of the splat's entry.
        internal const string Compact="zlib-quant-1",Shared="zlib-quant-2";
        static int Pick(double x,double lo,double step,int top){double t=Math.Floor((x-lo)/step+.5);return t>=top?top:t>0?(int)t:0;}
        // "where" receives the positions as the player will read them, three per splat.
        internal static byte[] Quantise(float[] rows,int count,int rest,int width,int room=0,float[] where=null,SplatPalette pal=null){
            int runs=(count+63)/64,page=room+24*runs,at=page+24;
            var data=new byte[at+count*(pal!=null?22:20+rest)];
            void Put(int plane,int i,uint value,int bytes){for(int b=0;b<bytes;b++)data[at+(plane+b)*count+i]=(byte)(value>>(8*b));}
            void Float(int offset,float value)=>Buffer.BlockCopy(BitConverter.GetBytes(value),0,data,offset,4);
            (float lo,float step) Range(int from,int cols,int top,int slot){
                float lo=float.PositiveInfinity,hi=float.NegativeInfinity;
                for(int i=0;i<count;i++)for(int k=0;k<cols;k++){
                    float x=rows[(long)i*width+from+k];
                    if(float.IsNaN(x)||float.IsInfinity(x))continue;
                    if(x<lo)lo=x;if(x>hi)hi=x;
                }
                if(!(hi>=lo))lo=hi=0;
                float step=(float)(((double)hi-lo)/top);if(!(step>0))step=1;
                Float(page+8*slot,lo);Float(page+8*slot+4,step);
                return (lo,step);
            }
            var (sLo,sStep)=Range(7,3,1023,0);var (cLo,cStep)=Range(11,3,255,1);var (hLo,hStep)=Range(14,pal!=null?0:rest,255,2);
            for(int g=0;g<runs;g++){
                int from=g*64,to=Math.Min(count,from+64);
                for(int d=0;d<3;d++){
                    float lo=float.PositiveInfinity,hi=float.NegativeInfinity;
                    for(int i=from;i<to;i++){float x=rows[(long)i*width+d];if(x<lo)lo=x;if(x>hi)hi=x;}
                    float step=(float)(((double)hi-lo)/16383);if(!(step>0))step=1;
                    Float(room+24*g+4*d,lo);Float(room+24*g+12+4*d,step);
                    for(int i=from;i<to;i++){
                        int t=Pick(rows[(long)i*width+d],lo,step,16383);Put(2*d,i,(uint)t,2);
                        if(where!=null)where[i*3+d]=(float)(lo+(double)(float)(t*(double)step));
                    }
                }
            }
            var q=new double[4];
            for(int i=0;i<count;i++){
                long r=(long)i*width;
                for(int k=0;k<4;k++)q[k]=Math.Round((double)(rows[r+3+k]*32767f));
                int big=0;for(int k=1;k<4;k++)if(Math.Abs(q[k])>Math.Abs(q[big]))big=k;
                double length=Math.Sqrt(q[0]*q[0]+q[1]*q[1]+q[2]*q[2]+q[3]*q[3]),scale=length>0?(q[big]<0?-1:1)/length:0;
                uint word=(uint)big;int shift=2;
                for(int k=0;k<4;k++)if(k!=big){word|=(uint)Pick(q[k]*scale*0.7071067811865476+.5,0,1.0/1023,1023)<<shift;shift+=10;}
                Put(6,i,word,4);
                for(int k=0;k<3;k++)Put(10+2*k,i,(uint)Pick(rows[r+7+k],sLo,sStep,1023),2);
                Put(16,i,(uint)Pick(rows[r+10],0,1.0/255,255),1);
                for(int k=0;k<3;k++)Put(17+k,i,(uint)Pick(rows[r+11+k],cLo,cStep,255),1);
                if(pal!=null){int entry;fixed(float* p=&rows[r+14])entry=pal.Nearest(p);Put(20,i,(uint)entry,2);}
                else for(int k=0;k<rest;k++)Put(20+k,i,(uint)Pick(rows[r+14+k],hLo,hStep,255),1);
            }
            return data;
        }

        // Byte planes of all records, wrapped in a zlib stream. "lead" holds bytes to place before the planes.
        static byte[] Deflate(byte[] records,int n,int stride,byte[] lead=null){
            int head=lead?.Length??0;
            var planes=new byte[head+n*stride];
            if(head>0)Buffer.BlockCopy(lead,0,planes,0,head);
            fixed(byte* s=records,d0=planes){
                byte* d=d0+head;
                for(int k=0;k<stride;k++){byte* from=s+k;for(int i=0;i<n;i++,from+=stride)*d++=*from;}
            }
            return Zip(planes);
        }
        internal static byte[] Zip(byte[] planes){
            uint a=1,b=0;
            for(int i=0;i<planes.Length;){
                int end=Math.Min(planes.Length,i+3800);
                for(;i<end;i++){a+=planes[i];b+=a;}
                a%=65521;b%=65521;
            }
            using var ms=new MemoryStream(planes.Length/2+64);
            ms.WriteByte(0x78);ms.WriteByte(0x9c);
            using(var z=new DeflateStream(ms,CompressionLevel.Optimal,true))z.Write(planes,0,planes.Length);
            ms.WriteByte((byte)(b>>8));ms.WriteByte((byte)b);ms.WriteByte((byte)(a>>8));ms.WriteByte((byte)a);
            return ms.ToArray();
        }
        static uint Crc(byte[] data){
            uint crc=0xffffffff;
            foreach(byte v in data){crc^=v;for(int k=0;k<8;k++)crc=(crc>>1)^((crc&1)!=0?0xedb88320u:0);}
            return ~crc;
        }

        sealed class Work
        {
            internal SplatSource src;internal Point* points;internal int n,rest,threads;internal bool low;internal float scale;
            internal CancellationToken stop;internal Action<string,float> report;internal string dest,payload;internal bool compact;internal SplatPalette pal;
            string Codec=>!compact?"zlib-planes":pal!=null?Shared:Compact;
            string Entry=>pal?.Field(Zip)??"";
            float shift;
            int Width=>SplatSource.Fixed+rest;

            void Row(int at,float* o){
                if(!src.Read(points[at].id,o,rest))throw new InvalidDataException("The source changed during conversion.");
                for(int k=0;k<3;k++)o[k]*=scale;
                for(int k=7;k<10;k++)o[k]+=shift;
            }
            float[] Rows(int from,int count){
                var a=new float[(long)count*Width];
                fixed(float* p=a)for(int i=0;i<count;i++)Row(from+i,p+(long)i*Width);
                return a;
            }
            byte[] Records(float[] rows,int count){
                int s=Stride(rest);var o=new byte[count*s];
                fixed(float* p=rows)fixed(byte* q=o)for(int i=0;i<count;i++)Write(p+(long)i*Width,rest,q+i*s);
                return o;
            }
            byte[] Page(float[] rows,int count)=>compact?Zip(Quantise(rows,count,rest,Width,0,null,pal)):Deflate(Records(rows,count),count,Stride(rest));
            float[] Reduce(float[] rows,int count,int k)=>k==count?rows:SplatMerge.Reduce(rows,count,k,Width);
            (float[] center,float radius) Extent(){
                int step=Math.Max(1,n/1000000),count=(n+step-1)/step;
                var v=new float[count];var c=new float[3];
                for(int d=0;d<3;d++){
                    for(int i=0;i<count;i++)v[i]=Axis(points+(long)i*step,d);
                    Array.Sort(v);c[d]=(Percentile(v,1)+Percentile(v,99))*.5f;
                }
                for(int i=0;i<count;i++){
                    var p=points[(long)i*step];float x=p.x-c[0],y=p.y-c[1],z=p.z-c[2];
                    v[i]=(float)Math.Sqrt(x*x+y*y+z*z);
                }
                Array.Sort(v);
                return (c,Math.Max(Percentile(v,99),1e-5f));
            }
            static string Num(double v)=>Math.Round(v,6).ToString("0.######",CultureInfo.InvariantCulture);
            static string Real(float v)=>v.ToString("R",CultureInfo.InvariantCulture);
            static string List(IEnumerable<int> v)=>string.Join(",",v);
            string Start(string profile,float[] center,float radius)=>
                $"{{\"profile\":\"{profile}\",\"sourceCount\":{n},\"rest\":{rest},\"frames\":1,\"fps\":1,\"center\":[{Real(center[0])},{Real(center[1])},{Real(center[2])}],\"radius\":{Real(radius)},";
            void Save(string json,IEnumerable<byte[]> blocks,string tail){
                var meta=Encoding.ASCII.GetBytes(json);
                if(meta.Length>8388608)throw new InvalidDataException("The page directory is too large.");
                using var f=new FileStream(dest,FileMode.Create,FileAccess.Write,FileShare.None,1<<20);
                f.Write(Encoding.ASCII.GetBytes("RGS6"),0,4);
                f.Write(BitConverter.GetBytes(meta.Length),0,4);f.Write(BitConverter.GetBytes(Crc(meta)),0,4);
                f.Write(meta,0,meta.Length);
                foreach(var b in blocks)f.Write(b,0,b.Length);
                if(tail==null)return;
                using var t=new FileStream(tail,FileMode.Open,FileAccess.Read);
                var copy=new byte[1<<22];long done=0;
                for(int k;(k=t.Read(copy,0,copy.Length))>0;){
                    stop.ThrowIfCancellationRequested();f.Write(copy,0,k);
                    report("Writing file",(done+=k)/(float)t.Length);
                }
            }

            // Neighbouring runs of about 4,000 splats are reduced side by side.
            float[] Tier(float[] rows,int count,int k){
                if(k==count)return rows;
                int runs=(count+3999)/4000;var o=new float[(long)k*Width];int done=0;
                Run(runs,stop,threads,low,j=>{
                    int a=(int)((long)j*count/runs),b=(int)((j+1L)*count/runs),c=(int)((long)j*k/runs),d=(int)((j+1L)*k/runs);
                    var part=new float[(b-a)*Width];Buffer.BlockCopy(rows,a*Width*4,part,0,part.Length*4);
                    Buffer.BlockCopy(Reduce(part,b-a,d-c),0,o,c*Width*4,(d-c)*Width*4);
                    report("Reducing detail",Interlocked.Increment(ref done)/(float)runs);
                });
                return o;
            }
            internal void Static(PackResult result){
                shift=(float)Math.Log(scale);
                report("Sorting in space",0);Order(points,n);
                var (center,radius)=Extent();
                report("Packing",.2f);
                var counts=new List<int>{Math.Min(n,Second)};
                if(n>Base)counts.Add(Base);
                var tiers=new[]{Tier(Rows(0,n),n,counts[0]),null};
                if(n>Base)tiers[1]=Tier(tiers[0],counts[0],Base);
                var blocks=new byte[counts.Count][];
                Run(counts.Count,stop,threads,low,t=>{
                    int k=counts[t];var rows=tiers[t];
                    int s=Stride(rest);
                    var lead=new byte[32*((k+63)/64)];
                    // Compact pages store positions as numbers. The boxes must hold the positions the player reads back.
                    var where=compact?new float[k*3]:null;
                    var tight=compact?Quantise(rows,k,rest,Width,lead.Length,where,pal):null;
                    var rec=compact?new byte[1]:Records(rows,k);
                    fixed(byte* q=rec,l=lead)fixed(float* seen=where)for(int g=0;g<k;g+=64){
                        float* box=(float*)(l+g/64*32);
                        for(int d=0;d<3;d++){box[d]=float.MaxValue;box[4+d]=float.MinValue;}
                        for(int i=g;i<Math.Min(k,g+64);i++){
                            float* r=compact?seen+i*3:(float*)(q+i*s);int w=i*Width;
                            // Padding covers every orientation, with a margin for half precision.
                            float pad=4.02f*(float)Math.Exp(Math.Max(rows[w+7],Math.Max(rows[w+8],rows[w+9])));
                            for(int d=0;d<3;d++){box[d]=Math.Min(box[d],r[d]-pad);box[4+d]=Math.Max(box[4+d],r[d]+pad);}
                        }
                    }
                    if(compact){Buffer.BlockCopy(lead,0,tight,0,lead.Length);blocks[t]=Zip(tight);}
                    else blocks[t]=Deflate(rec,k,s,lead);
                });
                stop.ThrowIfCancellationRequested();
                Save(Start("static-gs-1",center,radius)+Entry+$"\"counts\":[{List(counts)}],\"sizes\":[{List(Array.ConvertAll(blocks,b=>b.Length))}],\"space\":\"PLY\",\"codec\":\"{Codec}\"}}",blocks,null);
                result.levels=counts.ToArray();result.levels=result.levels.Length==2?new[]{Base,counts[0]}:result.levels;
            }

            internal void Spatial(PackResult result){
                shift=(float)Math.Log(scale);
                int depth=8;while(depth<14&&n>>depth>3000)depth++;
                int cells=1<<depth;
                if(n/cells>8000)throw new InvalidDataException("This scan has too many splats for one archive.");
                report("Splitting into cells",0);
                var (center,radius)=Extent();
                Split(points,n,depth,stop,threads,low);
                var cuts=new int[cells+1];
                void Cut(int lo,int hi,int first,int count){
                    if(count==1){cuts[first]=lo;return;}
                    int mid=lo+(hi-lo)/2;Cut(lo,mid,first,count/2);Cut(mid,hi,first+count/2,count/2);
                }
                Cut(0,n,0,cells);cuts[cells]=n;
                // 50,000 and 200,000 are fixed by the player. The third level sits halfway between those and the scan.
                int middle=(int)Math.Sqrt((double)Second*n);
                var totals=new[]{Base,Second,middle,n};
                int Part(int l,int i)=>l==3?cuts[i+1]-cuts[i]:(int)((i+1L)*totals[l]/cells-(long)i*totals[l]/cells);
                var boxes=new string[cells];var coarse=new byte[cells][];
                var sizes=new int[3][];for(int l=0;l<3;l++)sizes[l]=new int[cells];
                var kept=new[]{new byte[cells][],new byte[cells][]};
                int s=Stride(rest);
                using(var f=new FileStream(payload,FileMode.Create,FileAccess.Write,FileShare.None,1<<20)){
                    int batch=Math.Max(32,Environment.ProcessorCount*4);var fine=new byte[batch][];
                    for(int first=0;first<cells;first+=batch){
                        int end=Math.Min(cells,first+batch);
                        Run(end-first,stop,threads,low,j=>{
                            int i=first+j,count=cuts[i+1]-cuts[i];
                            Order(points+cuts[i],count);
                            var rows=Rows(cuts[i],count);
                            boxes[i]=Box(rows,count);
                            // Each level is reduced from the next finer one.
                            var less=rows;int from=count;
                            for(int l=2;l>=0;l--){
                                int k=Part(l,i);less=Reduce(less,from,k);from=k;
                                if(l==0){
                                    // The base page is packed once all cells are known: as records, or as rows when compact.
                                    if(compact){coarse[i]=new byte[k*Width*4];Buffer.BlockCopy(less,0,coarse[i],0,coarse[i].Length);}
                                    else coarse[i]=Records(less,k);
                                }
                                else{kept[l-1][i]=Page(less,k);sizes[l-1][i]=kept[l-1][i].Length;}
                            }
                            fine[j]=Page(rows,count);sizes[2][i]=fine[j].Length;
                        });
                        for(int j=0;j<end-first;j++){f.Write(fine[j],0,fine[j].Length);fine[j]=null;}
                        report("Packing cells",end/(float)cells);
                    }
                }
                var all=new byte[Base*(compact?Width*4:s)];int at=0;
                foreach(var c in coarse){Buffer.BlockCopy(c,0,all,at,c.Length);at+=c.Length;}
                if(at!=all.Length)throw new InvalidDataException("Coarse level count");
                byte[] head;
                if(compact){var first=new float[Base*Width];Buffer.BlockCopy(all,0,first,0,all.Length);head=Zip(Quantise(first,Base,rest,Width,0,null,pal));}
                else head=Deflate(all,Base,s);
                var counts=new int[4*cells];
                for(int l=0;l<4;l++)for(int i=0;i<cells;i++)counts[l*cells+i]=Part(l,i);
                var json=new StringBuilder(Start("spatial-gs-1",center,radius)).Append(Entry);
                json.Append("\"sizes\":[").Append(head.Length);
                foreach(var level in sizes)json.Append(',').Append(List(level));
                json.Append("],\"counts\":[").Append(List(counts)).Append("],\"cells\":").Append(cells)
                    .Append(",\"boxes\":[").Append(string.Join(",",boxes)).Append("],\"space\":\"PLY\",\"codec\":\"").Append(Codec).Append("\"}");
                IEnumerable<byte[]> Blocks(){yield return head;foreach(var level in kept)foreach(var b in level)yield return b;}
                Save(json.ToString(),Blocks(),payload);
                result.levels=totals;result.cells=cells;
            }
            // Bounds with room for the splats at the rim, then the median position and the 10 to 90 percent span.
            string Box(float[] rows,int count){
                var v=new float[count];var lo=new double[3];var hi=new double[3];var mid=new double[3];double span=0;
                for(int d=0;d<3;d++){
                    for(int i=0;i<count;i++)v[i]=rows[i*Width+d];
                    Array.Sort(v);lo[d]=v[0];hi[d]=v[count-1];mid[d]=Percentile(v,50);
                    double w=(double)Percentile(v,90)-Percentile(v,10);span+=w*w;
                }
                span=Math.Sqrt(span);
                for(int i=0;i<count;i++)v[i]=Math.Max(rows[i*Width+7],Math.Max(rows[i*Width+8],rows[i*Width+9]));
                Array.Sort(v);double pad=Math.Min(.12*span,2.5*Math.Exp(Percentile(v,90)));
                var t=new List<string>();
                // Rounded outwards so a box never loses its rim.
                for(int d=0;d<3;d++)t.Add(Num(Math.Floor((lo[d]-pad)*1e6)/1e6));
                for(int d=0;d<3;d++)t.Add(Num(Math.Ceiling((hi[d]+pad)*1e6)/1e6));
                for(int d=0;d<3;d++)t.Add(Num(mid[d]));
                t.Add(Num(span));
                return string.Join(",",t);
            }
        }
    }
}
