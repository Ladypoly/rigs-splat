using System;
using System.IO;
using System.IO.Compression;
using System.Text;
using UnityEngine;

namespace RigsV6
{
    // Decoder for the six-key RGS6 surface profile. No GPU or scene API on this thread.
    internal sealed class RigsClip
    {
        [Serializable] public sealed class Tree
        {
            public int source, cluster, page;
            public bool mobile;
            public float minDensity;
        }
        // One triangle mesh for physics, in the space of the splats, with outward faces counter-clockwise.
        // Vertices are three ushort steps from "low", triangles are ushort indices, both little endian in base64.
        [Serializable] public sealed class Collision
        {
            public float[] low,step;
            public string vertices,triangles;
        }
        // Harmonics that the splats of a "zlib-quant-2" archive share. RigsQuant describes the layout.
        [Serializable] public sealed class Palette
        {
            public int count;
            public float[] low,step;
            public string data;
        }
        [Serializable] public sealed class Header
        {
            public string profile,codec,space;
            public int[] counts;
            public int rest,sourceCount,cells,levels,fitted;
            public float[] boxes;
            public int count, vertices, frames, span;
            public float radius, fps, divisionScale;
            public float[] center, low, step, axes;
            public int[] tiers, sizes, layers, keyframes, atlas;
            public Tree hierarchy;
            public Collision collider;
            public Palette palette;
            [NonSerialized] internal uint[] shared;
            [NonSerialized] internal int entries;
        }
        public Header info;
        public bool dense;
        internal Pages pages;
        public uint[] records, clusters;
        public byte[] atlas;
        public uint[][] poses;
        public Vector4[][] bounds;
        internal SpatialCache spatial;
        internal int frameOffset;
        internal SplatLevels levels;
        internal RigsAnimatedClip animated;
        internal Vector3[] solidVertices;
        internal int[] solidTriangles;
        public bool Movie=>info.profile=="frame-gs-1"||animated!=null;
        public bool IsStatic=>Movie||info.profile=="static-gs-1"||spatial!=null;
        public int Groups => (info.count+63) / 64;
        public Vector3 Center => new Vector3(info.center[0],info.center[1],info.center[2]);

        static void Check(bool ok)
        {
            if (!ok) throw new InvalidDataException("Invalid or unsupported RGS6 surface data");
        }

        static uint Checksum(byte[] src,int length)
        {
            uint crc=0xffffffff;
            for(int i=12;i<12+length;i++){
                crc^=src[i];
                for(int bit=0;bit<8;bit++)crc=(crc>>1)^((crc&1)!=0?0xedb88320u:0);
            }
            return ~crc;
        }

        static int U16(byte[] a,int i)=>a[i]|(a[i+1]<<8);
        static int Signed(int n)=>(n>>1)^-(n&1);
        static int Layer(int id)
        {
            int g=id>>3,k=(id+g*5+(g>>3))&7;
            return k==0?0:k==4?1:(k&1)==1?3:2;
        }

        public static RigsClip Decode(byte[] file,bool dense)=>Open(file,null,dense);
        // movieBudget keeps that many splats from each segment of a curve-coded movie.
        internal static RigsClip Open(byte[] local,RangeSource source,bool dense,int movieBudget=int.MaxValue,bool fullCache=true)
        {
            var file=local??source.Read(0,12);
            Check(file.Length>=12 && BitConverter.ToUInt32(file,0)==0x36534752);
            int header=BitConverter.ToInt32(file,4);
            Check(header>0 && header<=8388608);
            if(local==null){
                Array.Resize(ref file,12+header);
                Buffer.BlockCopy(source.Read(12,header),0,file,12,header);
            }
            Check(12+header<=file.Length && Checksum(file,header)==BitConverter.ToUInt32(file,8));
            var h=JsonUtility.FromJson<Header>(Encoding.UTF8.GetString(file,12,header));
            int length=local?.Length??source.Length;
            if(h.profile is "anim-1" or "mint-gs-1"){
                Check(source!=null && h.codec=="curves-26w" && h.count>0 && h.count<=400000 && h.span>0 && h.span<=255 &&
                    h.frames>0 && h.frames<=100000 && h.radius==1 && h.fps>0 && h.fps<=120 &&
                    h.axes?.Length==9 && Array.TrueForAll(h.axes,float.IsFinite) && h.sizes?.Length>1 && h.counts?.Length==h.sizes.Length && h.layers?.Length==h.sizes.Length &&
                    h.center?.Length==3 && Array.TrueForAll(h.center,float.IsFinite));
                h.vertices=1;h.atlas=new[]{1,1,1};
                var clip2=new RigsClip{info=h,atlas=new byte[3],records=new uint[1],
                    animated=new RigsAnimatedClip(h,12+header,source.Size,movieBudget)};
                clip2.clusters=new uint[clip2.Groups*4];
                return clip2;
            }
            if(h.profile=="frame-gs-1"){
                Check(source!=null && h.codec=="xyz16-r16-rgba8" && h.count>0 && h.count<=50000 &&
                    h.frames>0 && h.frames<=100000 && h.radius==1 && h.fps>0 && h.fps<=120 &&
                    h.center?.Length==3 && Array.TrueForAll(h.center,float.IsFinite) &&
                    12+header+12L*h.count*h.frames==length);
                h.vertices=1;h.atlas=new[]{1,1,1};
                var movie=new RigsClip{info=h,frameOffset=12+header,atlas=new byte[3],records=new uint[h.count*3]};
                movie.clusters=new uint[movie.Groups*4];
                int size=h.count*12;
                Buffer.BlockCopy(source.Read(movie.frameOffset,size),0,movie.records,0,size);
                return movie;
            }
            if(h.profile=="spatial-gs-1")return SpatialCache.Open(h,source,12+header,source?.Size??length,fullCache).ReadCollider();
            if(h.profile=="static-gs-1")return ReadStatic(h,local,source,12+header,length,dense).ReadCollider();
            Check(string.IsNullOrEmpty(h.profile)&&h.hierarchy!=null);
            var tree=h.hierarchy;
            Check(tree.mobile && tree.cluster==64 && tree.page==16 && h.count>0 && h.count<=200000 && h.count%64==0 &&
                h.vertices>0 && h.vertices<=65535 && h.frames>0 && h.frames<=256 && h.span>=2 && h.span<=32 &&
                tree.source>=h.count && tree.source<=2*h.count && h.layers.Length==4 && h.keyframes.Length==6 &&
                h.atlas[0]==30 && h.atlas[1]==96 && h.atlas[2]==192 && h.radius>0 && h.fps>0 && h.divisionScale>0);
            for(int j=0;j<4;j++)Check(h.layers[j]==h.count/(j<2?8:j==2?4:2));
            for(int j=0;j<6;j++)Check(h.keyframes[j]>=0 && h.keyframes[j]<h.frames && (j==0||h.keyframes[j]>h.keyframes[j-1]));
            for(int j=0;j<3;j++)Check(float.IsFinite(h.center[j])&&float.IsFinite(h.low[j])&&h.step[j]>0&&float.IsFinite(h.step[j]));
            int groups=h.count/64,index=6+h.frames,small=index+1+h.frames,first=small+1;
            Check(h.sizes.Length==first+(groups+15)/16);
            var starts=new int[h.sizes.Length];
            int pos=12+header;
            for(int j=0;j<starts.Length;j++){
                starts[j]=pos;
                Check(h.sizes[j]>=6 && h.sizes[j]<=length-pos && h.sizes[j]<=16777216);
                pos+=h.sizes[j];
            }
            Check(pos==length);

            var reader=new Pages(h,starts,source,local);
            var clip=reader.Initialize(dense);
            if(source!=null){clip.pages=reader;return clip;}
            reader.Pose(0);
            void Split(int l,int r){
                if(r-l<=1)return;
                int mid=(l+r)/2;
                reader.Pose(mid,l,r);Split(l,mid);Split(mid,r);
            }
            for(int t=0;t<h.frames-1;t+=h.span){
                int end=Math.Min(t+h.span,h.frames-1);reader.Pose(end);Split(t,end);
            }
            for(int t=0;t<h.frames;t++)reader.Bounds(t);
            return clip;
        }
        RigsClip ReadCollider(){
            var c=info.collider;
            if(c==null||string.IsNullOrEmpty(c.vertices))return this;
            Check(c.low?.Length==3&&c.step?.Length==3&&Array.TrueForAll(c.low,float.IsFinite)&&
                Array.TrueForAll(c.step,s=>s>0&&float.IsFinite(s*65535))&&!string.IsNullOrEmpty(c.triangles));
            byte[] v=null,t=null;
            try{v=Convert.FromBase64String(c.vertices);t=Convert.FromBase64String(c.triangles);}catch(FormatException){Check(false);}
            int n=v.Length/6;
            Check(v.Length%6==0&&n>=3&&n<=65535&&t.Length%6==0&&t.Length>=6);
            solidVertices=new Vector3[n];solidTriangles=new int[t.Length/2];
            for(int i=0;i<n;i++)for(int k=0;k<3;k++)solidVertices[i][k]=c.low[k]+c.step[k]*U16(v,6*i+2*k);
            for(int i=0;i<solidTriangles.Length;i++)Check((solidTriangles[i]=U16(t,2*i))<n);
            info.collider=null;
            return this;
        }
        static RigsClip ReadStatic(Header h,byte[] local,RangeSource source,int start,int length,bool quality){
            Check(h.counts!=null&&h.counts.Length>=1&&h.counts.Length<=2&&h.sizes!=null&&h.counts.Length==h.sizes.Length);
            Check(h.sourceCount>0&&h.counts[0]==Math.Min(200000,h.sourceCount)&&h.counts.Length==(h.sourceCount>50000?2:1));
            Check(h.frames==1&&h.fps==1&&h.space=="PLY"&&RigsQuant.Known(h.codec)&&
                (h.rest==0||h.rest==9||h.rest==24||h.rest==45)&&h.radius>0&&float.IsFinite(h.radius));
            Check(h.center!=null&&h.center.Length==3&&Array.TrueForAll(h.center,float.IsFinite));
            RigsQuant.Prepare(h);
            int tier=quality?0:h.counts.Length-1,total=start;
            for(int j=0;j<h.sizes.Length;j++){
                Check((j==0||h.counts[j]==50000)&&h.sizes[j]>=6&&h.sizes[j]<=26000000&&h.sizes[j]<=length-total);
                total+=h.sizes[j];
            }
            Check(total==length);
            int n=h.count=h.counts[tier],groups=(n+63)/64,stride=36+4*((h.rest+1)/2);
            int size=h.sizes[tier],offset=start+(tier==0?0:h.sizes[0]);
            var data=local??source.Read(offset,size);
            if(local==null)offset=0;
            var raw=Inflate(data,offset,size,groups*32+(RigsQuant.Compact(h.codec)?RigsQuant.Length(h,n):n*stride));
            return UnpackStatic(h,quality,groups,n,stride,raw);
        }
        internal static byte[] Inflate(byte[] data,int offset,int size,int length){
            Check(data[offset]==0x78);
            var raw=new byte[length];
            using(var src=new MemoryStream(data,offset+2,size-6,false))
            using(var zip=new DeflateStream(src,CompressionMode.Decompress)){
                for(int at=0;at<raw.Length;){
                    int k=zip.Read(raw,at,raw.Length-at);Check(k>0);at+=k;
                }
                Check(zip.ReadByte()==-1);
            }
            uint a=1,b=0;
            foreach(byte v in raw){a=(a+v)%65521;b=(b+a)%65521;}
            int tail=offset+size-4;
            Check(data[tail]*256+data[tail+1]==b&&data[tail+2]*256+data[tail+3]==a);
            return raw;
        }
        static RigsClip UnpackStatic(Header h,bool quality,int groups,int n,int stride,byte[] raw){
            var bounds=new Vector4[groups*2];
            for(int i=0;i<groups*2;i++)for(int k=0;k<3;k++){
                float value=BitConverter.ToSingle(raw,16*i+k*4);
                Check(float.IsFinite(value)&&((i&1)==0||value>=bounds[i-1][k]));
                bounds[i][k]=value;
            }
            var records=new uint[n*(stride/4)];
            if(RigsQuant.Compact(h.codec))RigsQuant.Unpack(raw,groups*32,n,h.rest,records,h.shared,h.entries);
            else for(int j=0,at=groups*32;j<stride;j++)for(int i=0;i<n;i++)
                records[i*(stride/4)+(j>>2)]|=(uint)raw[at++]<<((j&3)*8);
            SplatLevels levels=null;
            if(RigsScene.Shared){
                levels=SplatLevels.Build(records,n,h.rest,bounds);
                Array.Resize(ref records,records.Length+levels.rows.Length);
                levels.rows.CopyTo(records,records.Length-levels.rows.Length);levels.rows=null;
            }
            h.vertices=1;h.atlas=new[]{1,1,1};
            return new RigsClip{info=h,levels=levels,dense=quality,records=records,clusters=new uint[4*groups],atlas=new byte[3],bounds=new[]{bounds}};
        }
        internal sealed class Pages
        {
            readonly Header h;
            readonly int[] starts;
            readonly int groups,index,first,small;
            readonly RangeSource source;
            readonly byte[] local;
            internal byte[] parent;
            RigsClip clip;
            internal Pages(Header info,int[] offsets,RangeSource network,byte[] bytes){
                h=info;starts=offsets;source=network;local=bytes;
                groups=h.count/64;index=h.frames+6;small=index+h.frames+1;first=small+1;
            }
            byte[] scratch,decoded;
            byte[] Block(int id,int count,int stride)
            {
                int length=checked(count*stride);
                bool reusable=source!=null && (stride==8||stride==14);
                if(reusable && scratch==null){scratch=new byte[Math.Max(h.vertices*8,groups*14)];decoded=new byte[scratch.Length];}
                var planes=reusable?scratch:new byte[length];
                int offset=starts[id],size=h.sizes[id];
                byte[] file=local;
                if(file==null){file=source.Read(offset,size);offset=0;}
                Check(file[offset]==0x78);
                using var src=new MemoryStream(file,offset+2,size-6,false);
                using var zip=new DeflateStream(src,CompressionMode.Decompress);
                int at=0;
                while(at<length){
                    int n=zip.Read(planes,at,length-at);
                    Check(n>0);at+=n;
                }
                Check(zip.ReadByte()==-1);
                var unpack=reusable?decoded:new byte[length];
                uint a=1,b=0;
                for(int k=0,from=0;k<stride;k++)for(int i=0;i<count;i++){
                    byte value=planes[from++];unpack[i*stride+k]=value;
                    a=(a+value)%65521;b=(b+a)%65521;
                }
                int end=offset+size;
                Check((file[end-4]*256+file[end-3])==b && (file[end-2]*256+file[end-1])==a);
                return unpack;
            }
            static void Record(Header h,uint[] records,byte[] a,int i,int dst){
                int s=i*33;
                Check(U16(a,s)<h.vertices && U16(a,s+2)<h.vertices && U16(a,s+4)<h.vertices && a[s+6]+a[s+7]<=255 &&
                    a[s+8]!=0 && a[s+9]<6 && a[s+29]!=0 && a[s+30]!=0);
                int red=a[s+11],green=a[s+12],blue=a[s+13];
                for(int k=s+11;k<s+29;k+=3){
                    if(k>s+11){a[k]+=(byte)red;a[k+1]+=(byte)green;a[k+2]+=(byte)blue;}
                    a[k]+=a[k+1];a[k+2]+=a[k+1];
                }
                Buffer.BlockCopy(a,s,records,dst*36,33);
            }

            internal RigsClip Initialize(bool dense){
                clip=new RigsClip{info=h,dense=dense,atlas=Block(0,30*96*192,3),
                    clusters=new uint[groups*4],poses=new uint[h.frames][],bounds=new Vector4[h.frames][]};
                var dir=Block(index,h.count,4);
                var map=new int[h.count];Array.Fill(map,-1);
                var c=clip.clusters;
                int leaf=h.count+h.count/4,write=leaf;
                for(int g=0;g<groups;g++){
                    c[4*g+2]=(uint)write;
                    for(int k=0;k<64;k++){
                        uint token=BitConverter.ToUInt32(dir,4*(64*g+k));
                        int id=(int)(token&0x7fffffffu);
                        Check(id<h.count && map[id]<0);
                        map[id]=g;
                        write+=1+(int)(token>>31);
                        for(int l=Layer(id);l<4;l++)c[g*4]+=1u<<(8*l);
                    }
                    c[4*g+3]=(uint)write-c[4*g+2];
                }
                Check(write==leaf+h.hierarchy.source);
                clip.records=new uint[(dense&&source==null?write:leaf)*9];
                var cursor=new int[groups];
                int mobile=h.count;
                for(int g=0;g<groups;g++){c[4*g+1]=(uint)mobile;mobile+=(int)(c[4*g]>>8)&255;}
                Check(mobile==leaf);
                for(int l=0;l<4;l++){
                    var a=Block(l+1,h.layers[l],33);
                    int n=0;
                    for(int id=0;id<h.count;id++)if(Layer(id)==l){
                        int g=map[id];Record(h,clip.records,a,n++,64*g+cursor[g]++);
                    }
                    Check(n==h.layers[l]);
                }
                Array.Clear(cursor,0,cursor.Length);
                var fitted=Block(small,h.count/4,33);
                for(int id=0,n=0;id<h.count;id++)if(Layer(id)<2){
                    int g=map[id];Record(h,clip.records,fitted,n++,(int)c[g*4+1]+cursor[g]++);
                }
                if(dense&&source==null)for(int g=0;g<groups;g+=16){
                    int start=(int)c[4*g+2],end=g+16>=groups?write:(int)c[4*(g+16)+2];
                    var a=Block(first+g/16,end-start,33);
                    for(int k=start;k<end;k++)Record(h,clip.records,a,k-start,k);
                }
                parent=Block(5,h.vertices,2);
                return clip;
            }
            internal uint[] Detail(int page,uint[] table){
                int g=page*16,end=Math.Min(g+16,groups),count=0;
                for(int i=g;i<end;i++)count+=(int)table[4*i+3];
                var a=Block(first+page,count,33);
                var result=new uint[9*count];
                for(int i=0;i<count;i++)Record(h,result,a,i,i);
                return result;
            }
            internal void Pose(int t,int left=-1,int right=-1)
            {
                var a=Block(6+t,h.vertices,8);
                var v=new uint[2*h.vertices];
                int x=0,y=0,z=0;
                for(int j=0;j<h.vertices;j++){
                    int p=j-U16(parent,2*j),i=j*8;
                    Check(p>=0 && (j==0||p<j));
                    int px=(int)v[2*p],py=(int)v[2*p+1];
                    x=((px&65535)+Signed(U16(a,i)))&65535;
                    y=(((px>>16)&65535)+Signed(U16(a,i+2)))&65535;
                    z=((py&65535)+Signed(U16(a,i+4)))&65535;
                    v[2*j]=(uint)(x|(y<<16));
                    v[2*j+1]=(uint)(z|((Signed(a[i+6])&255)<<16)|(Signed(a[i+7])<<24));
                }
                if(left<0){clip.poses[t]=v;return;}
                var lo=clip.poses[left];var hi=clip.poses[right];
                int w=right-left;
                for(int k=0;k<v.Length;k++){
                    uint result=0;
                    for(int s=0;s<32;){
                        uint mask=((k&1)==1&&s>=16)?255u:65535u;
                        uint pred=(((lo[k]>>s)&mask)*(uint)(right-t)+((hi[k]>>s)&mask)*(uint)(t-left)+(uint)(w/2))/(uint)w;
                        result|=(((v[k]>>s)+pred)&mask)<<s;
                        s+=mask==255?8:16;
                    }
                    v[k]=result;
                }
                clip.poses[t]=v;
            }
            internal void Bounds(int t){
                var a=Block(index+1+t,groups,14);
                var b=new Vector4[groups*2];
                for(int g=0;g<groups;g++){
                    for(int k=0;k<6;k++)b[g*2+k/3][k%3]=h.center[k%3]+(U16(a,14*g+2*k)-32768)*h.radius/32767;
                    b[2*g].w=U16(a,14*g+12)/65535f;
                }
                clip.bounds[t]=b;
            }
        }
    }
}
