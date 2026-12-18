using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.XR;

namespace RigsV6
{
    // Holds the display rate for animated clips. The splat count glides between steps,
    // because every prefix of a movie segment is usable. Eye resolution changes in steps.
    internal sealed class AutoQuality
    {
        internal readonly struct Step{
            public readonly float scale;public readonly int splats;
            public Step(float s,int n){scale=s;splats=n;}
        }
        internal const int MaxSplats=120000;
        internal static readonly Step[] Movie={new Step(.42f,40000),new Step(.46f,45000),new Step(.46f,52000),new Step(.52f,52000),new Step(.52f,62500),
            new Step(.52f,72000),new Step(.58f,72000),new Step(.58f,84000),new Step(.64f,84000),new Step(.64f,100000),new Step(.7f,100000),new Step(.7f,MaxSplats)};
        internal static readonly Step[] Tree={new Step(.52f,50000),new Step(.6f,50000),new Step(.7f,50000),new Step(.8f,50000),new Step(.9f,50000),new Step(1f,50000)};
        readonly Step[] steps;
        internal int Level{get;private set;}
        internal float Splats{get;private set;}
        internal Step Current=>steps[Level];
        // Decision state, in seconds of caller time.
        int ceiling=int.MaxValue,good;
        double retry,raised=-100;
        float wait=16;
        bool proving;
        internal AutoQuality(Step[] table,int start){steps=table;Level=start;Splats=steps[start].splats;}
        // Share of GPU time that follows pixels or splats. Only used to predict neighbouring steps.
        float Cost(int i)=>.4f*steps[i].scale*steps[i].scale/.27f+.6f*steps[i].splats/62500f;
        float Predict(float ms,int i)=>Scaled(ms,Level,i);
        // One measured window. Pass ms=0 when the runtime has no GPU timing. Returns true on a change.
        internal bool Decide(double now,float fps,float ms,float hz){
            float frame=1000f/hz;
            bool slow=fps<.965f*hz;
            // A stall with an idle GPU is not caused by rendering cost.
            bool stress=ms>0?ms>.9f*frame||slow&&ms>.72f*frame:slow;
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
            if(Level==steps.Length-1||slow){good=0;return false;}
            if(Level+1>=ceiling){
                // Retry early when the view became much cheaper.
                if(now<retry&&!(ms>0&&Predict(ms,Level+1)<.65f*frame)){good=0;return false;}
                ceiling=int.MaxValue;
            }
            if(ms>0&&Predict(ms,Level+1)>.83f*frame){good=0;return false;}
            if(++good<(ms>0?3:8))return false;
            good=0;Level++;raised=now;proving=true;
            return true;
        }
        float Scaled(float ms,int from,int to)=>ms*Cost(to)/Cost(from);
        internal void Glide(){
            int target=steps[Level].splats;
            Splats=Mathf.MoveTowards(Splats,target,Splats*(target<Splats?.012f:.004f));
        }

        RigsPlayer player;
        UniversalRenderPipelineAsset pipeline;
        readonly List<XRDisplaySubsystem> displays=new List<XRDisplaySubsystem>();
        XRDisplaySubsystem display;
        int passes,frames,late,valid;
        double previous,start,gpuTime;
        internal AutoQuality(RigsPlayer p,bool tree):this(tree?Tree:Movie,tree?3:4){
            player=p;
            pipeline=GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            Apply();Reset(Time.realtimeSinceStartupAsDouble);
        }
        void Apply(){if(pipeline)pipeline.renderScale=Current.scale;}
        void Reset(double now){previous=start=now;frames=late=valid=0;gpuTime=0;}
        internal void Update(){
            Glide();
            if(player.gpu.clip.mint!=null)player.gpu.clip.mint.Visible=(int)Splats;
            double now=Time.realtimeSinceStartupAsDouble;
            var gpu=player.gpu;
            // Ignore pauses, an unworn headset and frames that did not draw the clip.
            if(!gpu.SinglePass||passes==gpu.Passes||now-previous>.2){passes=gpu.Passes;Reset(now);return;}
            passes=gpu.Passes;
            if(display==null||!display.running){
                SubsystemManager.GetSubsystems(displays);
                display=displays.Find(x=>x.running);
            }
            float hz=72;
            if(display!=null&&display.TryGetDisplayRefreshRate(out float rate)&&rate>30)hz=rate;
            double dt=now-previous;previous=now;frames++;
            if(dt>1.5/hz)late++;
            if(display!=null&&display.TryGetAppGPUTimeLastFrame(out float t)&&t>0&&t<.1f){gpuTime+=t*1000;valid++;}
            if(frames<36&&!(frames>=12&&late>=5))return;
            float fps=(float)(frames/(now-start)),ms=valid>0?(float)(gpuTime/valid):0;
            bool changed=Decide(now,fps,ms,hz);
            if(changed)Apply();
            if(changed||++quiet>=8){
                quiet=0;
                Debug.Log($"RIGS auto level={Level} scale={Current.scale:F2} splats={(int)Splats} target={Current.splats} fps={fps:F1} gpu={ms:F2} hz={hz:F0}");
            }
            Reset(now);
        }
        int quiet;
    }
}
