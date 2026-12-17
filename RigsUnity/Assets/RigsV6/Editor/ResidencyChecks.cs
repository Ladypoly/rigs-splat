using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
namespace RigsV6.Editor
{
    public static partial class Checks
    {
        const string BenchDir="../outputs/Residency/";
        public static void ResidencyChecks(){
            Directory.CreateDirectory(BenchDir);
            foreach(string scene in new[]{"Haus","Church"})
                foreach(string mode in new[]{"Motion","Adaptive","Fixed","Stock"})Replay(scene,mode);
        }
        public static void StockChecks(){
            foreach(string scene in new[]{"Haus","Church"})Replay(scene,"Stock");
        }
        public static void AdaptiveChecks(){
            foreach(string scene in new[]{"Haus","Church"})Replay(scene,"Adaptive");
        }
        public static void MovieChecks(){
            var shader=AssetDatabase.LoadAssetAtPath<ComputeShader>(Root+"Select.compute");
            var surface=AssetDatabase.LoadAssetAtPath<Shader>(Root+"Splat.shader");
            using var stream=new RigsStream("",BenchDir,false,0,"../outputs/MMA/mma.rigs");
            var timer=System.Diagnostics.Stopwatch.StartNew();
            while(!stream.ready&&stream.failure==null&&timer.ElapsedMilliseconds<15000)System.Threading.Thread.Sleep(1);
            if(stream.failure!=null)throw stream.failure;
            Require(stream.ready&&stream.clip.Movie&&stream.clip.info.frames==1619,"MMA header");
            using var gpu=new RigsGpu(stream.clip,shader,surface,50000);
            gpu.Compact();
            var rt=new RenderTexture(750,824,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.Default);
            rt.Create();
            var projection=GL.GetGPUProjectionMatrix(Matrix4x4.Perspective(74,750f/824,.01f,100),true);
            var view=Matrix4x4.Scale(new Vector3(1,1,-1));
            var model=RigsGpu.Model(stream.clip,Matrix4x4.TRS(Vector3.forward*1.32f,Quaternion.Euler(0,19,0),Vector3.one*.24f));
            var eye=new RigsGpu.View(model,view,projection,750,824);
            for(int i=0;i<=1619;i++){
                int t=i%1619;
                while(!stream.Show(t)){
                    if(stream.failure!=null)throw stream.failure;
                    Require(timer.ElapsedMilliseconds<120000,"MMA timeout");
                    stream.Upload(gpu);
                    if(stream.Current!=t)System.Threading.Thread.Sleep(1);
                }
                if(i%400!=0&&i!=1619)continue;
                Submit(gpu,new RigsGpu.Request{left=eye,right=eye,width=750,height=824,limit=50000,frame=t},rt);
                uint[] args=new uint[9];gpu.args.GetData(args);
                Require(args[4]==300000&&args[1]==50000,"MMA indexed args");
                Save(rt,0,"../MMA/frame"+i);
            }
            rt.Release();Object.DestroyImmediate(rt);
            Debug.Log("MMA loop complete 1619 poses");
        }
        public static void ExteriorChecks(){
            foreach(var mode in new[]{"Indexed","Near","Unscaled"})Replay("Church",mode,true);
        }
        public static void UnscaledChecks(){Replay("Church","Unscaled");}
        public static void NearChecks(){Replay("Church","Indexed");Replay("Church","Near");MovieChecks();}
        public static void IndexedChecks(){foreach(string scene in new[]{"Haus","Church"})Replay(scene,"Indexed");}
        public static void SurfaceChecks(){foreach(string scene in new[]{"Haus","Church"})Replay(scene,"Surface");}
        static void Replay(string scene,string mode,bool exterior=false){
            bool unscaled=mode=="Unscaled";
            bool church=scene=="Church",adaptive=unscaled||mode=="Adaptive"||mode=="Surface"||mode=="Indexed"||mode=="Near";
            string path=(unscaled||mode=="Surface"||mode=="Indexed"||mode=="Near")&&church?"../outputs/Surface/Church-Fine.rigs":church?BenchDir+"Church-Spatial.rigs":"../outputs/Spatial/Haus-Spatial.rigs";
            var shader=AssetDatabase.LoadAssetAtPath<ComputeShader>(Root+"Select.compute");
            var surface=AssetDatabase.LoadAssetAtPath<Shader>(Root+"Splat.shader");
            int w=mode=="Stock"?664:750,h=mode=="Stock"?730:824;
            var projection=GL.GetGPUProjectionMatrix(Matrix4x4.Perspective(90f,(float)w/h,.01f,10000),true);
            var model=Matrix4x4.Scale(new Vector3(1,-1,1));
            string name=(exterior?"Exterior":scene)+"-"+mode;
            Directory.CreateDirectory(BenchDir+name);
            using var log=new StreamWriter(BenchDir+name+"/frames.csv"){AutoFlush=true};
            using var hold=new StreamWriter(BenchDir+name+"/hold.csv");
            hold.WriteLine("frame,target,selected,missing");
            using var cams=new StreamWriter(BenchDir+name+"/poses.csv");
            log.WriteLine("frame,ms,target,selected,drawn,loads,reloads,evictions,missing,changes,blends,original,buffers,bytes,queue,offscreen,hits,entries,ready");
            foreach(bool sweep in new[]{false,true}){
                if(exterior&&sweep){
                    w=1196;
                    projection=GL.GetGPUProjectionMatrix(Matrix4x4.Perspective(PerchViewer.ChurchFov,(float)w/h,.01f,10000),true);
                }
                using var src=new RangeSource("",BenchDir,default,path);
                var clip=RigsClip.Open(null,src,true);
                var p=clip.spatial;
                if(adaptive)p.EnableResidency();
                p.Surface=unscaled||mode=="Surface"||mode=="Indexed"||mode=="Near";p.Near=unscaled||mode=="Near";p.Efficient=mode=="Indexed"||p.Near;
                using var gpu=new RigsGpu(clip,shader,surface,p.Capacity);
                gpu.Compact();gpu.SetMotion(true);gpu.Focus(true);
                var rt=new RenderTexture(w,h,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.Default){
                    dimension=sweep?TextureDimension.Tex2D:TextureDimension.Tex2DArray,volumeDepth=sweep?1:2,antiAliasing=1};
                rt.Create();
                var args=new uint[p.Efficient?9:4];var clock=new System.Diagnostics.Stopwatch();
                for(int frame=-144;frame<(sweep?(exterior?721:73):adaptive?2232:1800);frame++){
                    if(frame%12==0)clock.Restart();
                    float t=sweep?0:Mathf.Clamp(frame,0,1799)/72f;
                    MotionTrial.PathPose(t,out var pos,out var rot);
                    if(exterior)MotionTrial.ScenePose(true,t,out pos,out rot);
                    else if(church){
                        float yaw=35*Mathf.Sin(t*1.22f)+14*Mathf.Sin(t*.54f);
                        if(t>=8&&t<12)yaw+=60;
                        if(t>=16&&t<20)yaw-=90;
                        rot=Quaternion.Euler(7*Mathf.Sin(t*1.75f),120+yaw,0);
                        pos=new Vector3(3.2f*Mathf.Sin(t*.84f),.6f*Mathf.Sin(t*1.35f),3*(1-Mathf.Cos(t*.83f)));
                    }
                    if(sweep&&!exterior)rot*=Quaternion.AngleAxis((Mathf.Max(frame,0)-36)*.375f,Vector3.up);
                    RigsGpu.View Eye(float sign){
                        var pose=Matrix4x4.TRS(pos+rot*Vector3.right*(.032f*sign),rot,new Vector3(1,1,-1));
                        return new RigsGpu.View(model,pose.inverse,projection,w,h);
                    }
                    var r=new RigsGpu.Request{left=Eye(sweep?0:-1),right=Eye(sweep?0:1),instanced=!sweep,
                        limit=mode=="Fixed"?62500:50000,width=w,height=h};
                    // After the route hold the last pose, then inject one missed refresh.
                    p.ReplayTime=(frame+144+(frame>=2016?1:0))/72f;
                    while(p.DecodeNext(src)){}
                    p.Publish(gpu);p.Observe(r);
                    // Isolate only the vertex footprint correction. Map and requests stay identical.
                    if(unscaled)p.Near=false;
                    Submit(gpu,r,rt,church&&p.Efficient);
                    if(unscaled)p.Near=true;
                    Require(p.Selected<=p.Capacity&&(!adaptive||p.TierBudget<=62500),"visible cap");
                    if(frame>=1800){
                        hold.WriteLine($"{frame},{p.TierBudget},{p.Selected},{p.Missing}");
                        if(frame==2015||frame==2231)Require(p.TierBudget==62500,"stationary recovery");
                        if(frame==2017)Require(p.TierBudget==50000,"late-frame fallback");
                        continue;
                    }
                    if(frame<0||!sweep&&(frame+1)%12!=0)continue;
                    gpu.args.GetData(args);clock.Stop();
                    uint copies=sweep?1u:2u,n=args[1]/copies;
                    if(p.Efficient)Require(args[4]==n*6&&args[5]==copies,"invalid indexed arguments");
                    Require(args[0]==6&&n>0&&n<=p.Capacity&&args[1]%copies==0,"invalid stereo arguments");
                    if(sweep){
                        if(exterior){
                            if(frame==720){
                                Require(p.Missing==0,"entry pages pending");
                                Save(rt,0,$"../Overdraw/tower-{mode}");
                                Debug.Log($"Church exterior {mode} visible={n} position={pos} angles={rot.eulerAngles}");
                            }
                        }else Save(rt,0,$"../Residency/{name}/pan{frame}");
                        continue;
                    }
                    log.WriteLine(System.FormattableString.Invariant($"{frame},{clock.Elapsed.TotalMilliseconds/12:F6},{p.TierBudget},{p.Selected},{n},{p.Loads},{p.Reloads},{p.Evictions},{p.Missing},{p.Switches},{p.Blends},{p.Original},{gpu.BufferBytes},{src.Bytes},{p.QueuePeak},{p.OffscreenLoads},{p.PrefetchHits},{p.DetailEntries},{p.ReadyEntries}"));
                    if(frame==11||frame==431||frame==1007||frame==1583){
                        for(int i=0;i<2;i++)Save(rt,i,$"../Residency/{name}/view{frame}-{i}");
                        if(church&&p.Efficient){
                            var old=RenderTexture.active;
                            Graphics.SetRenderTarget(rt,0,CubemapFace.Unknown,0);
                            var tex=new Texture2D(w,h,TextureFormat.RGBA32,false,true);
                            tex.ReadPixels(new Rect(0,0,w,h),0,0);
                            tex.Apply();
                            File.WriteAllBytes(BenchDir+name+"/alpha"+frame+".png",tex.EncodeToPNG());
                            Object.DestroyImmediate(tex);
                            RenderTexture.active=old;
                        }
                        cams.Write(frame);
                        foreach(var v in new[]{pos-rot*Vector3.right*.032f,rot*Vector3.right,rot*Vector3.down,rot*Vector3.forward})
                            cams.Write(System.FormattableString.Invariant($",{v.x:R},{-v.y:R},{v.z:R}"));
                        cams.WriteLine();
                    }
                }
                rt.Release();Object.DestroyImmediate(rt);
            }
            Debug.Log("RIGS residency checks passed "+name);
        }
    }
}
