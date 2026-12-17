using UnityEngine;
namespace RigsV6.Editor
{
    public static partial class Checks
    {
        public static void CheckGrab(){
            var obj=new GameObject("Gesture test");
            try{
                var g=new SceneGrab();var t=obj.transform;
                var pivot=new Vector3(.3f,1.3f,-.2f);
                var offset=Vector3.right*.25f;
                var shift=new Vector3(-.2f,.25f,.6f);
                var start=t.position=new Vector3(-2,1.8f,3.8f);
                var rot=t.rotation=Quaternion.Euler(0,21,0);
                t.localScale=Vector3.one*3;
                g.Begin(t,pivot-offset,pivot+offset,1);
                foreach(float scale in new[]{.02f,.25f,1f,2f,15f})foreach(int yaw in new[]{-135,-30,0,45,150}){
                    var turn=Quaternion.Euler(0,yaw,0);
                    var arm=turn*(offset*scale);
                    float v=g.Apply(t,pivot+shift-arm,pivot+shift+arm);
                    float k=Mathf.Clamp(scale,.1f,10f);
                    if(Mathf.Abs(v-k)>.0001f||Vector3.Distance(t.position,pivot+shift+turn*(start-pivot)*k)>.001f||
                        Vector3.Distance(t.localScale,Vector3.one*(3*k))>.001f||Vector3.Distance(t.forward,turn*rot*Vector3.forward)>.001f)
                        throw new System.Exception("Gesture mismatch "+yaw+" at "+scale);
                }
                g.Apply(t,pivot-offset,pivot+offset);
                if(Vector3.Distance(t.position,start)>.0001f)throw new System.Exception("Drift");
                Debug.Log("Haus grab verified 25 similarity transforms and return");
            }finally{Object.DestroyImmediate(obj);}
        }
    }
}
