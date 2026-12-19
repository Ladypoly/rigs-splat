using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
namespace RigsV6.Editor
{
    // Range and FOV use the same budget as Balanced. Compare where each one puts its detail.
    public static partial class Checks
    {
        const string PriorityDir="../outputs/Priority/";
        static readonly DetailPriority[] Modes={DetailPriority.Balanced,DetailPriority.Range,DetailPriority.Fov};
        static readonly (string name,string file)[] Scans={("Church","DetailPC/Church-Refit.rigs"),("Haus","Spatial/Haus-Spatial.rigs"),("Lioness","Motion/scans/Lioness-Spatial.rigs")};
        public static void PriorityAll(){PriorityMenu();PrioritySwitch();PriorityViews();PriorityRoutes();Debug.Log("RIGS priority checks passed");}

        // RIGS_BUDGET tries another splat limit than that of Quest 2.
        static readonly int RigSplats=int.TryParse(Environment.GetEnvironmentVariable("RIGS_BUDGET"),out int n)?n:62500;
        static readonly int RigWide=int.TryParse(Environment.GetEnvironmentVariable("RIGS_WIDTH"),out int w)?w:750,RigHigh=RigWide*824/750;
        sealed class Rig : IDisposable
        {
            public readonly RangeSource src;public readonly RigsClip clip;public readonly SpatialCache p;
            public readonly RigsGpu gpu;public readonly RenderTexture rt;
            public int tick;
            readonly uint[] args=new uint[9];
            public Rig(string file,DetailPriority mode){
                src=new RangeSource("",PriorityDir,default,"../outputs/"+file);
                clip=RigsClip.Open(null,src,true);p=clip.spatial;
                p.EnableResidency(RigSplats);p.EnableFlow();p.Ceiling=RigSplats;p.Priority=mode;
                gpu=new RigsGpu(clip,AssetDatabase.LoadAssetAtPath<ComputeShader>(Root+"Select.compute"),AssetDatabase.LoadAssetAtPath<Shader>(Root+"Splat.shader"),p.Capacity);
                gpu.Compact();gpu.SetMotion(true);gpu.Focus(true);
                rt=new RenderTexture(RigWide,RigHigh,24,RenderTextureFormat.ARGB32){dimension=TextureDimension.Tex2DArray,volumeDepth=2};
                rt.Create();
            }
            public RigsGpu.Request View(string scene,float t){
                var model=QuestComparison.Camera(clip,scene,t);
                var projection=GL.GetGPUProjectionMatrix(Matrix4x4.Perspective(90f,750f/824,.01f,10000),true);
                RigsGpu.View Eye(float sign)=>new RigsGpu.View(model,Matrix4x4.Translate(Vector3.left*(sign*.032f)),projection,RigWide,RigHigh);
                return new RigsGpu.Request{left=Eye(-1),right=Eye(1),instanced=true,limit=50000,width=RigWide,height=RigHigh};
            }
            // The six close Church cameras from CloseTest. None of the weights were tuned on them.
            public RigsGpu.Request Close(int i){
                var model=Matrix4x4.Scale(new Vector3(1,-1,1));var rot=Quaternion.Euler(Pitch[i],Yaw[i],0);
                var projection=GL.GetGPUProjectionMatrix(Matrix4x4.Perspective(90f,750f/824,.01f,10000),true);
                RigsGpu.View Eye(float sign)=>new RigsGpu.View(model,Matrix4x4.TRS(Eyes[i]+rot*Vector3.right*(.032f*sign),rot,new Vector3(1,1,-1)).inverse,projection,RigWide,RigHigh);
                return new RigsGpu.Request{left=Eye(-1),right=Eye(1),instanced=true,limit=50000,width=RigWide,height=RigHigh};
            }
            // Same order as the player: pages, plan, then the stereo draw. Returns CPU ms for the plan and mapping.
            public double Step(RigsGpu.Request r){
                p.ReplayTime=++tick/72f;
                while(p.DecodeNext(src)){}
                var clock=System.Diagnostics.Stopwatch.StartNew();
                p.Publish(gpu);p.Observe(r);
                clock.Stop();
                Submit(gpu,r,rt,true);
                Require(p.Selected<=RigSplats&&p.TierBudget>=50000&&p.TierBudget<=RigSplats,"priority budget");
                return clock.Elapsed.TotalMilliseconds;
            }
            public int Drawn(){
                gpu.args.GetData(args);
                Require(args[1]>0&&args[1]<=2*p.Selected&&args[5]==2,"priority stereo");
                return (int)args[1]/2;
            }
            public void Settle(RigsGpu.Request r,string label){
                int quiet=0;
                for(int n=0;n<1600&&quiet<36;n++){
                    int before=p.Switches,count=p.Selected;
                    Step(r);
                    quiet=before==p.Switches&&count==p.Selected&&p.Missing==0&&p.TierBudget==RigSplats?quiet+1:0;
                }
                Require(quiet>=36,$"priority settle {label} missing={p.Missing} selected={p.Selected}");
            }
            public (float metres,float angle,int refined) Spread(RigsGpu.Request r){
                var eye=(Vector3)((r.left.camera+r.right.camera)*.5f);
                var forward=((Vector3)(r.left.depth+r.right.depth)).normalized;
                var rows=new List<(float d,float a,int n)>();int total=0;
                p.Describe(eye,forward,(d,a,level,n)=>{rows.Add((d*r.left.camera.w,a,n));total+=n;});
                float Median(Comparison<(float d,float a,int n)> order,Func<(float d,float a,int n),float> get){
                    rows.Sort(order);int sum=0;
                    foreach(var row in rows)if((sum+=row.n)*2>=total)return get(row);
                    return 0;
                }
                return (Median((x,y)=>x.d.CompareTo(y.d),x=>x.d),Median((x,y)=>x.a.CompareTo(y.a),x=>x.a),total);
            }
            // Covered fragments per pixel. A hardware-independent proxy for blending cost.
            public float Layers(RigsGpu.Request r){
                var deep=new RenderTexture(RigWide,RigHigh,24,RenderTextureFormat.ARGBHalf){dimension=TextureDimension.Tex2DArray,volumeDepth=2};
                deep.Create();
                using var cmd=new CommandBuffer();
                cmd.SetRenderTarget(deep,0,CubemapFace.Unknown,-1);cmd.ClearRenderTarget(true,true,Color.clear);
                cmd.EnableShaderKeyword("STEREO_INSTANCING_ON");
                gpu.Draw(CommandBufferHelpers.GetRasterCommandBuffer(cmd),r,true);
                cmd.DisableShaderKeyword("STEREO_INSTANCING_ON");cmd.SetInstanceMultiplier(1);
                Graphics.ExecuteCommandBuffer(cmd);
                var old=RenderTexture.active;Graphics.SetRenderTarget(deep,0,CubemapFace.Unknown,0);
                var tex=new Texture2D(RigWide,RigHigh,TextureFormat.RGBAFloat,false);
                tex.ReadPixels(new Rect(0,0,RigWide,RigHigh),0,0);tex.Apply();RenderTexture.active=old;
                double sum=0;foreach(var c in tex.GetRawTextureData<Vector4>())sum+=c.x;
                UnityEngine.Object.DestroyImmediate(tex);deep.Release();UnityEngine.Object.DestroyImmediate(deep);
                return (float)(sum/(RigWide*RigHigh));
            }
            public void Dispose(){gpu.Dispose();src.Dispose();rt.Release();UnityEngine.Object.DestroyImmediate(rt);}
        }

        // Settled images at the nine poses per scan that already have full-scan references.
        public static void PriorityViews(){
            Directory.CreateDirectory(PriorityDir);
            using var log=new StreamWriter(PriorityDir+"views.csv"){AutoFlush=true};
            log.WriteLine("scene,mode,view,frame,selected,drawn,refined,mid,close,original,metres,angle,layers,bytes,loads,settle");
            foreach(var scan in Scans)foreach(var mode in Modes)
                for(int view=0;view<3;view++)foreach(int frame in new[]{0,24,48}){
                    using var rig=new Rig(scan.file,mode);
                    float start=view==0?0:view==1?5.4f:13.6f;
                    var r=rig.View(scan.name,start+frame/72f);
                    string id=$"{scan.name}-{mode}-{view}-{frame}";
                    rig.Settle(r,id);
                    var (metres,angle,refined)=rig.Spread(r);
                    log.WriteLine(FormattableString.Invariant($"{scan.name},{mode},{view},{frame},{rig.p.Selected},{rig.Drawn()},{refined},{rig.p.Mid},{rig.p.Close},{rig.p.Original},{metres:F3},{angle:F2},{rig.Layers(r):F3},{rig.src.Bytes},{rig.p.Loads},{rig.tick}"));
                    Save(rig.rt,0,"../Priority/"+id);
                    if(frame==0)Save(rig.rt,1,"../Priority/"+id+"R");
                }
            foreach(var mode in Modes)for(int i=0;i<Eyes.Length;i++){
                using var rig=new Rig(Scans[0].file,mode);
                rig.Settle(rig.Close(i),$"close {mode} {i}");rig.Drawn();
                Save(rig.rt,0,$"../Priority/Close-{mode}-{i}");
            }
            Debug.Log("RIGS priority views passed");
        }

        // The 25 second device route, with paired images at fixed poses in three short windows.
        public static void PriorityRoutes(){
            Directory.CreateDirectory(PriorityDir);
            using var log=new StreamWriter(PriorityDir+"routes.csv"){AutoFlush=true};
            log.WriteLine("scene,mode,frame,target,selected,missing,switches,interrupted,loads,bytes,cpu,over5,over20,mae");
            var tex=new Texture2D(750,824,TextureFormat.RGBA32,false);
            var prior=new byte[750*824];
            foreach(var scan in Scans)foreach(var mode in Modes){
                using var rig=new Rig(scan.file,mode);
                void Read(){
                    var old=RenderTexture.active;Graphics.SetRenderTarget(rig.rt,0,CubemapFace.Unknown,0);
                    tex.ReadPixels(new Rect(0,0,750,824),0,0);tex.Apply();RenderTexture.active=old;
                }
                static byte Luma(Color32 c)=>(byte)((77*c.r+150*c.g+29*c.b)>>8);
                for(int frame=-360;frame<1800;frame++){
                    var r=rig.View(scan.name,Mathf.Max(0,frame)/72f);
                    bool paired=frame>0&&frame<=48||frame>389&&frame<=437||frame>979&&frame<=1027;
                    if(paired){
                        using var cmd=new CommandBuffer();
                        cmd.SetRenderTarget(rig.rt,0,CubemapFace.Unknown,-1);cmd.ClearRenderTarget(true,true,Color.clear);
                        cmd.EnableShaderKeyword("STEREO_INSTANCING_ON");
                        rig.gpu.Draw(CommandBufferHelpers.GetRasterCommandBuffer(cmd),r);
                        cmd.DisableShaderKeyword("STEREO_INSTANCING_ON");cmd.SetInstanceMultiplier(1);
                        Graphics.ExecuteCommandBuffer(cmd);Read();
                        var raw=tex.GetRawTextureData<Color32>();
                        for(int k=0;k<prior.Length;k++)prior[k]=Luma(raw[k]);
                    }
                    double cpu=rig.Step(r);
                    int small=-1,big=-1;double mae=-1;
                    if(paired){
                        Read();small=big=0;mae=0;
                        var raw=tex.GetRawTextureData<Color32>();
                        for(int y=41;y<783;y++)for(int x=38;x<712;x++){
                            int d=Mathf.Abs(Luma(raw[y*750+x])-prior[y*750+x]);
                            mae+=d;if(d>5)small++;if(d>20)big++;
                        }
                        mae/=674.0*742;
                    }
                    var p=rig.p;
                    if(frame%72==0)rig.Drawn();
                    log.WriteLine(FormattableString.Invariant($"{scan.name},{mode},{frame},{p.TierBudget},{p.Selected},{p.Missing},{p.Switches},{p.Interrupted},{p.Loads},{rig.src.Bytes},{cpu:F4},{small},{big},{mae:F5}"));
                }
                Debug.Log($"RIGS priority route passed {scan.name} {mode} peak={rig.p.Peak}");
            }
            UnityEngine.Object.DestroyImmediate(tex);
        }

        // Change the setting on an open scan. No reload, no budget overrun, no dropped fade.
        public static void PrioritySwitch(){
            foreach(var scan in Scans){
                using var rig=new Rig(scan.file,DetailPriority.Balanced);
                var r=rig.View(scan.name,0);
                rig.Settle(r,"start");
                var first=rig.Spread(r);
                var seen=new List<string>{$"Balanced {first}"};
                foreach(var mode in new[]{DetailPriority.Range,DetailPriority.Fov,DetailPriority.Balanced}){
                    int before=rig.p.Switches,cut=rig.p.Interrupted;
                    rig.p.Priority=mode;rig.Settle(r,scan.name+" to "+mode);
                    Require(rig.p.Switches>before,"priority had no effect "+scan.name+" "+mode);
                    seen.Add($"{mode} {rig.Spread(r)} changes={rig.p.Switches-before} interrupted={rig.p.Interrupted-cut}");
                }
                Debug.Log("RIGS priority switch "+scan.name+" "+string.Join(" | ",seen));
            }
        }

        // Drive the headset menu itself, draw its real mesh and apply the choice to an open scan.
        public static void PriorityMenu(){
            CheckPointer();
            Directory.CreateDirectory(PriorityDir);
            const BindingFlags hidden=BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public;
            var host=new GameObject("Priority menu");host.SetActive(false);
            GameObject panel=null;
            try{
                var player=host.AddComponent<RigsTestHarness>();
                host.AddComponent<Camera>();
                var viewer=host.AddComponent<PerchViewer>();viewer.player=player;
                var menu=host.AddComponent<HausMenu>();
                object Field(object o,string name)=>o.GetType().GetField(name,hidden).GetValue(o);
                void Put(object o,string name,object value)=>o.GetType().GetField(name,hidden).SetValue(o,value);
                void Call(string name,params object[] args)=>typeof(HausMenu).GetMethod(name,hidden).Invoke(menu,args);
                using var rig=new Rig(Scans[2].file,DetailPriority.Balanced);
                menu.Init(viewer);
                Put(player,"choice",RigsTestHarness.LionessFlow);player.Streaming=true;player.gpu=rig.gpu;
                Call("Toggle",true);
                panel=(GameObject)Field(menu,"root");
                Require(((string[])typeof(HausMenu).GetField("Fields",BindingFlags.Static|BindingFlags.NonPublic).GetValue(null)).Length==HausPointer.Rows,"menu rows match pointer rows");
                Require(HausMenu.Priorities.Length==Modes.Length,"menu priorities");
                Put(menu,"line",4);
                void Shot(string name){
                    Call("Paint");
                    var rt=new RenderTexture(1248,987,24,RenderTextureFormat.ARGB32);rt.Create();
                    using var cmd=new CommandBuffer();
                    cmd.SetRenderTarget(rt);cmd.ClearRenderTarget(true,true,Color.black);
                    cmd.SetViewProjectionMatrices(Matrix4x4.Translate(Vector3.back*5),Matrix4x4.Ortho(-416,416,-329,329,.1f,10));
                    cmd.DrawMesh((Mesh)Field(menu,"mesh"),Matrix4x4.identity,(Material)Field(menu,"mat"));
                    Graphics.ExecuteCommandBuffer(cmd);
                    Save(rt,0,"../Priority/menu-"+name);rt.Release();UnityEngine.Object.DestroyImmediate(rt);
                }
                foreach(var mode in Modes){
                    Require((int)Field(menu,"priority")==(int)mode,"menu cycle");
                    Shot(mode.ToString());Call("Adjust",1);
                }
                Require((int)Field(menu,"priority")==0,"menu wraps");
                Call("Adjust",-1);
                Require(player.Priority==DetailPriority.Fov&&rig.p.Priority==DetailPriority.Fov&&player.gpu==rig.gpu&&player.MenuOpen,"detail applies at once without reload");
                player.gpu=null;
                Debug.Log("RIGS priority menu passed");
            }finally{
                if(panel)UnityEngine.Object.DestroyImmediate(panel);
                UnityEngine.Object.DestroyImmediate(host);
            }
        }
    }
}
