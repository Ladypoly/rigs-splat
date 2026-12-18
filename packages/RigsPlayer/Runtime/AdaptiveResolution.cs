using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR;

namespace RigsV6
{
    // Pace control for spatial scans. One resolution and full foveation for both eyes,
    // and fewer splats for a moment when the headset misses frames.
    internal sealed class AdaptiveResolution : IDisposable
    {
        internal const float Scale=.52f; // 750 x 824 per eye on Quest 2
        readonly RigsPlayer player;
        readonly bool scale;
        readonly List<XRDisplaySubsystem> displays=new List<XRDisplaySubsystem>();
        XRDisplaySubsystem display;
        float originalFoveation;
        int passes,frames,slow,valid;
        double previous,start,phase,gpuTime;
        internal AdaptiveResolution(RigsPlayer p,bool manageScale){
            player=p;scale=manageScale;
            if(scale)PipelineScale.Claim(player,Scale);
            Reset(Time.realtimeSinceStartupAsDouble);
        }
        void Reset(double now){previous=start=now;frames=valid=slow=0;gpuTime=0;}
        internal void Update(){
            var gpu=player.gpu;
            double now=Time.realtimeSinceStartupAsDouble;
            // Ignore pauses, an unworn headset and frames that did not draw the scan.
            if(!gpu.SinglePass||passes==gpu.Passes||now-previous>.2){passes=gpu.Passes;Reset(now);return;}
            passes=gpu.Passes;
            if(display==null||!display.running){
                SubsystemManager.GetSubsystems(displays);
                display=displays.Find(x=>x.running);
                if(display!=null&&scale){originalFoveation=display.foveatedRenderingLevel;display.foveatedRenderingLevel=1;}
            }
            float hz=72;
            if(display!=null&&display.TryGetDisplayRefreshRate(out float rate)&&rate>30)hz=rate;
            double dt=now-previous;
            previous=now;phase+=dt;frames++;
            if(dt>1.5/hz)slow++;
            if(display!=null&&display.TryGetAppGPUTimeLastFrame(out float t)&&t>0&&t<.1f){gpuTime+=t*1000;valid++;}
            // Catch sustained misses within a few refreshes.
            if(frames<36&&!(frames>=6&&slow>=2&&phase>1.5))return;
            double fps=frames/(now-start),ms=valid>0?gpuTime/valid:0;
            var pages=gpu.clip.spatial;
            if(ms>878/hz||slow>=2||fps<.975*hz)pages.ReportGpuPressure();
#if RIGS_DEBUG
            Debug.Log($"RIGS pace adaptive t={phase:F2} width={gpu.EyeWidth} scale={(scale?Scale:1):F2} fps={fps:F2} slow={slow} gpu={ms:F2} ffr={gpu.FoveationSupported} budget={player.Limit} original={pages.Original} missing={pages.Missing} count={pages.Selected}");
#endif
            Reset(now);
        }
        public void Dispose(){
            if(!scale)return;
            PipelineScale.Release(player);
            if(display!=null&&display.running)display.foveatedRenderingLevel=originalFoveation;
        }
    }
}
