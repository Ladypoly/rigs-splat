using System;
using System.Collections.Generic;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Text;
namespace RigsV6.Convert
{
    // Random access to the splats of a Gaussian PLY or SPLAT file. The file is mapped, never loaded whole.
    // A row holds xyz, quaternion wxyz, three log scales, linear opacity, three DC colors, then harmonics by channel.
    public sealed unsafe class SplatSource : IDisposable
    {
        public const int Fixed=14;
        public readonly int Count,Rest;
        public readonly long Bytes;
        readonly MemoryMappedFile file;
        readonly MemoryMappedViewAccessor view;
        readonly byte* data;
        readonly int stride;
        readonly bool splat,linear;
        struct Field { public int at;public char type; }
        readonly Field[] fields;

        // Null means the installed format reader has to turn the file into a plain PLY first.
        public static SplatSource Open(string path){
            string ext=Path.GetExtension(path).ToLowerInvariant();
            if(ext==".splat"){
                long size=new FileInfo(path).Length;
                if(size==0||size%32!=0)throw new InvalidDataException("A SPLAT file must hold whole 32-byte records.");
                return new SplatSource(path,0,Records(size/32),32,0,null,false,true);
            }
            return ext==".ply"?OpenPly(path):null;
        }
        static int Records(long n){
            if(n>100000000)throw new InvalidDataException("More than 100 million splats is not supported.");
            return (int)n;
        }
        static int Size(string type){
            switch(type){
                case "char":case "uchar":case "int8":case "uint8":return 1;
                case "short":case "ushort":case "int16":case "uint16":return 2;
                case "int":case "uint":case "float":case "int32":case "uint32":case "float32":return 4;
                case "double":case "float64":return 8;
                default:return 0;
            }
        }
        static SplatSource OpenPly(string path){
            var names=new Dictionary<string,Field>();
            long offset=0,skip=0,count=0;int stride=0,width=0;long rows=0;
            string element=null;bool packed=false,binary=false,ended=false,lists=false;
            using(var f=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read)){
                var line=new StringBuilder();
                void Close(){if(element!=null&&element!="vertex"&&count==0)skip+=rows*width;}
                for(int n=0;n<1024&&!ended;n++){
                    line.Clear();
                    for(int c;(c=f.ReadByte())!='\n';){
                        if(c<0||line.Length>4096)throw new InvalidDataException("This is not a valid PLY file.");
                        line.Append((char)c);
                    }
                    var w=line.ToString().Trim().Split((char[])null,StringSplitOptions.RemoveEmptyEntries);
                    if(n==0&&(w.Length!=1||w[0]!="ply"))throw new InvalidDataException("This is not a valid PLY file.");
                    if(w.Length==0)continue;
                    if(w[0]=="format")binary=w.Length>1&&w[1]=="binary_little_endian";
                    else if(w[0]=="element"&&w.Length==3){
                        Close();element=w[1];rows=long.Parse(w[2]);width=0;
                        if(element=="vertex")count=rows;
                    }
                    else if(w[0]=="property"&&w.Length>=3){
                        int size=Size(w[1]);
                        // Lists after the splats do not matter. Lists before them have no fixed size.
                        if(size==0){if(element=="vertex"||count==0)lists=true;continue;}
                        if(element=="vertex"){
                            string t=w[1];
                            char kind=t=="float"||t=="float32"?'f':t=="double"||t=="float64"?'d':'x';
                            names[w[2]]=new Field{at=stride,type=kind};stride+=size;
                            packed|=w[2]=="packed_position";
                        }
                        width+=size;
                    }
                    else if(w[0]=="end_header")ended=true;
                }
                offset=f.Position;
            }
            if(!ended||count<=0)throw new InvalidDataException("This PLY has no splats.");
            if(packed||!binary||lists)return null;
            int rest=0;while(names.ContainsKey("f_rest_"+rest))rest++;
            var need=new List<string>{"x","y","z","rot_0","rot_1","rot_2","rot_3","scale_0","scale_1","scale_2"};
            bool lin=names.ContainsKey("opacity_linear");
            need.Add(lin?"opacity_linear":"opacity");
            need.AddRange(new[]{"f_dc_0","f_dc_1","f_dc_2"});
            foreach(var k in need)if(!names.ContainsKey(k))
                throw new InvalidDataException("This PLY is a mesh or point cloud, not a Gaussian splat. Missing: "+k);
            if(rest!=0&&rest!=9&&rest!=24&&rest!=45&&rest!=72)throw new InvalidDataException("Unexpected number of harmonics: "+rest);
            for(int i=0;i<rest;i++)need.Add("f_rest_"+i);
            var list=need.ConvertAll(k=>names[k]).ToArray();
            if(Array.Exists(list,x=>x.type=='x'))return null;
            if(new FileInfo(path).Length<offset+skip+count*stride)throw new InvalidDataException("The PLY is cut short.");
            return new SplatSource(path,offset+skip,Records(count),stride,rest,list,lin,false);
        }
        SplatSource(string path,long offset,int count,int size,int rest,Field[] list,bool lin,bool compact){
            Count=count;stride=size;Rest=rest;fields=list;linear=lin;splat=compact;
            Bytes=new FileInfo(path).Length;
            file=MemoryMappedFile.CreateFromFile(new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read),null,0,MemoryMappedFileAccess.Read,HandleInheritability.None,false);
            view=file.CreateViewAccessor(0,0,MemoryMappedFileAccess.Read);
            byte* p=null;view.SafeMemoryMappedViewHandle.AcquirePointer(ref p);
            data=p+view.PointerOffset+offset;
        }
        static float Get(byte* row,Field f)=>f.type=='f'?*(float*)(row+f.at):(float)*(double*)(row+f.at);
        static bool Finite(float x)=>!float.IsNaN(x)&&!float.IsInfinity(x);

        // Writes 14+rest values. Returns false for a splat that cannot be drawn.
        public bool Read(int index,float* o,int rest){
            byte* row=data+(long)index*stride;
            if(splat){
                var f=(float*)row;byte* b=row+24;
                for(int k=0;k<3;k++){o[k]=f[k];o[7+k]=(float)Math.Log(Math.Max(f[3+k],1e-12f));o[11+k]=(b[k]/255f-.5f)/.28209479177387814f;}
                for(int k=0;k<4;k++)o[3+k]=(b[4+k]-128)/128f;
                o[10]=b[3]/255f;
            }else{
                for(int k=0;k<Fixed;k++)o[k]=Get(row,fields[k]);
                if(!linear){if(float.IsNaN(o[10]))return false;o[10]=1/(1+(float)Math.Exp(-Math.Max(-80f,Math.Min(80f,o[10]))));}
                // Flat splats may store a zero size, which is minus infinity as a logarithm.
                for(int k=7;k<10;k++)if(float.IsNegativeInfinity(o[k]))o[k]=-20;
            }
            float norm=0;
            for(int k=0;k<Fixed;k++)if(!Finite(o[k]))return false;
            for(int k=3;k<7;k++)norm+=o[k]*o[k];
            norm=(float)Math.Sqrt(norm);
            if(!(norm>1e-10f)||!Finite(norm))return false;
            for(int k=3;k<7;k++)o[k]/=norm;
            for(int k=7;k<10;k++){if(o[k]>40)return false;if(o[k]<-60)o[k]=-60;}
            o[10]=Math.Max(0,Math.Min(1,o[10]));
            int from=Rest/3,to=rest/3;
            for(int c=0;c<3;c++)for(int k=0;k<to;k++){
                float v=k<from?Get(row,fields[Fixed+c*from+k]):0;
                if(!Finite(v))return false;
                o[Fixed+c*to+k]=v;
            }
            return true;
        }
        public void Dispose(){
            view.SafeMemoryMappedViewHandle.ReleasePointer();view.Dispose();file.Dispose();
        }
    }
}
