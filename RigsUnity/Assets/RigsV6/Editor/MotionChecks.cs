using UnityEngine;
namespace RigsV6.Editor
{
    public static partial class Checks
    {
        public static void MotionChecks(){
            var m=new PerchMotion();
            Vector3 h=new Vector3(.3f,1.65f,-.2f);
            var zero=Vector2.zero;
            void Move(Vector2 l,Vector2 r,bool a=false)=>m.Step(l,r,a,m.Position(h),m.Yaw,.01f);
            Move(new Vector2(.1f,0),zero);
            Require((m.Position(h)-h).sqrMagnitude<1e-8f,"deadzone");
            for(int i=0;i<100;i++)Move(Vector2.up,zero);
            var eye=m.Position(h);
            Require(Mathf.Abs(eye.z-h.z-.975f)<.0001f,"forward");
            for(int i=0;i<30;i++)Move(zero,Vector2.right);
            Require((m.Position(h)-eye).sqrMagnitude<1e-8f && Mathf.Abs(m.Yaw.eulerAngles.y-30)<.001f,"snap around head");
            for(int i=0;i<100;i++)Move(zero,Vector2.up);
            Require(Mathf.Abs(m.Position(h).y-eye.y-.6f)<.0001f,"height");
            Move(zero,Vector2.left);
            Require(Quaternion.Angle(m.Yaw,Quaternion.identity)<.001f,"reverse snap");
            Move(zero,zero,true);
            Require((m.Position(h)-h).sqrMagnitude<1e-8f,"reset");
            Debug.Log("RIGS Touch motion checks passed");
        }
        public static void StreamRelease(){
            MotionChecks();
            StreamChecks();
            BuildStreamPC();
        }
    }
}
