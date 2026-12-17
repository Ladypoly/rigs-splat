using System;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
namespace RigsV6.Editor
{
    public static partial class Checks
    {
        public static void SmoothChecks(){RunSmooth("Near");RunSmooth("Radial");RunSmooth("Smooth");}
        public static void SmoothOnly(){RunSmooth("Smooth");}
        public static void CheckDemo(){
            const string dir="../outputs/Demo/";
            using var source=new RangeSource("",dir,default,dir+"Courtyard.rigs");
            var clip=RigsClip.Open(null,source,true);
            var p=clip.spatial;
            p.EnableResidency();p.Surface=p.Efficient=p.Near=p.Smooth=p.Soft=true;
            using var gpu=new RigsGpu(clip,AssetDatabase.LoadAssetAtPath<ComputeShader>(Root+"Select.compute"),
                AssetDatabase.LoadAssetAtPath<Shader>(Root+"Splat.shader"),62500);
            gpu.Compact();gpu.SetMotion(true);gpu.Focus(true);
            var rt=new RenderTexture(750,824,24,RenderTextureFormat.ARGB32);
            rt.Create();
            PerchViewer.ChurchView(out var pos,out var rot);
            var eye=new RigsGpu.View(Matrix4x4.Scale(new Vector3(1,-1,1)),Matrix4x4.TRS(pos,rot,new Vector3(1,1,-1)).inverse,
                GL.GetGPUProjectionMatrix(Matrix4x4.Perspective(70,750f/824,.01f,10000),true),750,824);
            var request=new RigsGpu.Request{left=eye,right=eye,width=750,height=824,limit=50000};
            for(int j=0;j<600;j++){
                p.ReplayTime=j/72f;
                while(p.DecodeNext(source)){}
                p.Publish(gpu);p.Observe(request);Submit(gpu,request,rt);
                Require(p.Selected<=62500,"demo exceeds budget");
            }
            var args=new uint[9];gpu.args.GetData(args);
            Require(args[1]>0&&args[1]<=62500&&p.Missing==0,"demo did not settle");
            Directory.CreateDirectory(Out);
            Save(rt,0,"../Demo/preview");
            rt.Release();UnityEngine.Object.DestroyImmediate(rt);
            Debug.Log($"RIGS sample passed {args[1]} splats");
        }
        public static void FinalSmoothChecks(){CheckDemo();SmoothOnly();}
        static void RunSmooth(string name){
            const int w=750,h=824;
            const string dir="../outputs/Smooth/";
            Directory.CreateDirectory(dir);
            using var log=new StreamWriter(dir+name+".csv"){AutoFlush=true};
            log.WriteLine("frame,target,selected,drawn,loads,missing,changes,blends,interrupted,deferred,entries,ready,offscreen,hits,evicted,bytes");
            using var timed=new BinaryWriter(File.Create(dir+name+".raw"));
            var shader=AssetDatabase.LoadAssetAtPath<ComputeShader>(Root+"Select.compute");
            var surface=AssetDatabase.LoadAssetAtPath<Shader>(Root+"Splat.shader");
            using var src=new RangeSource("",dir,default,"../outputs/Surface/Church-Fine.rigs");
            var clip=RigsClip.Open(null,src,true);
            var p=clip.spatial;
            p.EnableResidency();p.Surface=p.Efficient=p.Near=true;p.Smooth=name=="Smooth";p.Soft=name!="Near";
            using var gpu=new RigsGpu(clip,shader,surface,p.Capacity);
            gpu.Compact();gpu.SetMotion(true);gpu.Focus(true);
            var rt=new RenderTexture(w,h,24,RenderTextureFormat.ARGB32){dimension=TextureDimension.Tex2DArray,volumeDepth=2};
            rt.Create();
            var tex=new Texture2D(w,h,TextureFormat.RGBA32,false);
            var pixels=new byte[w*h];
            var args=new uint[9];
            void Capture(){
                var previous=RenderTexture.active;
                Graphics.SetRenderTarget(rt,0,CubemapFace.Unknown,0);
                tex.ReadPixels(new Rect(0,0,w,h),0,0);tex.Apply();RenderTexture.active=previous;
                var rgba=tex.GetRawTextureData<Color32>();
                for(int j=0;j<pixels.Length;j++){
                    var color=rgba[j];pixels[j]=(byte)((color.r*77+color.g*150+color.b*29)>>8);
                }
                timed.Write(pixels);
            }
            var projection=GL.GetGPUProjectionMatrix(Matrix4x4.Perspective(90f,(float)w/h,.01f,10000),true);
            var model=Matrix4x4.Scale(new Vector3(1,-1,1));
            PerchViewer.ChurchView(out var pos,out var rot);
            for(int frame=-360;frame<2052;frame++){
                if(frame>=0)MotionTrial.ScenePose(true,Math.Min(1799,frame)/72f,out pos,out rot);
                RigsGpu.View Eye(float sign){
                    var pose=Matrix4x4.TRS(pos+rot*Vector3.right*(.032f*sign),rot,new Vector3(1,1,-1));
                    return new RigsGpu.View(model,pose.inverse,projection,w,h);
                }
                var r=new RigsGpu.Request{left=Eye(-1),right=Eye(1),instanced=true,limit=50000,width=w,height=h};
                bool sample=frame>=-355&&frame< -60||frame>=40&&frame<160||frame>=550&&frame<640||frame>=1125&&frame<1220;
                // Reproject the last cut at the *same* camera as its successor.
                // Excludes apparent motion, retains sorting, fades and page arrivals.
                if(sample){
                    using var cmd=new CommandBuffer();
                    cmd.SetRenderTarget(rt,0,CubemapFace.Unknown,-1);
                    cmd.ClearRenderTarget(true,true,Color.black);
                    cmd.EnableShaderKeyword("STEREO_INSTANCING_ON");
                    gpu.Draw(CommandBufferHelpers.GetRasterCommandBuffer(cmd),r);
                    cmd.DisableShaderKeyword("STEREO_INSTANCING_ON");cmd.SetInstanceMultiplier(1);
                    Graphics.ExecuteCommandBuffer(cmd);Capture();
                }
                p.ReplayTime=(frame+360)/72f;
                while(p.DecodeNext(src)){}
                p.Publish(gpu);p.Observe(r);Submit(gpu,r,rt,true);
                if(sample)Capture();
                gpu.args.GetData(args);
                Require(p.Selected<=62500&&args[1]<=125000&&args[4]==args[1]*3&&args[5]==2,"stereo capacity");
                if(frame> -360)Require(args[1]>0&&p.TierBudget>=50000&&p.TierBudget<=62500,"stereo output");
                log.WriteLine($"{frame},{p.TierBudget},{p.Selected},{args[1]/2},{p.Loads},{p.Missing},{p.Switches},{p.Blends},{p.Interrupted},{p.Deferred},{p.DetailEntries},{p.ReadyEntries},{p.OffscreenLoads},{p.PrefetchHits},{p.Evictions},{src.Bytes}");
                if(frame==11||frame==431||frame==1007||frame==1583||frame== -1){
                    Save(rt,0,"../Smooth/"+name+frame);
                    if(frame== -1)Save(rt,1,"../Smooth/"+name+"Right");
                    var old=RenderTexture.active;Graphics.SetRenderTarget(rt,0,CubemapFace.Unknown,0);
                    tex.ReadPixels(new Rect(0,0,w,h),0,0);tex.Apply();RenderTexture.active=old;
                    File.WriteAllBytes(dir+name+frame+"-alpha.png",tex.EncodeToPNG());
                }
            }
            Require(p.Missing==0&&p.TierBudget==62500,"recovery");
            rt.Release();UnityEngine.Object.DestroyImmediate(rt);UnityEngine.Object.DestroyImmediate(tex);
            var single=new RenderTexture(1196,824,24,RenderTextureFormat.ARGB32);single.Create();
            PerchViewer.ChurchView(out pos,out rot);
            var v=new RigsGpu.View(model,Matrix4x4.TRS(pos,rot,new Vector3(1,1,-1)).inverse,
                GL.GetGPUProjectionMatrix(Matrix4x4.Perspective(70,1196f/824,.01f,10000),true),1196,824);
            var rq=new RigsGpu.Request{left=v,right=v,limit=62500,width=1196,height=824};
            for(int j=0;j<800;j++){
                p.ReplayTime=(2412+j)/72f;
                while(p.DecodeNext(src)){}
                p.Publish(gpu);p.Observe(rq);Submit(gpu,rq,single);
            }
            Require(p.Missing==0&&p.Selected<=62500,"settled");
            Save(single,0,"../Smooth/tower-"+name);
            single.Release();UnityEngine.Object.DestroyImmediate(single);
            Debug.Log($"RIGS smooth passed {name} peak={p.Peak} GPU={gpu.BufferBytes}");
        }
    }
}
