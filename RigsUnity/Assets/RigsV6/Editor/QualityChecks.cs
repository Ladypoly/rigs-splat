using System;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;
namespace RigsV6.Editor
{
    // Cost and behaviour of a spatial scan at several splat limits, see docs/ADAPTIVE-QUALITY-PLAN.md. Same RIGS_CASES as RefineChecks.
    public static partial class Checks
    {
        public static void QualityAll(){RefineViews();RefineClose();QualitySpeed();}
        // Time per frame on this PC for both eyes, with the whole GPU queue finished, at a still camera.
        public static void QualitySpeed(){
            Directory.CreateDirectory("../outputs/Quality");
            using var log=new StreamWriter("../outputs/Quality/speed-"+RigSplats+".csv"){AutoFlush=true};
            log.WriteLine("scene,limit,round,selected,still,moving,plan");
            foreach(var row in Environment.GetEnvironmentVariable("RIGS_CASES").Split(';')){
                var c=row.Split('|');
                using var rig=new Rig(c[2],DetailPriority.Balanced);
                rig.Settle(rig.View(c[1],0),row);
                var pixel=new Texture2D(1,1,TextureFormat.RGBA32,false);
                void Finish(){
                    var old=RenderTexture.active;Graphics.SetRenderTarget(rig.rt,0,CubemapFace.Unknown,0);
                    pixel.ReadPixels(new Rect(0,0,1,1),0,0);RenderTexture.active=old;
                }
                for(int round=0;round<3;round++){
                    int selected=rig.p.Selected;
                    Finish();var clock=System.Diagnostics.Stopwatch.StartNew();
                    for(int i=0;i<300;i++){rig.Step(rig.View(c[1],0));Finish();}
                    double still=clock.Elapsed.TotalMilliseconds/300,plan=0;
                    clock.Restart();
                    for(int i=0;i<300;i++){plan+=rig.Step(rig.View(c[1],i/72f));Finish();}
                    double moving=clock.Elapsed.TotalMilliseconds/300;
                    log.WriteLine(FormattableString.Invariant($"{c[1]},{RigSplats},{round},{selected},{still:F3},{moving:F3},{plan/300:F3}"));
                    rig.Settle(rig.View(c[1],0),row);
                }
                UnityEngine.Object.DestroyImmediate(pixel);
            }
            Debug.Log("RIGS quality speed passed");
        }
    }
}
