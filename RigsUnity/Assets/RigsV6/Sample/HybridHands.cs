using System;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.XR.Hands;
using UnityEngine.XR.OpenXR;
using UnityEngine.XR.OpenXR.Features;
#if UNITY_EDITOR
using UnityEditor;
using UnityEditor.XR.OpenXR.Features;
#endif

namespace RigsV6
{
#if UNITY_EDITOR
    [OpenXRFeature(UiName="RIGS hybrid hands",BuildTargetGroups=new[]{BuildTargetGroup.Android},
        Company="RIGS",Desc="Optional independent Touch and bare hand input",
        OpenxrExtensionStrings=Extension,Version="1.0.0",FeatureId="rigs.haus.hybrid")]
#endif
    public sealed partial class HybridHands : OpenXRFeature
    {
        const string Extension="XR_META_simultaneous_hands_and_controllers";
        [StructLayout(LayoutKind.Sequential)]
        struct ResumeInfo { public int type; public IntPtr next; }
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        delegate int Lookup(ulong instance,[MarshalAs(UnmanagedType.LPStr)] string name,out IntPtr address);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        delegate int Resume(ulong session,ref ResumeInfo info);
        Resume resume;
        static bool running,simultaneous;
        static readonly ulong[] paths=new ulong[2],lastProfile=new ulong[2];
        static readonly bool[] touch=new bool[2];
        static readonly int[] samples={-1,-1};
        static readonly System.Collections.Generic.List<XRHandSubsystem> subsystems=new();
        static XRHandSubsystem tracker;
        static int nextSearch;
        static readonly float[] nextLog=new float[2];
        static readonly State[] states=new State[2];
        internal struct State {
            public bool active,index,menu,grip;
            public Vector2 stick;
            public float lift;
            public Vector3 position,grab;
            public Quaternion rotation;
        }
        protected override bool OnInstanceCreate(ulong instance){
            resume=null;
            if(OpenXRRuntime.IsExtensionEnabled(Extension)&&xrGetInstanceProcAddr!=IntPtr.Zero){
                var lookup=Marshal.GetDelegateForFunctionPointer<Lookup>(xrGetInstanceProcAddr);
                if(lookup(instance,"xrResumeSimultaneousHandsAndControllersTrackingMETA",out var ptr)>=0&&ptr!=IntPtr.Zero)
                    resume=Marshal.GetDelegateForFunctionPointer<Resume>(ptr);
            }
            return true;
        }
        protected override void OnSessionBegin(ulong session){
            running=true;ResetGestures();nextSearch=0;
            paths[0]=StringToPath("/user/hand/left");paths[1]=StringToPath("/user/hand/right");
            for(int i=0;i<2;i++){lastProfile[i]=ulong.MaxValue;touch[i]=false;samples[i]=-1;states[i]=default;}
            var info=new ResumeInfo{type=(int)UnityEngine.XR.OpenXR.NativeTypes.XrStructureType.SimultaneousHandsAndControllersTrackingResumeInfoMETA};
            simultaneous=resume!=null&&resume(session,ref info)>=0;
            Debug.Log($"RIGS Hands session simultaneous={simultaneous} aim={OpenXRRuntime.IsExtensionEnabled("XR_FB_hand_tracking_aim")}");
        }
        protected override void OnSessionEnd(ulong session){running=simultaneous=false;}
        protected override void OnInstanceDestroy(ulong instance){running=simultaneous=false;resume=null;}

        // The optional hand provider lives outside the portable source tree.
        // Without it these partial calls disappear and Touch input remains available.
        static partial void ResetGestures();
        static partial void SampleGestures(int side,ref State state);
        internal static State Read(int side){
            State state=default;
            SampleGestures(side,ref state);
            return state;
        }
    }
}
