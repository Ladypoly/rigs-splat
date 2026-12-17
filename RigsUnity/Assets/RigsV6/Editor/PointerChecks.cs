using UnityEngine;
namespace RigsV6.Editor
{
    public static partial class Checks
    {
        public static void CheckPointer(){
            void CheckPoint(float x,float y,int expected){
                int actual=HausPointer.Hit(new Vector2(x,y));
                if(actual!=expected)throw new System.Exception($"Hit {x} {y} got {actual}, wanted {expected}");
            }
            for(int i=0;i<3;i++){
                float y=126-i*90;
                foreach(float d in new[]{-39f,0,39f}){
                    CheckPoint(-130,y+d,2*i);CheckPoint(338,y+d,2*i+1);
                    CheckPoint(0,y+d,-1);
                }
                CheckPoint(338,y-42,-1);
            }
            CheckPoint(-190,-218,6);CheckPoint(190,-218,7);CheckPoint(0,-218,-1);
            CheckPoint(0,0,-1);CheckPoint(383,-218,-1);CheckPoint(-175,126,-1);
            var motion=new PerchMotion();
            Vector3 head=new Vector3(.1f,1.5f,-.2f),hand=new Vector3(.25f,1.1f,.2f);
            motion.Step(Vector2.up,Vector2.right,false,head,Quaternion.identity,.016f);
            var ray=motion.Position(hand)-motion.Position(head);
            if((motion.Yaw*(hand-head)-ray).sqrMagnitude>.000001f)throw new System.Exception("Hand drift after snap and move");
            Debug.Log("Haus pointer checked 36 hit regions and controller motion");
        }
    }
}
