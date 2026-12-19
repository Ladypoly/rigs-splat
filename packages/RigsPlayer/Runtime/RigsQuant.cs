using System;
using System.IO;

namespace RigsV6
{
    // Compact pages, codec "zlib-quant-1". A page holds, before compression:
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
    // Codec "zlib-quant-2" has two planes from 20 instead: the uint16 number of the splat's entry in the palette.
    // The palette is in the header: up to 65,536 entries of rest bytes, one plane per coefficient, as a zlib
    // stream in base64, with the lowest value and the step of every coefficient.
    // Unpack turns a page into the records of the older "zlib-planes" pages, so the rest of the player
    // does not know the difference.
    internal static class RigsQuant
    {
        internal const string Codec="zlib-quant-1",Shared="zlib-quant-2";
        internal static bool Known(string codec)=>codec=="zlib-planes"||Compact(codec);
        internal static bool Compact(string codec)=>codec==Codec||codec==Shared;
        internal static int Length(RigsClip.Header h,int n)=>24*((n+63)/64)+24+n*(h.codec==Shared?22:20+h.rest);

        // Reads the palette of the header into words that Unpack copies into a record. Call once after parsing.
        internal static void Prepare(RigsClip.Header h){
            h.shared=null;h.entries=0;
            if(h.codec!=Shared)return;
            var p=h.palette;
            Check(h.rest>0&&p!=null&&p.count>=1&&p.count<=65536&&p.low?.Length==h.rest&&p.step?.Length==h.rest&&!string.IsNullOrEmpty(p.data));
            byte[] packed=null;
            try{packed=Convert.FromBase64String(p.data);}catch(FormatException){Check(false);}
            Check(packed.Length>=6);
            var raw=RigsClip.Inflate(packed,0,packed.Length,p.count*h.rest);
            int words=(h.rest+1)/2;var table=new uint[p.count*words];
            for(int d=0;d<h.rest;d++){
                float lo=p.low[d],step=p.step[d];
                Check(float.IsFinite(lo)&&float.IsFinite(step)&&step>=0);
                for(int e=0,from=d*p.count;e<p.count;e++)table[e*words+(d>>1)]|=(uint)Half(lo+raw[from+e]*step)<<(16*(d&1));
            }
            h.shared=table;h.entries=p.count;p.data=null;
        }

        static readonly short[] Turn=new short[1024];
        static readonly ushort[] Opacity=new ushort[256];
        [ThreadStatic] static ushort[] scales,colours,waves;
        static RigsQuant(){
            for(int t=0;t<1024;t++)Turn[t]=(short)Math.Round((t/1023.0-.5)*Math.Sqrt(2)*32767);
            for(int t=0;t<256;t++)Opacity[t]=Half(t/255f);
        }
        static void Check(bool ok){if(!ok)throw new InvalidDataException("Invalid RGS6 compact page");}

        // rows gets 9+(rest+1)/2 words for each of the n splats, from index 0.
        // shared holds the palette words of a "zlib-quant-2" archive, or is null.
        internal static void Unpack(byte[] raw,int at,int n,int rest,uint[] rows,uint[] shared=null,int entries=0){
            int runs=(n+63)/64,page=at+24*runs,p=page+24,stride=9+(rest+1)/2;
            scales??=new ushort[1024];colours??=new ushort[256];waves??=new ushort[256];
            void Table(ushort[] table,int slot){
                float lo=BitConverter.ToSingle(raw,page+8*slot),step=BitConverter.ToSingle(raw,page+8*slot+4);
                Check(float.IsFinite(lo)&&float.IsFinite(step)&&step>=0);
                for(int t=0;t<table.Length;t++)table[t]=Half(lo+t*step);
            }
            Table(scales,0);Table(colours,1);if(shared==null)Table(waves,2);
            Array.Clear(rows,0,n*stride);
            for(int g=0;g<runs;g++){
                int head=at+24*g,from=g*64,to=Math.Min(n,from+64);
                for(int d=0;d<3;d++){
                    float lo=BitConverter.ToSingle(raw,head+4*d),step=BitConverter.ToSingle(raw,head+12+4*d);
                    Check(float.IsFinite(lo)&&float.IsFinite(step)&&step>=0);
                    int low=p+2*d*n,high=low+n;
                    for(int i=from;i<to;i++)
                        rows[i*stride+d]=unchecked((uint)BitConverter.SingleToInt32Bits(lo+(raw[low+i]|raw[high+i]<<8)*step));
                }
            }
            int r0=p+6*n,r1=r0+n,r2=r1+n,r3=r2+n;
            Span<int> q=stackalloc int[4];
            for(int i=0,w=3;i<n;i++,w+=stride){
                uint word=(uint)(raw[r0+i]|raw[r1+i]<<8|raw[r2+i]<<16|raw[r3+i]<<24);
                int big=(int)(word&3),sum=0;
                for(int k=0,shift=2;k<4;k++){
                    if(k==big)continue;
                    q[k]=Turn[(word>>shift)&1023];sum+=q[k]*q[k];shift+=10;
                }
                q[big]=(int)Math.Sqrt(Math.Max(0,32767*32767-sum));
                rows[w]=(ushort)q[0]|(uint)(ushort)q[1]<<16;rows[w+1]=(ushort)q[2]|(uint)(ushort)q[3]<<16;
            }
            int s=p+10*n,o=p+16*n,c=p+17*n,h=p+20*n;
            for(int i=0,w=5;i<n;i++,w+=stride){
                ushort Scale(int k)=>scales[(raw[s+2*k*n+i]|raw[s+(2*k+1)*n+i]<<8)&1023];
                rows[w]=Scale(0)|(uint)Scale(1)<<16;
                rows[w+1]=Scale(2)|(uint)Opacity[raw[o+i]]<<16;
                rows[w+2]=colours[raw[c+i]]|(uint)colours[raw[c+n+i]]<<16;
                rows[w+3]=colours[raw[c+2*n+i]];
            }
            if(shared!=null){
                int words=(rest+1)/2,high=h+n;
                for(int i=0,w=9;i<n;i++,w+=stride){
                    int e=raw[h+i]|raw[high+i]<<8;Check(e<entries);
                    Array.Copy(shared,e*words,rows,w,words);
                }
            }else for(int k=0;k<rest;k++){
                int plane=h+k*n,shift=16*(k&1);
                for(int i=0,w=9+(k>>1);i<n;i++,w+=stride)rows[w]|=(uint)waves[raw[plane+i]]<<shift;
            }
        }

        // IEEE half, rounding to nearest even. Mathf.FloatToHalf is not for worker threads.
        internal static ushort Half(float value){
            uint f=unchecked((uint)BitConverter.SingleToInt32Bits(value)),sign=(f>>16)&0x8000,m=f&0x7fffff;
            int e=(int)((f>>23)&255);
            if(e==255)return (ushort)(sign|0x7c00|(m!=0?0x200u:0));
            e-=112;
            if(e>=31)return (ushort)(sign|0x7bff);
            if(e<=0){
                if(e<-10)return (ushort)sign;
                m|=0x800000;int shift=14-e;uint h=m>>shift,left=m&((1u<<shift)-1),mid=1u<<(shift-1);
                if(left>mid||(left==mid&&(h&1)!=0))h++;
                return (ushort)(sign|h);
            }
            uint r=(uint)(e<<10)|(m>>13),low=m&0x1fff;
            if(low>0x1000||(low==0x1000&&(r&1)!=0))r++;
            return (ushort)(sign|(r>=0x7c00?0x7bff:r));
        }
    }
}
