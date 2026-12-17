using UnityEngine;
using UnityEngine.XR;

namespace RigsV6
{
    // One upright similarity transform, evaluated from the original grab to avoid drift.
    internal sealed class SceneGrab
    {
        bool held,blocked;
        Vector3 midpoint,axis,origin,size;
        Quaternion orientation;
        float startScale;
        public void Cancel(){if(held)blocked=true;held=false;}
        static bool Grip(XRNode node,out Vector3 position,out float pressure){
            var optical=HybridHands.Read(node==XRNode.LeftHand?0:1);
            if(optical.active){position=optical.grab;pressure=optical.grip?1:0;return true;}
            var d=InputDevices.GetDeviceAtXRNode(node);
            bool valid=d.TryGetFeatureValue(CommonUsages.devicePosition,out position);
            if(!d.TryGetFeatureValue(CommonUsages.grip,out pressure)&&d.TryGetFeatureValue(CommonUsages.gripButton,out var down))pressure=down?1:0;
#if ENABLE_INPUT_SYSTEM
            var hand=node==XRNode.LeftHand?UnityEngine.InputSystem.XR.XRController.leftHand:UnityEngine.InputSystem.XR.XRController.rightHand;
            if(hand!=null){
                var grip=hand.TryGetChildControl<UnityEngine.InputSystem.Controls.AxisControl>("grip");
                if(grip!=null)pressure=Mathf.Max(pressure,grip.ReadValue());
                if(!valid&&hand.isTracked.isPressed){position=hand.devicePosition.ReadValue();valid=true;}
            }
#endif
            return valid&&(!d.TryGetFeatureValue(CommonUsages.isTracked,out var tracked)||tracked);
        }
        public void Update(PerchViewer owner,HausMenu menu){
            bool left=Grip(XRNode.LeftHand,out var l,out var lg);
            bool right=Grip(XRNode.RightHand,out var r,out var rg);
            if(!left||!right){Cancel();return;}
            if(Mathf.Min(lg,rg)<.32f){
                if(held)Debug.Log($"Haus grip release scale={menu.Scale:F3}");
                held=blocked=false;return;
            }
            if(blocked||!held&&Mathf.Min(lg,rg)<.65f)return;
            l=owner.HandRay(l,Quaternion.identity).origin;
            r=owner.HandRay(r,Quaternion.identity).origin;
            if((r-l).sqrMagnitude<.0081f||Vector3.ProjectOnPlane(r-l,Vector3.up).sqrMagnitude<.0036f){
                Cancel();return;
            }
            Transform t=owner.player.transform;
            if(!held){
                Begin(t,l,r,menu.Scale);
                Debug.Log($"Haus grip begin scale={menu.Scale:F3}");
            }
            menu.GrabScale(Apply(t,l,r));
        }
        internal void Begin(Transform t,Vector3 l,Vector3 r,float baseline){
            midpoint=(l+r)*.5f;axis=r-l;origin=t.position;orientation=t.rotation;
            size=t.localScale;startScale=baseline;held=true;
        }
        internal float Apply(Transform t,Vector3 l,Vector3 r){
            var span=r-l;
            float scale=Mathf.Clamp(startScale*span.magnitude/axis.magnitude,.1f,10f);
            float ratio=scale/startScale;
            float angle=Vector3.SignedAngle(Vector3.ProjectOnPlane(axis,Vector3.up),Vector3.ProjectOnPlane(span,Vector3.up),Vector3.up);
            var turn=Quaternion.AngleAxis(angle,Vector3.up);
            t.SetPositionAndRotation((l+r)*.5f+turn*((origin-midpoint)*ratio),turn*orientation);
            t.localScale=size*ratio;
            return scale;
        }
    }
}
