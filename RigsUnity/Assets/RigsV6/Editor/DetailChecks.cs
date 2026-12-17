using System.IO;
using UnityEditor;
using UnityEngine;
namespace RigsV6.Editor
{
    public static partial class Checks
    {
        public static void DetailChecks(){
            const string dir="../outputs/Motion/detail/";
            Directory.CreateDirectory(dir);
            using var log=new StreamWriter(dir+"draws.csv"){AutoFlush=true};
            log.WriteLine("view,near,budget,width,selected,original,loads,ms");
            var shader=AssetDatabase.LoadAssetAtPath<ComputeShader>(Root+"Select.compute");
            var surface=AssetDatabase.LoadAssetAtPath<Shader>(Root+"Splat.shader");
            foreach(int i in new[]{0,1,2})foreach(bool near in new[]{false,true})foreach(int budget in new[]{50000,100000,200000}){
                using var src=new RangeSource("",dir,default,"../outputs/Spatial/Haus-Spatial.rigs");
                var clip=RigsClip.Open(null,src,true);
                using var gpu=new RigsGpu(clip,shader,surface,200000);
                gpu.Compact();gpu.SetMotion(true);gpu.Focus(true);
                var p=clip.spatial;p.NearPriority=near;p.ReplayTime=0;
                foreach(int w in new[]{576,864,1152}){
                    var r=Inside(gpu,budget,false,i,false,true);
                    r.width=r.height=w;
                    if(w==576){
                        p.Plan(r);p.Publish(gpu);
                        for(int k=0;p.Missing>0&&k<2048;k++){
                            while(p.DecodeNext(src)){}
                            p.Publish(gpu);
                        }
                        Require(p.Missing==0,"missing pages");
                        p.ReplayTime=.3f;p.Publish(gpu);
                    }
                    var rt=new RenderTexture(w,w,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.Default);
                    rt.Create();var args=new uint[4];Submit(gpu,r,rt);gpu.args.GetData(args);
                    Require(args[0]==6&&args[1]>0&&args[1]<=budget,"invalid draw");
                    var sw=System.Diagnostics.Stopwatch.StartNew();
                    for(int n=0;n<12;n++){gpu.Focus(true);Submit(gpu,r,rt);}
                    gpu.args.GetData(args);sw.Stop();
                    string id=$"{i}-{(near?1:0)}-{budget}-{w}";
                    Save(rt,0,"../Motion/detail/"+id);
                    log.WriteLine(System.FormattableString.Invariant($"{i},{(near?1:0)},{budget},{w},{args[1]},{p.Original},{p.Loads},{sw.Elapsed.TotalMilliseconds/12:F4}"));
                    rt.Release();Object.DestroyImmediate(rt);
                }
            }
            Debug.Log("RIGS detail checks passed");
        }
    }
}
