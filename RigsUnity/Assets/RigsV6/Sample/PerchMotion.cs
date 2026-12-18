using UnityEngine;

namespace RigsV6
{
    // Transform the tracking space. Never integrate the physical head movement.
    internal sealed partial class PerchMotion
    {
        public Quaternion Yaw{get;private set;}=Quaternion.identity;
        Vector3 offset;
        bool latched,held,moved,raised;
        public Vector3 Position(Vector3 head)=>offset+Yaw*head;
        public void Reset(){offset=Vector3.zero;Yaw=Quaternion.identity;latched=true;}
        internal static float TouchHeight(ref Vector2 move,bool modifier){
            if(!modifier)return 0;
            float value=move.y;move.y=0;
            return Mathf.Sign(value)*Mathf.Clamp01((Mathf.Abs(value)-.24f)/.76f);
        }
        public bool Step(Vector2 left,Vector2 right,bool reset,Vector3 eye,Quaternion gaze,float dt,float leftLift=0){
            bool rising=reset&&!held;held=reset;
            if(rising){offset=Vector3.zero;Yaw=Quaternion.identity;latched=true;return true;}
            if(reset)return false;
            if(Mathf.Abs(right.x)<.35f)latched=false;
            if(Mathf.Abs(right.x)>.7f && Mathf.Abs(right.x)>Mathf.Abs(right.y) && !latched){
                float angle=30*Mathf.Sign(right.x);
                var snap=Quaternion.AngleAxis(angle,Vector3.up);
                offset=eye+snap*(offset-eye);
                Yaw=snap*Yaw;latched=true;
                Debug.Log("RIGS Touch turn "+angle);
            }
            dt=Mathf.Clamp(dt,0,.05f);
            float strength=Mathf.Clamp01((left.magnitude-.18f)/.82f);
            var f=Vector3.ProjectOnPlane(gaze*Vector3.forward,Vector3.up).normalized;
            var dir=left.normalized;
            offset+=(dir.y*f+dir.x*Vector3.Cross(Vector3.up,f))*(strength*.975f*dt);
            float lift=Mathf.Abs(right.x)<.35f?Mathf.Sign(right.y)*Mathf.Clamp01((Mathf.Abs(right.y)-.24f)/.76f):0;
            lift=Mathf.Clamp(lift+leftLift,-1,1);
            offset+=Vector3.up*(lift*.6f*dt);
            if(!moved&&strength>0){Debug.Log("RIGS Touch translation");moved=true;}
            if(!raised&&lift!=0){Debug.Log("RIGS Touch elevation");raised=true;}
            return false;
        }
    }
}
