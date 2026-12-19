using System.Collections.Generic;
using System.IO;
using UnityEngine;
namespace RigsV6
{
    // Test launch only. "--es props 12" puts that many objects into the Church route, the same ones as Checks.SceneSpeed.
    // They come from the folder "props" beside the scans. "--es budget 50000" sets the shared budget.
    // "--es heads 4" puts that many lioness heads in a ring around the start of the route instead, facing inwards.
    // Without a route ("hausTest" not given) the ring is around the place where Church opens, and the viewer moves freely.
    internal sealed class SceneTrial : MonoBehaviour
    {
        static readonly string[] Files={"lioness.rigs","sh3.rigs","ring-sh3.rigs"};
        readonly List<RigsPlayer> props=new List<RigsPlayer>();
        readonly List<Matrix4x4> places=new List<Matrix4x4>();
        RigsTestHarness harness;
        MotionTrial trial;
        Matrix4x4 world=Matrix4x4.identity;
        bool started;
        internal static void Attach(RigsTestHarness harness,MotionTrial trial){
            bool ring=int.TryParse(HausCompare.Mode("heads"),out int count)&&count>0;
            if(!ring&&(!int.TryParse(HausCompare.Mode("props"),out count)||count<1))return;
            if(int.TryParse(HausCompare.Mode("budget"),out int budget))RigsScene.Budget=budget;
            var old=harness.GetComponent<SceneTrial>();
            if(old)DestroyImmediate(old);
            var t=harness.gameObject.AddComponent<SceneTrial>();
            t.harness=harness;t.trial=trial;
            if(trial!=null)trial.Hold=true;
            harness.Viewer.PoseOverride=t.World;
            // Where ChunkFlow starts its walk, in metres. The scan is 0.24 of its own size.
            Vector3 eye;Quaternion turn;
            if(trial!=null)MotionTrial.ScenePose(true,5.4f,out eye,out turn);else PerchViewer.ChurchView(out eye,out turn);
            eye*=.24f;
            var flat=Quaternion.Euler(0,turn.eulerAngles.y,0);
            for(int i=0;i<count;i++){
                float ahead=1.2f+.45f*(i%12),side=(i%2==0?-1:1)*(.5f+.16f*(i%12));
                if(ring){
                    // 1.6 m away, a little below the eyes, about 1.2 m across.
                    float angle=360f*i/count+45;
                    var away=Quaternion.Euler(0,angle,0);
                    t.places.Add(Matrix4x4.TRS(eye+flat*(away*new Vector3(0,-.1f,1.6f)),flat*Quaternion.Euler(0,angle+180,0),Vector3.one*.1f));
                }
                else t.places.Add(Matrix4x4.TRS(eye+flat*new Vector3(side,-.25f+.1f*(i%4),ahead),Quaternion.Euler(0,40*i,0),Vector3.one*.06f));
                var p=new GameObject("Prop "+i).AddComponent<RigsPlayer>();
                int k=i;
                p.PoseOverride=(gpu,left,right,width,normal)=>t.world*RigsGpu.Model(gpu.clip,t.places[k]);
                p.Failed+=e=>Debug.Log("RIGS prop failed "+e);
                t.props.Add(p);
                p.Load(Path.Combine(SceneLibrary.Folder,"props",Files[ring?0:i%3]));
            }
        }
        Matrix4x4 World(RigsGpu gpu,Matrix4x4 left,Matrix4x4 right,int width,Matrix4x4 normal){
            var m=trial!=null?trial.Pose(gpu,left,right,width,normal):normal;
            // From scan units, with y down, to metres with y up.
            world=m*Matrix4x4.Scale(new Vector3(1/.24f,-1/.24f,1/.24f));
            return m;
        }
        void Update(){
            var view=Camera.main?RigsScene.For(Camera.main):null;
            if(trial!=null)trial.Extra=view?.Limit??0;
            if(started)return;
            int ready=0;
            foreach(var p in props)if(p.Ready&&p.gpu.Layered)ready++;
            if(ready<props.Count||RigsScene.Current==null)return;
            started=true;
            if(trial!=null)trial.Hold=false;
            Debug.Log($"RIGS scene trial starts with {props.Count} props, {Time.realtimeSinceStartup:F1} s after launch");
        }
        void OnDestroy(){foreach(var p in props)if(p)Destroy(p.gameObject);}
    }
}
