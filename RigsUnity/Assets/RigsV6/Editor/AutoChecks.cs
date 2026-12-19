using System.IO;
using UnityEditor;
using UnityEngine;
namespace RigsV6.Editor
{
    public static partial class Checks
    {
        // Simulated headset load with noise, then a rendered glide of the splat count.
        public static void AutoChecks(){
            foreach(var table in new[]{AutoQuality.Movie,AutoQuality.Tree})
                for(int i=1;i<table.Length;i++)Require(table[i].scale>=table[i-1].scale&&table[i].splats>=table[i-1].splats,"Quality order");
            foreach(bool timing in new[]{true,false}){
                var random=new System.Random(4);
                foreach(float load in new[]{.5f,.8f,1f,1.15f,1.5f}){
                    var auto=new AutoQuality(AutoQuality.Movie,4);
                    double t=0;int changes=0,late=0,windows=0;
                    while(t<150){
                        float now=t<90?load:load*1.35f; // the viewer steps closer
                        float ms=Load(auto,now)*(1+.04f*(float)(random.NextDouble()*2-1));
                        float fps=Mathf.Min(72,1000f/Mathf.Max(ms+.4f,1));
                        t+=36/fps;
                        for(int k=0;k<36;k++)auto.Glide();
                        bool changed=auto.Decide(t,fps,timing?ms:0,72);
                        // Without GPU timing the climb in resolution takes about a minute.
                        if(t>(timing?30:60)&&t<90){windows++;if(changed)changes++;}
                        if(t>30&&!(t>90&&t<96)&&fps<70&&auto.Level>0)late++;
                    }
                    Debug.Log($"Auto load={load} timing={timing} level={auto.Level} splats={(int)auto.Splats} changes={changes}/{windows} late={late}");
                    Require(changes<=6,"Quality oscillates");
                    Require(late<=(timing?3:12),"Quality misses frames");
                }
            }
            // A scan on a headset without GPU timing gains splats but keeps its resolution. With timing it goes on.
            var blind=new AutoQuality(AutoQuality.Headset,2){BlindScale=.52f};
            for(int i=0;i<400;i++)blind.Decide(i*.5,72,0,72);
            Require(blind.Current.scale==.52f&&blind.Current.splats==87500,"Blind scale "+blind.Current.scale+" "+blind.Current.splats);
            for(int i=400;i<440;i++)blind.Decide(i*.5,72,5,72);
            Require(blind.Current.scale==.7f,"Timed scale");
            string file=Arg("-mint","../outputs/MMA/mma-full.rigs"),folder=Arg("-mintOut","../outputs/MMA/Auto");
            Directory.CreateDirectory(folder);
            using var stream=new RigsStream("",Application.temporaryCachePath,false,0,file,movie:AutoQuality.MaxSplats);
            var timer=System.Diagnostics.Stopwatch.StartNew();
            while(!stream.ready){Require(stream.failure==null&&timer.ElapsedMilliseconds<60000,"Movie open");System.Threading.Thread.Sleep(1);}
            using var gpu=new RigsGpu(stream.clip,AssetDatabase.LoadAssetAtPath<ComputeShader>(Root+"Select.compute"),
                AssetDatabase.LoadAssetAtPath<Shader>(Root+"Splat.shader"),50000);
            gpu.Compact();
            while(!stream.Show(400)){Require(stream.failure==null&&timer.ElapsedMilliseconds<60000,"Movie frame");stream.Upload(gpu);System.Threading.Thread.Sleep(1);}
            const int w=750,h=824;
            var rt=new RenderTexture(w,h,24,RenderTextureFormat.ARGB32);rt.Create();
            var tex=new Texture2D(w,h,TextureFormat.RGB24,false);
            var model=RigsGpu.Model(stream.clip,Matrix4x4.TRS(Vector3.forward*1.32f,PerchViewer.SubjectRotation(true,0),Vector3.one*PerchViewer.SubjectScale(true,false)));
            var view=new RigsGpu.View(model,Matrix4x4.Scale(new Vector3(1,1,-1)),GL.GetGPUProjectionMatrix(Matrix4x4.Perspective(74,(float)w/h,.01f,100),true),w,h);
            var args=new uint[9];
            Color32[] Frame(int n){
                stream.clip.animated.Visible=n;
                Submit(gpu,new RigsGpu.Request{left=view,right=view,width=w,height=h,limit=50000,frame=400},rt);
                gpu.args.GetData(args);Require(args[1]==n,"Visible count "+args[1]+" "+n);
                var old=RenderTexture.active;RenderTexture.active=rt;tex.ReadPixels(new Rect(0,0,w,h),0,0);tex.Apply();RenderTexture.active=old;
                return tex.GetPixels32();
            }
            (float mean,int big) Difference(Color32[] a,Color32[] b){
                long sum=0;int big=0,lit=0;
                for(int i=0;i<a.Length;i++){
                    if(a[i].r+a[i].g+a[i].b+b[i].r+b[i].g+b[i].b>24)lit++;
                    int d=Mathf.Abs(((77*a[i].r+150*a[i].g+29*a[i].b)>>8)-((77*b[i].r+150*b[i].g+29*b[i].b)>>8));
                    sum+=d;if(d>20)big++;
                }
                Require(lit>1000,"Blank movie");
                return ((float)sum/lit,big);
            }
            var glide=new AutoQuality(new[]{new AutoQuality.Step(.52f,62500),new AutoQuality.Step(.7f,AutoQuality.MaxSplats)},0);
            var first=Frame(62500);var last=first;float worst=0;int peak=0;
            for(int i=0;i<3;i++)glide.Decide(i,72,5,72);
            Require(glide.Level==1,"Upgrade");
            int steps=0;
            while((int)glide.Splats<AutoQuality.MaxSplats){
                glide.Glide();var next=Frame((int)glide.Splats);var d=Difference(last,next);
                worst=Mathf.Max(worst,d.mean);peak=Mathf.Max(peak,d.big);last=next;steps++;Require(steps<400,"Glide end");
            }
            var jump=Difference(first,last);
            Debug.Log($"Auto glide frames={steps} worst mean={worst:F3} pixels={peak}; direct jump mean={jump.mean:F3} pixels={jump.big}");
            File.WriteAllBytes(Path.Combine(folder,"auto-120k.png"),tex.EncodeToPNG());
            Require(worst<jump.mean*.2f,"Glide is not gradual");
            rt.Release();Object.DestroyImmediate(rt);Object.DestroyImmediate(tex);
            Debug.Log("RIGS auto checks complete");
        }
        static float Load(AutoQuality a,float k)=>k*(4.2f*a.Current.scale*a.Current.scale/.27f+5.6f*a.Splats/62500f);
    }
}
