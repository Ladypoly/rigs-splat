using System;
using System.IO;
using System.Text;
using UnityEngine;
namespace RigsV6
{
    // Test launch only. Use both actual OpenXR eyes and replay one path in scan coordinates.
    internal sealed class MotionTrial
    {
        const int Warm=360,Frames=1800;
        struct Row {
            public double ms;
            public int all;
            public int target,width,selected,original,load,evicted,entered,exited,changed,blended,missing,warm,hits,entries,ready;
        }
        readonly Row[] samples=new Row[Frames];
        readonly string name;
        internal bool Complete=>n>Warm+Frames;
        internal static void ScenePose(bool church,float t,out Vector3 eye,out Quaternion rot){
            if(!church){PathPose(t,out eye,out rot);return;}
            PerchViewer.ChurchView(out eye,out rot);
            // Follow the courtyard side of the nave, staying above ground throughout.
            float progress=.5f-.5f*Mathf.Cos(t*(Mathf.PI*2/25));
            eye+=new Vector3(12*progress,.12f*Mathf.Sin(1.35f*t),3.7f*progress+1.6f*Mathf.Sin(.84f*t));
            float yaw=27*Mathf.Sin(t*1.22f)-38*progress;
            if(t>=8&&t<12)yaw+=60;
            if(t>=16&&t<20)yaw-=90;
            rot=Quaternion.Euler(-15.5f+7*Mathf.Sin(t*1.75f),15+yaw,0);
        }
        int n;
        internal bool Hold; // keep the first pose while other clips still open
        internal int Extra; // splats of the whole list, when several players share one
        double previous;
        public MotionTrial(string id){name=id;}
        public Matrix4x4 Pose(RigsGpu gpu,Matrix4x4 left,Matrix4x4 right,int width,Matrix4x4 normal){
            if(n>Warm+Frames)return normal;
            if(Hold)n=0;
            double now=Time.realtimeSinceStartupAsDouble;
            if(n==Warm)Debug.Log("Haus route begin "+name);
            if(n>Warm){
                var p=gpu.clip.spatial;
                samples[n-Warm-1]=new Row{ms=1000*(now-previous),all=Extra,target=p.TierBudget,width=width,selected=p.Selected,original=p.Original,load=p.Loads,
                    evicted=p.Evictions,entered=p.Entered,exited=p.Exited,changed=p.Switches,blended=p.Blends,missing=p.Missing,warm=p.OffscreenLoads,hits=p.PrefetchHits,entries=p.DetailEntries,ready=p.ReadyEntries};
            }
            previous=now;
            if(n==Warm+Frames){
                n++;
                var s=new StringBuilder("frame,ms,width,selected,original,loads,evictions,entered,exited,switches,blends,missing,target,offscreen,hits,detailEntries,readyEntries,all\n");
                for(int i=0;i<Frames;i++){
                    var r=samples[i];
                    s.AppendLine(FormattableString.Invariant($"{i},{r.ms:F4},{r.width},{r.selected},{r.original},{r.load},{r.evicted},{r.entered},{r.exited},{r.changed},{r.blended},{r.missing},{r.target},{r.warm},{r.hits},{r.entries},{r.ready},{r.all}"));
                }
                File.WriteAllText(Path.Combine(Application.persistentDataPath,name+".csv"),s.ToString());
                Debug.Log("Haus route complete "+name);
                return normal;
            }
            float t=Mathf.Max(0,n++-Warm)/72f;
            var head=left.inverse;
            head.SetColumn(3,(head.GetColumn(3)+right.inverse.GetColumn(3))*.5f);
            if(name.StartsWith("ab"))return head*QuestComparison.Camera(gpu.clip,name,t);
            ScenePose(name.Contains("Church"),t,out var eye,out var rot);
            var view=Matrix4x4.TRS(eye,rot,new Vector3(1,1,-1)).inverse;
            return head*view*Matrix4x4.Scale(new Vector3(1,-1,1));
        }
        internal static void PathPose(float t,out Vector3 eye,out Quaternion rot){
            PerchViewer.HouseView(0,out var start,out rot);
            eye=start+rot*new Vector3(1.05f*Mathf.Sin(t*.84f),.19f*Mathf.Sin(t*1.35f),.74f*(1-Mathf.Cos(t*.83f)));
            float yaw=27*Mathf.Sin(t*1.22f)+14*Mathf.Sin(t*.54f);
            if(t>=8&&t<12)yaw+=60;
            if(t>=16&&t<20)yaw-=90;
            rot*=Quaternion.Euler(9*Mathf.Sin(t*1.75f),yaw,0);
        }
    }
}
