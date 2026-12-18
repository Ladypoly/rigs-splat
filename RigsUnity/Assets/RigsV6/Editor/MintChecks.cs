using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
namespace RigsV6.Editor
{
    public static partial class Checks
    {
        // Renders a movie from the cameras used for the reference comparison.
        // Arguments: -mint file -mintOut folder -mintFrame n -mintBudget n -mintAll
        static string Arg(string name,string value){
            var a=System.Environment.GetCommandLineArgs();int i=System.Array.IndexOf(a,name);
            return i>=0&&i+1<a.Length?a[i+1]:value;
        }
        public static void MintChecks(){
            string folder=Arg("-mintOut","../outputs/MMA/Compare"),file=Arg("-mint","../outputs/MMA/mma.rigs");
            int frame=int.Parse(Arg("-mintFrame","400"));
            Directory.CreateDirectory(folder);
            foreach(var part in Arg("-mintBudget","400000,62500,100000").Split(',')){
                int budget=int.Parse(part);
                MintRender(file,folder,frame,budget);
            }
            RigsClip.MovieBudget=int.MaxValue;
        }
        static void MintRender(string file,string folder,int frame,int budget){
            RigsClip.MovieBudget=budget;
            using var stream=new RigsStream("",Application.temporaryCachePath,false,0,file);
            var timer=System.Diagnostics.Stopwatch.StartNew();
            void Wait(string what){
                if(stream.failure!=null)throw stream.failure;
                Require(timer.ElapsedMilliseconds<240000,"Movie timeout "+what);
            }
            while(!stream.ready){Wait("open");System.Threading.Thread.Sleep(1);}
            Require(stream.clip.mint!=null,"Movie profile");
            using var gpu=new RigsGpu(stream.clip,AssetDatabase.LoadAssetAtPath<ComputeShader>(Root+"Select.compute"),
                AssetDatabase.LoadAssetAtPath<Shader>(Root+"Splat.shader"),50000);
            gpu.Compact();
            var m=stream.clip.info.axes;
            Vector3 Archive(Vector3 p)=>new Vector3(m[0]*p.x+m[1]*p.y+m[2]*p.z,m[3]*p.x+m[4]*p.y+m[5]*p.z,m[6]*p.x+m[7]*p.y+m[8]*p.z);
            var axes=new Vector3(m[0],m[1],m[2]);
            Require(Vector3.Dot(axes,Vector3.Cross(new Vector3(m[3],m[4],m[5]),new Vector3(m[6],m[7],m[8])))>.999f,"Movie is mirrored");
            const int size=900;
            var rt=new RenderTexture(size,size,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.Default);rt.Create();
            var up=new Vector3(.0901f,.5425f,.8352f).normalized;
            var a=new Vector3(0,up.z,-up.y).normalized;var b=Vector3.Cross(a,up);
            RigsGpu.View Eye(int j){
                float az=j*Mathf.PI/2;if(j==3)az=0;
                var target=new Vector3(-.06f,-.16f,-.17f)+(j==3?.2f*up:Vector3.zero);
                var eye=target+1.1f*(Mathf.Cos(az)*a+Mathf.Sin(az)*b)+.12f*1.1f*up;
                var f=(target-eye).normalized;var r=Vector3.Cross(f,up).normalized;var u=Vector3.Cross(r,f);
                var view=Matrix4x4.identity;Vector3 e=Archive(eye);
                void Row(int k,Vector3 v){v=Archive(v);view.SetRow(k,new Vector4(v.x,v.y,v.z,-Vector3.Dot(v,e)));}
                Row(0,r);Row(1,u);Row(2,-f);
                var projection=GL.GetGPUProjectionMatrix(Matrix4x4.Perspective(j==3?18:45,1,.01f,100),true);
                return new RigsGpu.View(Matrix4x4.identity,view,projection,size,size);
            }
            void Draw(int t,int j,string name){
                while(!stream.Show(t)){Wait("frame "+t);stream.Upload(gpu);System.Threading.Thread.Sleep(0);}
                var eye=Eye(j);
                Submit(gpu,new RigsGpu.Request{left=eye,right=eye,width=size,height=size,limit=budget,frame=t},rt);
                if(name==null)return;
                var before=RenderTexture.active;RenderTexture.active=rt;
                var tex=new Texture2D(size,size,TextureFormat.RGB24,false);tex.ReadPixels(new Rect(0,0,size,size),0,0);tex.Apply();
                File.WriteAllBytes(Path.Combine(folder,name),tex.EncodeToPNG());
                Object.DestroyImmediate(tex);RenderTexture.active=before;
            }
            for(int j=0;j<4;j++)Draw(frame,j,$"unity{budget}_{j}.png");
            uint[] args=new uint[9];gpu.args.GetData(args);
            Require(args[1]==System.Math.Min(budget,gpu.capacity)||args[1]<=gpu.capacity,"Movie draw count");
            if(System.Array.IndexOf(System.Environment.GetCommandLineArgs(),"-mintAll")>=0){
                int frames=stream.clip.info.frames;
                for(int i=0;i<=frames;i++){Draw(i%frames,0,null);stream.Upload(gpu);}
            }
            int motion=int.Parse(Arg("-mintMotion","-1"));
            if(motion>=0)for(int i=0;i<12;i++)Draw(motion+i,3,$"motion{budget}_{motion+i}.png");
            // Same placement, resolution and shared stereo draw as the headset simulator.
            var pair=new RenderTexture(750,824,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.Default){dimension=TextureDimension.Tex2DArray,volumeDepth=2};
            pair.Create();
            var model=RigsGpu.Model(stream.clip,Matrix4x4.TRS(Vector3.forward*1.32f,PerchViewer.SubjectRotation(true,0),Vector3.one*PerchViewer.SubjectScale(true,false)));
            RigsGpu.View Headset(float x)=>new RigsGpu.View(model,Matrix4x4.TRS(Vector3.right*x,Quaternion.identity,new Vector3(1,1,-1)).inverse,
                GL.GetGPUProjectionMatrix(Matrix4x4.Perspective(74,750f/824,.01f,100),true),750,824);
            Submit(gpu,new RigsGpu.Request{left=Headset(-.032f),right=Headset(.032f),width=750,height=824,limit=budget,frame=frame,instanced=true},pair);
            for(int eye=0;eye<2;eye++){
                var before=RenderTexture.active;Graphics.SetRenderTarget(pair,0,CubemapFace.Unknown,eye);
                var tex=new Texture2D(750,824,TextureFormat.RGB24,false);tex.ReadPixels(new Rect(0,0,750,824),0,0);tex.Apply();
                int lit=0;foreach(var px in tex.GetPixels32())if(px.r+px.g+px.b>24)lit++;
                File.WriteAllBytes(Path.Combine(folder,$"stereo{budget}_{eye}.png"),tex.EncodeToPNG());
                Object.DestroyImmediate(tex);RenderTexture.active=before;
                Require(lit>1000,"Blank movie eye");
            }
            pair.Release();Object.DestroyImmediate(pair);
            rt.Release();Object.DestroyImmediate(rt);
            Debug.Log($"MINT movie budget={budget} drawn={args[1]} gpu={gpu.BufferBytes} frames={stream.clip.info.frames}");
        }
    }
}
