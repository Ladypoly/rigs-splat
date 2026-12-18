using System;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
namespace RigsV6.Editor
{
    public static partial class Checks
    {
        const string DetailDir="../outputs/DetailPC/";
        static readonly Vector3[] Eyes={new(-7.3f,2,-4.55f),new(-3.6f,2.1f,-5.85f),new(3.1f,2.15f,-4.42f),new(6.1f,1.9f,-3.15f),new(-8.51f,1.13f,-4.17f),new(-5.25f,1.05f,-5.45f)};
        static readonly float[] Yaw={9,-10,-14,-18,33,32},Pitch={-7,-6,-9,-9,48,50};
        public static void LightChecks(){CloseTest("Flow",true);CloseTest("Silk",true);}
        static void ProbeLight(RigsGpu gpu,RigsGpu.Request r,RenderTexture rt,string name,int i,int frame){
            var dir="../outputs/SilkPC/";
            Directory.CreateDirectory(dir);
            using var file=new BinaryWriter(File.Create(dir+name+i+".luma"));
            var tex=new Texture2D(750,824,TextureFormat.RGBA32,false);
            var pixels=new byte[750*824];
            var prior=RenderTexture.active;
            // Keep the actual camera, order, pages and fades constant. Only
            // the view-dependent color origin gets the 9 and 13 Hz perturbation.
            for(int j=0;j<144;j++){
                float phase=2*Mathf.PI*j/72;
                var offset=j<108?new Vector3(.006f*Mathf.Sin(9*phase),.004f*Mathf.Cos(13*phase),0):Vector3.zero;
                // SH directions are evaluated in scan coordinates (model flips Y).
                r.lightProbe=(Vector3)(.5f*(r.left.camera+r.right.camera))+offset;
                gpu.clip.spatial.ReplayTime=(frame+j+1)/72f;
                Submit(gpu,r,rt,true);
                Graphics.SetRenderTarget(rt,0,CubemapFace.Unknown,0);
                tex.ReadPixels(new Rect(0,0,750,824),0,0);tex.Apply();
                var rgba=tex.GetRawTextureData<Color32>();
                for(int k=0;k<pixels.Length;k++){
                    var c=rgba[k];pixels[k]=(byte)((77*c.r+150*c.g+29*c.b)>>8);
                }
                file.Write(pixels);
            }
            RenderTexture.active=prior;UnityEngine.Object.DestroyImmediate(tex);
        }
        public static void FlowClose(){CloseTest("Flow");}
        public static void CloseChecks(){foreach(var preset in new[]{"Steady","Facets","Detail"})CloseTest(preset);}
        public static void DetailOnly(){CloseTest("Bridge");}
        public static void VerifyDetail(){CheckDemo();CloseTest("Refit");}
        public static void RefitChecks(){CloseTest("Refit");CloseTest("Balanced");}
        public static void FocusChecks(){
            CloseTest("Focus");
            RunSmooth("Focus",true,true);
            RunSmooth("Focus",true);
        }
        static void CloseTest(string name,bool probe=false){
            Directory.CreateDirectory(DetailDir);
            using var log=new StreamWriter(DetailDir+name+"-close.csv"){AutoFlush=true};
            log.WriteLine("view,frames,target,selected,drawn,mid,close,original,bytes,loads,missing");
            var shader=AssetDatabase.LoadAssetAtPath<ComputeShader>(Root+"Select.compute");
            var surface=AssetDatabase.LoadAssetAtPath<Shader>(Root+"Splat.shader");
            const int w=750,h=824;
            var rt=new RenderTexture(w,h,24,RenderTextureFormat.ARGB32){dimension=TextureDimension.Tex2DArray,volumeDepth=2};
            rt.Create();
            var model=Matrix4x4.Scale(new Vector3(1,-1,1));
            var projection=GL.GetGPUProjectionMatrix(Matrix4x4.Perspective(90f,(float)w/h,.01f,10000),true);
            for(int i=0;i<Eyes.Length;i++){
                using var src=new RangeSource("",DetailDir,default,name=="Steady"?"../outputs/Steady/Church-Nested.rigs":DetailDir+(name=="Facets"||name=="Detail"?"Church-Facets.rigs":name=="Bridge"?"Church-Detail.rigs":"Church-Refit.rigs"));
                var clip=RigsClip.Open(null,src,true);
                var p=clip.spatial;
                p.EnableResidency();p.EnableSteady();
                p.Detail=name=="Detail"||p.FinePages;p.Balanced=name=="Balanced";
                if(name=="Focus")p.EnableFocusDetail();
                if(name=="Flow")p.EnableFlow();
                if(name=="Silk")p.EnableSilk();
                using var gpu=new RigsGpu(clip,shader,surface,p.Capacity);
                gpu.Compact();gpu.SetMotion(true);gpu.Focus(true);
                var rot=Quaternion.Euler(Pitch[i],Yaw[i],0);
                RigsGpu.View Eye(float sign){
                    var pose=Matrix4x4.TRS(Eyes[i]+rot*Vector3.right*(.032f*sign),rot,new Vector3(1,1,-1));
                    return new RigsGpu.View(model,pose.inverse,projection,w,h);
                }
                var r=new RigsGpu.Request{left=Eye(-1),right=Eye(1),instanced=true,limit=50000,width=w,height=h};
                int quiet=0;
                for(int frame=0;frame<1400;frame++){
                    p.ReplayTime=frame/72f;
                    while(p.DecodeNext(src)){}
                    int before=p.Switches;int count=p.Selected;p.Publish(gpu);p.Observe(r);Submit(gpu,r,rt,true);
                    Require(p.Selected<=62500&&p.TierBudget>=50000&&p.TierBudget<=62500,"close budget");
                    quiet=before==p.Switches&&count==p.Selected&&p.Missing==0&&p.TierBudget==62500?quiet+1:0;
                    if(quiet<36)continue;
                    var args=new uint[9];gpu.args.GetData(args);
                    Require(args[1]>0&&args[1]<=2*p.Selected&&args[5]==2,"close stereo");
                    log.WriteLine($"{i},{frame+1},{p.TierBudget},{p.Selected},{args[1]/2},{p.Mid},{p.Close},{p.Original},{src.Bytes},{p.Loads},{p.Missing}");
                    Save(rt,0,"../DetailPC/"+name+i);Save(rt,1,"../DetailPC/"+name+i+"R");
                    if(probe)ProbeLight(gpu,r,rt,name,i,frame);
                    break;
                }
                Require(quiet>=36,"close settle "+name+" "+i+" pending="+p.Missing+" selected="+p.Selected+" budget="+p.TierBudget);
            }
            rt.Release();UnityEngine.Object.DestroyImmediate(rt);
            Debug.Log("RIGS close passed "+name);
        }
    }
}
