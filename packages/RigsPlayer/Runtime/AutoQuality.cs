using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR;

namespace RigsV6
{
    // Holds the display rate for animated clips and spatial scans. The splat count of a movie glides between steps,
    // because every prefix of a segment is usable. A scan fades to its next step. Eye resolution changes in steps.
    // RigsScene.Quality limits how far it goes up.
    internal sealed class AutoQuality
    {
        internal readonly struct Step{
            public readonly float scale;public readonly int splats;
            public Step(float s,int n){scale=s;splats=n;}
        }
        internal const int MaxSplats=120000;
        // Time after a change of resolution that says nothing about the new level. On Quest 2 the change itself
        // stalls for up to 0.3 s, spread over six frames.
        const double Settle=.6;
        internal static readonly Step[] Movie={new Step(.42f,40000),new Step(.46f,45000),new Step(.46f,52000),new Step(.52f,52000),new Step(.52f,62500),
            new Step(.52f,72000),new Step(.58f,72000),new Step(.58f,84000),new Step(.64f,84000),new Step(.64f,100000),new Step(.7f,100000),new Step(.7f,MaxSplats)};
        internal static readonly Step[] Tree={new Step(.52f,50000),new Step(.6f,50000),new Step(.7f,50000),new Step(.8f,50000),new Step(.9f,50000),new Step(1f,50000)};
        // Spatial scans. 62,500 is the least a scan needs to fade between its levels.
        internal static readonly Step[] Headset={new Step(.42f,62500),new Step(.46f,62500),new Step(.52f,62500),new Step(.52f,75000),
            new Step(.52f,87500),new Step(.6f,87500),new Step(.6f,100000),new Step(.7f,100000)};
        internal static readonly Step[] FastHeadset={new Step(.42f,62500),new Step(.46f,62500),new Step(.52f,62500),new Step(.6f,75000),
            new Step(.7f,75000),new Step(.7f,100000),new Step(.7f,125000),new Step(.85f,125000),new Step(.85f,150000),new Step(1f,150000)};
        internal static readonly Step[] Desktop={new Step(1f,62500),new Step(1f,100000),new Step(1f,150000),new Step(1f,200000),new Step(1f,300000),new Step(1f,400000)};
        internal static Step[] Scan(RigsDevice.Kind kind,int most,bool scale,int fixedSplats,out int start){
            var table=kind==RigsDevice.Kind.Desktop?Desktop:kind==RigsDevice.Kind.FastHeadset?FastHeadset:Headset;
            var fit=new List<Step>();
            foreach(var s in table)fit.Add(new Step(s.scale,Math.Min(s.splats,most)));
            return Trim(fit.ToArray(),kind==RigsDevice.Kind.Headset?2:3,fixedSplats==0,scale,fixedSplats,out start);
        }
        readonly Step[] steps;
        // The highest step that the quality slider allows.
        internal int Top=>Mathf.RoundToInt(RigsScene.Quality*(steps.Length-1));
        internal int Level{get;private set;}
        internal float Splats{get;private set;}
        internal Step Current=>steps[Level];
        // Decision state, in seconds of caller time.
        int ceiling=int.MaxValue,good;
        double retry,raised=-100;
        float wait=16;
        bool proving;
        int strikes;
        // Highest scale to try without GPU timing. Every change of resolution stalls a headset for a moment, and a try
        // that fails costs two.
        internal float BlindScale=float.MaxValue;
        // Leaves out what the settings hold fixed. A table with one step needs no controller.
        internal static Step[] Build(bool movie,bool splats,bool scale,int fixedSplats,out int start){
            var table=movie?Movie:Tree;
            return Trim(table,movie?4:3,splats,scale,fixedSplats,out start);
        }
        static Step[] Trim(Step[] table,int first,bool splats,bool scale,int fixedSplats,out int start){
            start=0;
            var steps=new List<Step>();
            for(int i=0;i<table.Length;i++){
                var s=new Step(scale?table[i].scale:1,splats?table[i].splats:fixedSplats);
                if(steps.Count==0||s.scale!=steps[steps.Count-1].scale||s.splats!=steps[steps.Count-1].splats)steps.Add(s);
                if(i==first)start=steps.Count-1;
            }
            return steps.ToArray();
        }
        internal AutoQuality(Step[] table,int start){steps=table;start=Math.Min(start,Top);Level=start;Splats=steps[start].splats;}
        // Share of GPU time that follows pixels or splats. Only used to predict neighbouring steps.
        float Cost(int i)=>.4f*steps[i].scale*steps[i].scale/.27f+.6f*steps[i].splats/62500f;
        float Predict(float ms,int i)=>Scaled(ms,Level,i);
        // One measured window. Pass ms=0 when the runtime has no GPU timing. Returns true on a change.
        internal bool Decide(double now,float fps,float ms,float hz){
            float frame=1000f/hz;
            bool slow=fps<.965f*hz;
            // A stall with an idle GPU is not caused by rendering cost.
            // Without GPU timing one slow window may be a single stall. It takes a clear miss, two slow windows
            // within two seconds, or a level that was raised a moment ago.
            strikes=slow?strikes+3:Math.Max(0,strikes-1);
            bool stress=ms>0?ms>.9f*frame||slow&&ms>.72f*frame:slow&&(proving||strikes>=4||fps<.85f*hz);
            // After a step down the next slow window counts at once.
            if(stress)strikes=1;
            if(stress){
                good=0;
                if(Level==0)return false;
                int old=Level;Level--;
                while(Level>0&&ms>0&&Scaled(ms,old,Level)>.85f*frame)Level--;
                ceiling=old;retry=now+wait;wait=Math.Min(120,wait*2);
                proving=false;
                return true;
            }
            if(proving&&now-raised>20){proving=false;wait=16;}
            if(Level>=Top||slow||ms<=0&&steps[Level+1].scale>BlindScale){good=0;return false;}
            if(Level+1>=ceiling){
                // Retry early when the view became much cheaper.
                if(now<retry&&!(ms>0&&Predict(ms,Level+1)<.65f*frame)){good=0;return false;}
                ceiling=int.MaxValue;
            }
            if(ms>0&&Predict(ms,Level+1)>.83f*frame){good=0;return false;}
            // A blind step in resolution has to be worth its stall.
            if(++good<(ms>0?3:steps[Level+1].scale!=steps[Level].scale?24:8))return false;
            good=0;Level++;raised=now;proving=true;
            return true;
        }
        float Scaled(float ms,int from,int to)=>ms*Cost(to)/Cost(from);
        // Follows the slider down at once. Going up is left to the measurements.
        internal bool Limit(){
            if(Level<=Top)return false;
            Level=Top;good=0;proving=false;strikes=0;return true;
        }
        internal void Glide(){
            int target=steps[Level].splats;
            Splats=Mathf.MoveTowards(Splats,target,Splats*(target<Splats?.012f:.004f));
        }

        RigsPlayer player;
        bool scaled,foveated;
        float originalFoveation;
        static readonly FrameTiming[] timing=new FrameTiming[1];
        readonly List<XRDisplaySubsystem> displays=new List<XRDisplaySubsystem>();
        XRDisplaySubsystem display;
        int passes,frames,late,valid;
        double previous,start,gpuTime,opened,settled;
        internal AutoQuality(RigsPlayer p,Step[] table,int start,bool scale):this(table,start){
            player=p;scaled=scale;opened=Time.realtimeSinceStartupAsDouble;
            if(Pages!=null)BlindScale=table[Math.Min(start,table.Length-1)].scale;
            Apply();Reset(opened);
        }
        SpatialCache Pages=>player.gpu.clip.spatial;
        void Apply(){
            if(scaled)PipelineScale.Claim(player,Current.scale);
            if(Pages==null)return;
            Splats=Current.splats;
            if(Pages.FixedBudget==0)Pages.Ceiling=Current.splats;
        }
        internal void Dispose(){
            if(foveated&&display!=null&&display.running)display.foveatedRenderingLevel=originalFoveation;
            foveated=false;
        }
        // Rate to hold on a monitor: its own, or a lower limit that the app has set.
        static float Screen(){
            float rate=(float)UnityEngine.Screen.currentResolution.refreshRateRatio.value;
            if(!(rate>=30&&rate<1000))rate=60;
            if(QualitySettings.vSyncCount>0)return rate/QualitySettings.vSyncCount;
            return Application.targetFrameRate>0?Mathf.Min(rate,Application.targetFrameRate):rate;
        }
        void Reset(double now){previous=start=now;frames=late=valid=0;gpuTime=0;}
        internal void Update(){
            if(Limit())Apply();
            if(Pages==null)Glide();
            else if(Pages.FixedBudget==0)Pages.Ceiling=Current.splats;
            if(player.gpu.clip.animated!=null)player.gpu.clip.animated.Visible=(int)Splats;
            double now=Time.realtimeSinceStartupAsDouble;
            var gpu=player.gpu;
            // Ignore pauses, an unworn headset and frames that did not draw the clip.
            if(!gpu.SinglePass&&Application.isMobilePlatform||passes==gpu.Passes||now-previous>.2){passes=gpu.Passes;Reset(now);return;}
            passes=gpu.Passes;
            // A new eye resolution costs a few frames by itself. So does a clip that opens elsewhere in the scene.
            if(now<settled||RigsScene.Busy(now)){Reset(now);return;}
            if(display==null||!display.running){
                SubsystemManager.GetSubsystems(displays);
                display=displays.Find(x=>x.running);
                // Scans have most of their detail in the middle of the view.
                if(display!=null&&scaled&&Pages!=null){originalFoveation=display.foveatedRenderingLevel;display.foveatedRenderingLevel=1;foveated=true;}
            }
            float hz=display!=null||Application.isMobilePlatform?72:Screen();
            if(display!=null&&display.TryGetDisplayRefreshRate(out float rate)&&rate>30)hz=rate;
            double dt=now-previous;previous=now;frames++;
            if(dt>1.5/hz)late++;
            if(display!=null){if(display.TryGetAppGPUTimeLastFrame(out float t)&&t>0&&t<.1f){gpuTime+=t*1000;valid++;}}
            else if(FrameTimingManager.IsFeatureEnabled()){
                FrameTimingManager.CaptureFrameTimings();
                if(FrameTimingManager.GetLatestTimings(1,timing)>0&&timing[0].gpuFrameTime>0&&timing[0].gpuFrameTime<100){gpuTime+=timing[0].gpuFrameTime;valid++;}
            }
            // Missed frames take splats away within a few refreshes. Whether a whole step has to go is decided below.
            if(Pages!=null&&late>=2&&now-opened>1.5)Pages.ReportGpuPressure();
            if(frames<36&&!(frames>=12&&late>=5))return;
            float fps=(float)(frames/(now-start)),ms=valid>0?(float)(gpuTime/valid):0;
            if(Pages!=null&&now-opened>1.5&&(ms>878/hz||fps<.975f*hz))Pages.ReportGpuPressure();
            // Opening a scan or arriving somewhere new costs processor time that fewer splats would not save.
            if(Pages!=null&&(now-opened<3||Pages.Missing>100)){Reset(now);return;}
            bool changed=Decide(now,fps,ms,hz);
            if(changed){Apply();if(scaled)settled=now+Settle;}
#if RIGS_DEBUG
            if(changed||++quiet>=8){
                quiet=0;
                Debug.Log($"RIGS auto level={Level} scale={Current.scale:F2} splats={(int)Splats} target={Current.splats} fps={fps:F1} gpu={ms:F2} hz={hz:F0}");
            }
#endif
            Reset(now);
        }
#if RIGS_DEBUG
        int quiet;
#endif
    }
}
