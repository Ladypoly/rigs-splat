using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.XR;

namespace RigsV6
{
    // Resolution for the benchmark modes and the fixed quality levels. The package controls the regular scenes.
    // One decision for both eyes. Keep the 50k test geometry budget constant.
    internal sealed class HausResolution : IDisposable
    {
        readonly RigsTestHarness player;
        readonly UniversalRenderPipelineAsset pipeline;
        readonly List<XRDisplaySubsystem> displays=new List<XRDisplaySubsystem>();
        XRDisplaySubsystem display;
        readonly float originalScale;
        float originalFoveation;
        readonly float[] scales={.32f,.35f,.38f,.4f,.42f,.44f,.46f,.48f,.5f,.52f,.55f,.58f,.6f};
        int level=4,passes,frames,good,hold,slow;
        double previous,start,phaseTime,gpuTime;
        int valid;
        bool adaptive,paired,pressed;
        public HausResolution(RigsTestHarness p,bool auto,bool compare){
            player=p;paired=compare;
            pipeline=GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            originalScale=pipeline?pipeline.renderScale:1;
            Switch(auto);
        }
        void Switch(bool enable){
            adaptive=enable;
            level=(player.HighResolution||player.Residency)&&enable?9:4;good=0;hold=2;phaseTime=0;
            if(pipeline){
                float scale=player.Fidelity==2?.90f:player.Fidelity==1?.70f:scales[level];
#if UNITY_STANDALONE_WIN
                if(player.Residency&&!XRSettings.isDeviceActive)scale=1f;
#endif
                pipeline.renderScale=scale;
            }
            if(!enable)player.gpu.SetMotion(false);
            player.gpu.Focus(enable);
            if(display!=null&&display.running)display.foveatedRenderingLevel=Foveation;
            Reset(Time.realtimeSinceStartupAsDouble);
            Debug.Log("Haus mode "+(enable?"adaptive":"walk"));
        }
        float Foveation=>!adaptive||player.Fidelity==2?0f:player.Fidelity==1?.35f:1f;
        void Reset(double now){
            previous=start=now;
            frames=valid=slow=0;gpuTime=0;
        }
        public void Update(){
            var gpu=player.gpu;
            double now=Time.realtimeSinceStartupAsDouble;
            if(!gpu.SinglePass||passes==gpu.Passes||now-previous>.2){
                passes=gpu.Passes;
                Reset(now);return;
            }
            passes=gpu.Passes;
            if(display==null||!display.running){
                SubsystemManager.GetSubsystems(displays);
                display=displays.Find(x=>x.running);
                if(display!=null){
                    originalFoveation=display.foveatedRenderingLevel;
                    display.foveatedRenderingLevel=Foveation;
                }
            }
            var hand=InputDevices.GetDeviceAtXRNode(XRNode.LeftHand);
            hand.TryGetFeatureValue(UnityEngine.XR.CommonUsages.primaryButton,out bool xButton);
#if ENABLE_INPUT_SYSTEM
            xButton|=UnityEngine.InputSystem.XR.XRController.leftHand?.TryGetChildControl<UnityEngine.InputSystem.Controls.ButtonControl>("primaryButton")?.isPressed??false;
#endif
            if(!player.Residency&&xButton&&!pressed&&!player.MenuOpen){paired=false;Switch(!adaptive);}
            pressed=xButton;
            double dt=now-previous;
            previous=now;phaseTime+=dt;
            if(paired&&phaseTime>=36){
                if(!adaptive){Switch(true);return;}
                Debug.Log("Haus paired complete");paired=false;
            }
            if(dt>.0208)slow++;
            if(display!=null&&display.TryGetAppGPUTimeLastFrame(out float t)&&t>0&&t<.1f){
                gpuTime+=t*1000;valid++;
            }
            ++frames;
            // Catch sustained misses in a few refreshes, keep long windows for upgrades.
            if(frames<36&&!(gpu.Motion&&frames>=6&&slow>=2&&phaseTime>1.5))return;
            double fps=frames/(now-start),ms=valid>0?gpuTime/valid:0;
            var cache=gpu.clip.spatial;
            Debug.Log($"RIGS pace {(adaptive?"adaptive":"walk")} t={phaseTime:F2} width={gpu.EyeWidth} scale={pipeline.renderScale:F2} fps={fps:F2} slow={slow} gpu={ms:F2} ffr={gpu.FoveationSupported} budget={player.visibleBudget} original={cache.Original} missing={cache.Missing} count={cache.Selected}");
            if(adaptive&&!player.Residency){
                int next=level;
                bool stress=fps<70.2||ms>11.4||gpu.Motion&&slow>=2;
                bool room=fps>71.35&&(valid==0||ms<9.3)&&cache.Missing<10;
                if(hold>0)hold--;
                if(stress&&phaseTime>1.5){
                    good=0;
                    if(hold==0||fps<65)next-=fps<66||ms>13?2:1;
                }else if(hold==0&&room){
                    if(++good>=(valid==0?7:4)){next++;good=0;}
                }else good=0;
                next=Mathf.Clamp(next,0,player.HighResolution?scales.Length-1:valid==0?7:9);
                if(gpu.Motion&&!player.HighResolution)next=Mathf.Clamp(next,0,6);
                if(level!=next&&pipeline){
                    hold=next>level?1:4;
                    level=next;
                    pipeline.renderScale=scales[level];
                }
            }
            Reset(now);
        }
        public void Dispose(){
            if(pipeline)pipeline.renderScale=originalScale;
            if(display!=null&&display.running)display.foveatedRenderingLevel=originalFoveation;
        }
    }
}
