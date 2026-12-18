using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
namespace RigsV6.Editor
{
    // Several players in one scene, see docs/quest/QUEST-SCENES.md. Files are paths under outputs.
    public static partial class Checks
    {
        // RIGS_OUTPUTS names the outputs folder when the project is a copy somewhere else.
        static readonly string Outputs=Environment.GetEnvironmentVariable("RIGS_OUTPUTS")??"../outputs/",SceneOut=Outputs+"Scene/";
        sealed class SceneRig : IDisposable
        {
            public readonly List<RigsPlayer> players=new List<RigsPlayer>();
            readonly Dictionary<RigsPlayer,RangeSource> sources=new Dictionary<RigsPlayer,RangeSource>();
            readonly GameObject host=new GameObject("RIGS scene check");
            readonly Camera camera;
            public RigsScene.View view;
            public readonly RenderTexture rt;
            public readonly int width,height;
            public double planMs,cutMs;
            int tick;
            public SceneRig(int w,int h){
                camera=host.AddComponent<Camera>();width=w;height=h;RigsScene.Shared=true;
                rt=new RenderTexture(w,h,24,RenderTextureFormat.ARGB32){dimension=TextureDimension.Tex2DArray,volumeDepth=2};rt.Create();
            }
            public RigsPlayer Add(string file,Vector3 position,float scale,float yaw=0,bool dense=false){
                var p=new GameObject(file).AddComponent<RigsPlayer>();
                p.transform.SetPositionAndRotation(position,Quaternion.Euler(0,yaw,0));p.transform.localScale=Vector3.one*scale;
                var source=new RangeSource("",SceneOut,default,Outputs+file);
                var clip=RigsClip.Open(null,source,dense||file.Contains("Spatial")||file.Contains("Refit"));
                if(clip.spatial!=null)RigsPlayer.DefaultSpatial(clip.spatial);
                var gpu=new RigsGpu(clip,RigsShaders.Shared.select,RigsShaders.Shared.splat,clip.spatial?.Capacity??(clip.dense?200000:50000));
                RigsPlayer.DefaultGpu(gpu);
                p.gpu=gpu;players.Add(p);sources[p]=source;RigsPlayer.Active.Add(p);
                if(clip.animated!=null)while(!clip.animated.Show(0)){clip.animated.ReadNext(source);clip.animated.Upload();}
                return p;
            }
            public RigsGpu.Request View(RigsPlayer p,Vector3 eye,Quaternion turn,float fov){
                var model=RigsGpu.Model(p.gpu.clip,p.transform.localToWorldMatrix);
                var projection=GL.GetGPUProjectionMatrix(Matrix4x4.Perspective(fov,(float)width/height,.01f,1000),true);
                RigsGpu.View Eye(float x)=>new RigsGpu.View(model,Matrix4x4.TRS(eye+turn*Vector3.right*x,turn,new Vector3(1,1,-1)).inverse,projection,width,height);
                return new RigsGpu.Request{left=Eye(-.032f),right=Eye(.032f),limit=p.Limit,width=width,height=height,instanced=true};
            }
            // One frame, in the order of the player. "together" off draws every player on its own, as before.
            public void Draw(Vector3 eye,Quaternion turn,float fov,bool together=true,bool oldList=false){
                tick++;
                foreach(var p in players)if(p.gpu.clip.spatial!=null){
                    p.gpu.clip.spatial.ReplayTime=tick/72f;
                    while(p.gpu.clip.spatial.DecodeNext(sources[p])){}
                    p.gpu.clip.spatial.Publish(p.gpu);
                }
                using var cmd=new CommandBuffer{name="RIGS scene check"};
                var compute=CommandBufferHelpers.GetComputeCommandBuffer(cmd);var raster=CommandBufferHelpers.GetRasterCommandBuffer(cmd);
                void Start(){cmd.SetRenderTarget(rt,0,CubemapFace.Unknown,-1);cmd.ClearRenderTarget(true,true,Color.clear);cmd.EnableShaderKeyword("STEREO_INSTANCING_ON");}
                var clock=System.Diagnostics.Stopwatch.StartNew();
                if(together){
                    view=RigsScene.For(camera);view.Begin();
                    foreach(var p in players)view.Add(p,View(p,eye,turn,fov),RigsGpu.Model(p.gpu.clip,p.transform.localToWorldMatrix));
                    bool any=oldList||view.Plan();
                    planMs=clock.Elapsed.TotalMilliseconds;
                    if(any&&!oldList)view.Prepare(compute);
                    Start();if(any)view.Draw(raster,false);
                }else{
                    var list=new List<RigsGpu.Request>();
                    foreach(var p in players){
                        var r=View(p,eye,turn,fov);list.Add(r);
                        if(p.gpu.clip.spatial!=null){p.gpu.clip.spatial.Ceded=0;p.gpu.clip.spatial.Observe(r);}
                        p.gpu.Prepare(compute,r);
                    }
                    Start();
                    for(int i=0;i<players.Count;i++)players[i].gpu.Draw(raster,list[i]);
                }
                cmd.DisableShaderKeyword("STEREO_INSTANCING_ON");cmd.SetInstanceMultiplier(1);
                cutMs=clock.Elapsed.TotalMilliseconds;
                Graphics.ExecuteCommandBuffer(cmd);
            }
            public Color32[] Read(string save=null){
                var old=RenderTexture.active;Graphics.SetRenderTarget(rt,0,CubemapFace.Unknown,0);
                var tex=new Texture2D(width,height,TextureFormat.RGBA32,false);tex.ReadPixels(new Rect(0,0,width,height),0,0);tex.Apply();
                RenderTexture.active=old;
                var pixels=tex.GetPixels32();
                if(save!=null){
                    var copy=(Color32[])pixels.Clone();for(int i=0;i<copy.Length;i++)copy[i].a=255;
                    tex.SetPixels32(copy);Directory.CreateDirectory(SceneOut);File.WriteAllBytes(SceneOut+save+".png",tex.EncodeToPNG());
                }
                UnityEngine.Object.DestroyImmediate(tex);return pixels;
            }
            // The next frame takes the final shares at once.
            public void Settle(){if(view!=null)foreach(var i in view.shown)i.share=-1;}
            // Splats in the list of the scene.
            public int Drawn(){var args=new uint[5];RigsScene.Current.args.GetData(args);return (int)args[0]/6;}
            public void Dispose(){
                foreach(var p in players){RigsPlayer.Active.Remove(p);p.gpu.Dispose();sources[p].Dispose();UnityEngine.Object.DestroyImmediate(p.gameObject);}
                RigsScene.Trim();RigsScene.Shared=false;RigsScene.Budget=0;RigsScene.View.Density=.5f;
                UnityEngine.Object.DestroyImmediate(host);rt.Release();UnityEngine.Object.DestroyImmediate(rt);
            }
        }
        static double Psnr(Color32[] a,Color32[] b){
            // Only where either picture shows the object.
            double sum=0;long n=0;
            for(int i=0;i<a.Length;i++){
                if(a[i].a<8&&b[i].a<8)continue;
                int r=a[i].r-b[i].r,g=a[i].g-b[i].g,u=a[i].b-b[i].b;sum+=r*r+g*g+u*u;n+=3;
            }
            return n==0||sum==0?99:10*Math.Log10(255.0*255*n/sum);
        }
        // How many splats an object needs at a size on screen. Compares with the whole clip at the same place.
        public static void SceneDetail(){
            using var log=new StreamWriter(SceneOut+"detail.csv");log.WriteLine("file,widest,pixels,density,splats,psnr");
            foreach(string file in new[]{"Motion/scans/lioness.rigs","Formats/sh3.rigs","Formats/ring-sh3.rigs","Formats/haus.rigs"})
            foreach(float widest in new[]{1f,1.2f,1.5f}){
                SplatLevels.Widest=widest;
                using var rig=new SceneRig(750,824);
                var p=rig.Add(file,Vector3.zero,1);rig.Add("Formats/ring-ref.rigs",Vector3.back*900,1);
                RigsScene.Budget=2000000;
                foreach(float pixels in new[]{600f,300f,150f,75f,40f,20f}){
                    float distance=2*5.9f*412/pixels;
                    var eye=Quaternion.Euler(15,30,0)*Vector3.back*distance;var turn=Quaternion.LookRotation(-eye);
                    void Shot(float density,string name){
                        RigsScene.View.Density=density;
                        rig.Settle();rig.Draw(eye,turn,90);
                    }
                    Shot(1e6f,null);var full=rig.Read(pixels==300?$"lod-{Path.GetFileNameWithoutExtension(file)}-full":null);
                    foreach(float density in new[]{.125f,.25f,.5f,1f,2f}){
                        Shot(density,null);
                        var part=rig.Read(pixels==300&&(density==.125f||density==.5f)?$"lod-{Path.GetFileNameWithoutExtension(file)}-{widest}-{density}":null);
                        log.WriteLine(FormattableString.Invariant($"{file},{widest},{pixels},{density},{rig.Drawn()},{Psnr(full,part):F2}"));
                    }
                }
            }
            SplatLevels.Widest=1.2f;
            Debug.Log("RIGS scene detail done");
        }
        // The walk of ChunkFlow, in metres.
        static void WalkPose(float t,out Vector3 eye,out Quaternion turn){
            var m=Walking(t)*Matrix4x4.Scale(new Vector3(1/.24f,-1/.24f,1/.24f));
            var pose=m.inverse;eye=pose.GetColumn(3);turn=Quaternion.LookRotation(-(Vector3)pose.GetColumn(2),pose.GetColumn(1));
        }
        static readonly string[] Props={"Motion/scans/lioness.rigs","Formats/sh3.rigs","Formats/ring-sh3.rigs"};
        // Twelve objects of about half a metre around the walk.
        static void AddProps(SceneRig rig,string only=null){
            WalkPose(0,out var eye,out var turn);
            var flat=Quaternion.Euler(0,turn.eulerAngles.y,0);
            for(int i=0;i<12;i++){
                float ahead=1.2f+.45f*i,side=(i%2==0?-1:1)*(.5f+.16f*i);
                rig.Add(only??Props[i%3],eye+flat*new Vector3(side,-.25f+.1f*(i%4),ahead),.06f,40*i);
            }
        }
        static void AddChurch(SceneRig rig){
            // The size and place that ChunkFlow uses: 0.24 of the scan's own units. The player centres and scales a scan.
            var church=rig.Add("Sharp/Church-Refit.rigs",Vector3.zero,1);var clip=church.gpu.clip;
            church.transform.localScale=Vector3.one*(.24f*clip.info.radius/5.9f);
            church.transform.position=.24f*Vector3.Scale(clip.Center,new Vector3(1,-1,1));
        }
        // The picture in the report, with our own ring as the object.
        public static void ScenePicture(){
            foreach(bool together in new[]{false,true}){
                using var rig=new SceneRig(750,824);
                AddChurch(rig);AddProps(rig,"Formats/ring-ref.rigs");RigsScene.Budget=62500;
                WalkPose(0,out var eye,out var turn);
                for(int i=0;i<420;i++)rig.Draw(eye,turn,90,together);
                rig.Read("picture-"+(together?"scene":"apart"));
            }
        }
        // A world with twelve objects: every player on its own against the shared list.
        public static void SceneSpeed(){
            using var log=new StreamWriter(SceneOut+"speed.csv");log.WriteLine("world,mode,record_ms,frame_ms,splats,most,reused");
            using var trace=Environment.GetEnvironmentVariable("RIGS_TRACE")!=null?new StreamWriter(SceneOut+"trace.csv"):null;
            trace?.WriteLine("frame,tier,selected,ceded,pinned,need,floor,want,share,props,propswant,limit,switches,interrupted");
            foreach(bool world in new[]{true,false})foreach(string mode in new[]{"apart","scene","apart","scene"}){
                using var rig=new SceneRig(750,824);
                if(world)AddChurch(rig);
                AddProps(rig);
                RigsScene.Budget=62500;
                bool together=mode=="scene";
                var clock=new System.Diagnostics.Stopwatch();
                double record=0,wall=0,splats=0;int batches=0,most=0,frames=0,reused=0;
                var args=new uint[5];
                int Count(){
                    if(together)return rig.Drawn();
                    int n=0;foreach(var p in rig.players){p.gpu.args.GetData(args,0,0,4);n+=(int)args[1]/2;}return n;
                }
                for(int frame=-420;frame<1152;frame++){
                    if(frame>=0&&frame%12==0)clock.Restart();
                    if(trace!=null&&world&&!together&&frame%4==0){var w=rig.players[0].gpu.clip.spatial;trace.WriteLine($"{frame},{w.TierBudget},{w.Selected},{w.Ceded},{w.Pinned},missing {w.Missing},apart,loads {w.Loads}");}
                    if(trace!=null&&world&&together&&frame%4==0&&rig.view!=null){
                        var w=rig.players[0].gpu.clip.spatial;float all=0,want=0;foreach(var i in rig.view.shown)if(i.gpu.clip.spatial==null){all+=i.share;want+=i.want;}
                        var own=rig.view.shown.Find(i=>i.gpu.clip.spatial!=null);
                        trace.WriteLine(FormattableString.Invariant($"{frame},{w.TierBudget},{w.Selected},{w.Ceded},{w.Pinned},{own.need:F0},{own.floor:F0},{own.want:F0},{own.share:F0},{all:F0},{want:F0},{rig.view.Limit},missing {w.Missing},loads {w.Loads},{w.Switches},{w.Interrupted}"));
                    }
                    WalkPose(Mathf.Max(0,frame)/72f,out var eye,out var turn);
                    rig.Draw(eye,turn,90,together);
                    if(frame==0||frame==400)rig.Read($"walk-{(world?"world":"props")}-{mode}-{frame}");
                    if(frame<0||frame==0||frame==400)continue;
                    record+=rig.cutMs;frames++;if(together&&rig.view.Reused)reused++;
                    if(frame%12!=11)continue;
                    int drawn=Count();clock.Stop();
                    if(frame/12!=0&&frame/12!=400/12){wall+=clock.Elapsed.TotalMilliseconds/12;splats+=drawn;most=Math.Max(most,drawn);batches++;}
                }
                string line=FormattableString.Invariant($"{world},{mode},{record/frames:F3},{wall/batches:F3},{splats/batches:F0},{most},{(double)reused/frames:F2}");
                log.WriteLine(line);Debug.Log("RIGS scene speed "+line);
            }
        }
        // What changes in the picture when the list is built again, on a walk of 1 m/s towards twelve objects.
        public static void ScenePops(){
            using var log=new StreamWriter(SceneOut+"pops.csv");log.WriteLine("budget,frame,splats,over5,over20");
            static int Luma(Color32 c)=>(77*c.r+150*c.g+29*c.b)>>8;
            foreach(int budget in new[]{62500,30000}){
                using var rig=new SceneRig(750,824);RigsScene.Budget=budget;
                for(int i=0;i<12;i++)rig.Add(Props[i%3],new Vector3(-1.1f+.73f*(i%4),-.6f+.6f*(i/4),0),.04f,40*i);
                long five=0,twenty=0;int worst=0,n=0;
                for(int frame=-100;frame<432;frame++){
                    var eye=new Vector3(0,0,-8+Mathf.Max(0,frame)/72f);
                    Color32[] before=null;
                    bool paired=frame>0&&frame%2==0;
                    if(paired){rig.Draw(eye,Quaternion.identity,90,true,true);before=rig.Read();}
                    rig.Draw(eye,Quaternion.identity,90);
                    if(!paired)continue;
                    var after=rig.Read();int a=0,b=0;
                    for(int k=0;k<after.Length;k++){int d=Math.Abs(Luma(after[k])-Luma(before[k]));if(d>5)a++;if(d>20)b++;}
                    five+=a;twenty+=b;worst=Math.Max(worst,b);n++;
                    log.WriteLine($"{budget},{frame},{rig.Drawn()},{a},{b}");
                }
                Debug.Log($"RIGS scene pops budget {budget}: {(double)five/n:F0} pixels over 5, {(double)twenty/n:F0} over 20, most {worst}");
            }
        }
        // Two objects, one of them behind a wall, with baked occlusion culling and a real camera.
        public static void SceneCover(){
            const string path="Assets/RigsV6/SceneCover.unity";
            var scene=UnityEditor.SceneManagement.EditorSceneManager.NewScene(UnityEditor.SceneManagement.NewSceneSetup.EmptyScene);
            var wall=GameObject.CreatePrimitive(PrimitiveType.Cube);wall.transform.position=new Vector3(-3,0,5);wall.transform.localScale=new Vector3(5.8f,12,.5f);
            var floor=GameObject.CreatePrimitive(PrimitiveType.Cube);floor.transform.position=new Vector3(0,-6,5);floor.transform.localScale=new Vector3(30,.5f,30);
            foreach(var g in new[]{wall,floor})GameObjectUtility.SetStaticEditorFlags(g,StaticEditorFlags.OccluderStatic|StaticEditorFlags.OccludeeStatic);
            var camera=new GameObject("Camera").AddComponent<Camera>();camera.fieldOfView=90;camera.nearClipPlane=.05f;camera.farClipPlane=100;
            UnityEditor.SceneManagement.EditorSceneManager.SaveScene(scene,path);
            StaticOcclusionCulling.smallestOccluder=1;StaticOcclusionCulling.smallestHole=.2f;StaticOcclusionCulling.backfaceThreshold=100;
            Require(StaticOcclusionCulling.Compute(),"occlusion bake");
            Debug.Log("RIGS occlusion data "+StaticOcclusionCulling.umbraDataSize);
            var target=new RenderTexture(750,824,24);camera.targetTexture=target;
            using(var rig=new SceneRig(64,64)){
                var a=rig.Add("Formats/ring-ref.rigs",new Vector3(-3,0,9),.1f);var b=rig.Add("Formats/ring-ref.rigs",new Vector3(3,0,9),.1f);
                RigsFeature.Attach(camera);
                bool Shows(RigsPlayer p)=>RigsScene.For(camera).shown.Exists(i=>i.player==p);
                void Look(Vector3 from,Vector3 to,bool first,bool second,string what){
                    camera.transform.position=from;camera.transform.rotation=Quaternion.LookRotation(to-from);camera.Render();
                    Debug.Log($"RIGS cover {what}: {Shows(a)} {Shows(b)}");
                    Require(Shows(a)==first&&Shows(b)==second,"cover "+what);
                }
                var front=new Vector3(0,0,-2);var ahead=new Vector3(0,0,9);
                Look(front,ahead,true,true,"first frame");
                Look(front,ahead,false,true,"behind the wall");
                Look(new Vector3(-10,0,9),new Vector3(0,0,9),true,true,"around the wall at once");
                Look(front,new Vector3(0,0,-9),false,false,"looking away");
                Look(new Vector3(-10,0,9),new Vector3(0,0,9),true,true,"turning back");
                Look(front,ahead,false,true,"behind the wall again");
                a.transform.position=new Vector3(2,1,9);
                Look(front,ahead,true,true,"moved out");
                RigsFeature.Detach();
            }
            camera.targetTexture=null;target.Release();
            UnityEditor.SceneManagement.EditorSceneManager.NewScene(UnityEditor.SceneManagement.NewSceneSetup.EmptyScene);
            AssetDatabase.DeleteAsset(path);AssetDatabase.DeleteAsset("Assets/RigsV6/SceneCover");
            Debug.Log("RIGS scene cover passed");
        }
    }
}
