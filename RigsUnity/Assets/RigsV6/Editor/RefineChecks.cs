using System;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;
namespace RigsV6.Editor
{
    // Stills, close views and the moving route for any spatial archives. RIGS_CASES holds tag|scene|path under outputs;...
    public static partial class Checks
    {
        public static void RefineAll(){RefineViews();RefineClose();RefineRoutes();Debug.Log("RIGS refine checks passed");}
        public static void RefineRoutes(){
            var cases=Array.ConvertAll(Environment.GetEnvironmentVariable("RIGS_CASES").Split(';'),x=>x.Split('|'));
            using var log=new StreamWriter("../outputs/Refine/unity/"+(Environment.GetEnvironmentVariable("RIGS_LOG")??"routes")+".csv"){AutoFlush=true};
            log.WriteLine("scene,mode,frame,target,selected,missing,switches,interrupted,loads,bytes,cpu,over5,over20,mae");
            var tex=new Texture2D(750,824,TextureFormat.RGBA32,false);
            var prior=new byte[750*824];
            foreach(var c in cases){
                var scan=(name:c[1],file:c[2]);var mode=c[0];
                using var rig=new Rig(scan.file,DetailPriority.Balanced);
                if(c.Length>3&&c[3]=="wide")rig.p.Rank(new SpatialCache.Ranking{near=1,deep=.45f,center=.4f,border=1.05f});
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
                    foreach(int at in new[]{0,389,979})if(frame>=at&&frame<=at+48&&(frame-at)%24==0)Save(rig.rt,0,$"../Refine/unity/move-{c[0]}-{Array.IndexOf(new[]{0,389,979},at)}-{frame-at}");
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
        // Close cameras. Haus reads its own list, Church uses the six from CloseTest.
        public static void RefineClose(){
            foreach(var row in Environment.GetEnvironmentVariable("RIGS_CASES").Split(';')){
                var c=row.Split('|');
                var list=c[1]=="Church"?null:c[1]!="Haus"?Array.Empty<string>():File.ReadAllLines("../outputs/Refine/close.txt");
                for(int i=0;i<(list?.Length??Eyes.Length);i++){
                    using var rig=new Rig(c[2],DetailPriority.Balanced);
                    RigsGpu.Request r;
                    if(list==null)r=rig.Close(i);
                    else{
                        var v=Array.ConvertAll(list[i].Split(' '),x=>float.Parse(x,System.Globalization.CultureInfo.InvariantCulture));
                        var model=Matrix4x4.Scale(new Vector3(1,-1,1));var rot=Quaternion.Euler(v[4],v[3],0);var at=new Vector3(v[0],v[1],v[2]);
                        var projection=GL.GetGPUProjectionMatrix(Matrix4x4.Perspective(90f,750f/824,.01f,10000),true);
                        RigsGpu.View Eye(float sign)=>new RigsGpu.View(model,Matrix4x4.TRS(at+rot*Vector3.right*(.032f*sign),rot,new Vector3(1,1,-1)).inverse,projection,750,824);
                        r=new RigsGpu.Request{left=Eye(-1),right=Eye(1),instanced=true,limit=50000,width=750,height=824};
                    }
                    rig.Settle(r,row+i);
                    Debug.Log(FormattableString.Invariant($"RIGS close {c[0]} {i} selected={rig.p.Selected} mid={rig.p.Mid} close={rig.p.Close} original={rig.p.Original} layers={rig.Layers(r):F1}"));
                    Save(rig.rt,0,$"../Refine/unity/close-{c[0]}-{i}");
                }
            }
        }
        public static void RefineViews(){
            const string dir="../outputs/Refine/unity/";
            Directory.CreateDirectory(dir);
            foreach(var row in Environment.GetEnvironmentVariable("RIGS_CASES").Split(';')){
                var c=row.Split('|');
                using var log=new StreamWriter(dir+c[0]+".csv"){AutoFlush=true};
                log.WriteLine("view,frame,selected,drawn,layers,loads,bytes");
                for(int view=0;view<3;view++)foreach(int frame in new[]{0,24,48}){
                    using var rig=new Rig(c[2],DetailPriority.Balanced);
                    if(c.Length>3&&c[3]=="wide")rig.p.Rank(new SpatialCache.Ranking{near=1,deep=.45f,center=.4f,border=1.05f});
                    var r=rig.View(c[1],(view==0?0:view==1?5.4f:13.6f)+frame/72f);
                    rig.Settle(r,row);
                    log.WriteLine(FormattableString.Invariant($"{view},{frame},{rig.p.Selected},{rig.Drawn()},{rig.Layers(r):F2},{rig.p.Loads},{rig.src.Bytes}"));
                    Save(rig.rt,0,$"../Refine/unity/{c[0]}-{view}-{frame}");
                }
            }
            Debug.Log("RIGS refine views passed");
        }
    }
}
