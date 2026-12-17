using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
namespace RigsV6.Editor
{
    // PC workload replay. Fixed simulation clock, mobile cache and upload limits.
    public static partial class Checks
    {
        public static void QuestSimulation(){
            const string dir="../outputs/Motion/simulation/";
            Directory.CreateDirectory(dir);
            using var log=new StreamWriter(dir+"frames.csv"){AutoFlush=true};
            log.WriteLine("width,height,budget,near,frame,pcMs,selected,drawn,loads,evictions,missing,changes,buffers");
            var shader=AssetDatabase.LoadAssetAtPath<ComputeShader>(Root+"Select.compute");
            var surface=AssetDatabase.LoadAssetAtPath<Shader>(Root+"Splat.shader");
            Debug.Log("Quest simulation on "+SystemInfo.graphicsDeviceName);
            foreach(var setting in new[]{(664,50000,0),(750,50000,0),(750,50000,1),
                (750,62500,0),(750,62500,1),(750,75000,0),(750,75000,1),(866,50000,0),(866,50000,1),
                (866,100000,0),(866,100000,1),(866,200000,0),(866,200000,1),(1152,50000,0),(664,50000,1)}){
                var (w,budget,near)=setting;
                int h=Mathf.RoundToInt(w*.55f)*2;
                using var src=new RangeSource("",dir,default,"../outputs/Spatial/Haus-Spatial.rigs");
                var clip=RigsClip.Open(null,src,true);
                using var gpu=new RigsGpu(clip,shader,surface,200000);
                gpu.Compact();gpu.SetMotion(true);gpu.Focus(true);
                var p=clip.spatial;p.NearPriority=near==1;
                var rt=new RenderTexture(w,h,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.Default){
                    dimension=TextureDimension.Tex2DArray,volumeDepth=2,antiAliasing=1};
                rt.Create();
                var projection=GL.GetGPUProjectionMatrix(Matrix4x4.Perspective(90f,(float)w/h,.01f,10000),true);
                var model=Matrix4x4.Scale(new Vector3(1,-1,1));
                var args=new uint[4];var clock=new System.Diagnostics.Stopwatch();
                for(int frame=-144;frame<1800;frame++){
                    if(frame%12==0)clock.Restart();
                    MotionTrial.PathPose(Mathf.Max(frame,0)/72f,out var pos,out var rot);
                    RigsGpu.View Eye(float sign){
                        var pose=Matrix4x4.TRS(pos+rot*Vector3.right*(.032f*sign),rot,new Vector3(1,1,-1));
                        return new RigsGpu.View(model,pose.inverse,projection,w,h);
                    }
                    var r=new RigsGpu.Request{left=Eye(-1),right=Eye(1),instanced=true,limit=budget,width=w,height=h};
                    p.ReplayTime=(frame+144)/72f;
                    while(p.DecodeNext(src)){}
                    p.Publish(gpu);p.Observe(r);Submit(gpu,r,rt);
                    Require(p.Selected<=200000,"visible limit");
                    if((frame+1)%12!=0)continue;
                    gpu.args.GetData(args);clock.Stop();
                    Require(args[0]==6&&args[1]>0&&args[1]<=400000&&args[1]%2==0,"stereo arguments");
                    if(frame<0)continue;
                    log.WriteLine(System.FormattableString.Invariant($"{w},{h},{budget},{near},{frame},{clock.Elapsed.TotalMilliseconds/12:F5},{p.Selected},{args[1]/2},{p.Loads},{p.Evictions},{p.Missing},{p.Switches},{gpu.BufferBytes}"));
                    if(frame==431){
                        for(int i=0;i<2;i++)Save(rt,i,$"../Motion/simulation/{w}-{budget}-{near}-{i}");
                    }
                }
                rt.Release();Object.DestroyImmediate(rt);
                Debug.Log($"RIGS simulation completed {setting}");
            }
        }
    }
}
