using System.Collections;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;

namespace RigsV6
{
    // Activated only by a named test intent. The regular scene menu stays on Flow.
    internal static class QuestComparison
    {
        public static bool Match(string name,out int choice,out int quality){
            quality=0;choice=-1;
            if(name==null||!name.StartsWith("ab"))return false;
            foreach(string prefix in new[]{"abFlow","abSilk","abHigh","abUltra","abRange","abFov"}){
                if(!name.StartsWith(prefix))continue;
                string scan=name.Substring(prefix.Length);
                choice=scan=="Church"?RigsTestHarness.ChurchFlow:scan=="Haus"?RigsTestHarness.HausFlow:scan=="Lioness"?RigsTestHarness.LionessFlow:-1;
                quality=prefix=="abUltra"?2:prefix=="abHigh"?1:0;
                return choice>=0;
            }
            return false;
        }
        public static DetailPriority Detail(string name)=>name.StartsWith("abRange")?DetailPriority.Range:
            name.StartsWith("abFov")?DetailPriority.Fov:DetailPriority.Balanced;
        // Model relative to a center eye looking along +Z in the Unity scene.
        internal static Matrix4x4 Camera(RigsClip clip,string name,float t){
            var flip=Matrix4x4.Scale(new Vector3(1,1,-1));
            if(name.EndsWith("Lioness")){
                var shift=new Vector3(.075f*Mathf.Sin(1.7f*t),.05f*Mathf.Sin(.9f*t),1.05f-.16f*(1-Mathf.Cos(.88f*t)));
                var yaw=19+65*Mathf.Sin(.63f*t)+8*Mathf.Sin(t*1.6f);
                return flip*RigsGpu.Model(clip,Matrix4x4.TRS(shift,Quaternion.Euler(0,yaw,0),Vector3.one*PerchViewer.SubjectScale(false,true)));
            }
            bool church=name.EndsWith("Church");
            MotionTrial.ScenePose(church,t,out var eye,out var rot);
            return Matrix4x4.Scale(Vector3.one*(church?.24f:1f))*Matrix4x4.TRS(eye,rot,new Vector3(1,1,-1)).inverse*Matrix4x4.Scale(new Vector3(1,-1,1));
        }
        public static IEnumerator Capture(RigsTestHarness player,string name,string file){
            while(player.trial!=null&&!player.trial.Complete)yield return null;
            if(player.trial==null)yield break;
            RigsPlayer.Active.Remove(player.Viewer);
            player.benchmarking=true;
            if(player.Fidelity!=0||HausCompare.Mode("timingOnly")=="yes"){
                Debug.Log("Quest comparison complete "+name);
                yield break;
            }
            // Fresh cache, fixed clock and bounded synchronous page service for matched selection.
            const int w=750,h=824;
            string root=Application.persistentDataPath;
            using var source=new RangeSource("",root,default,file);
            var clip=RigsClip.Open(null,source,true);
            var p=clip.spatial;
            p.EnableResidency();
            if(name.StartsWith("abSilk"))p.EnableSilk();else p.EnableFlow();
            p.Priority=player.Priority;
            using var gpu=new RigsGpu(clip,RigsShaders.Shared.select,RigsShaders.Shared.splat,p.Capacity);
            gpu.Compact();gpu.SetMotion(true);gpu.Focus(true);
            using var cmd=new CommandBuffer{name="RIGS paired visibility"};
            var rt=new RenderTexture(w,h,24,RenderTextureFormat.ARGB32);
            rt.Create();
            var tex=new Texture2D(w,h,TextureFormat.RGBA32,false);
            var projection=GL.GetGPUProjectionMatrix(Matrix4x4.Perspective(90f,(float)w/h,.01f,10000),true);
            var pixels=new byte[w*h];
            var args=new uint[9];
            var result=new System.Text.StringBuilder("window,frame,target,selected,drawn,switches,missing,mae,over5,over20,peak\n");
            void Draw(RigsGpu.Request request,bool update){
                cmd.Clear();
                if(update)gpu.Prepare(CommandBufferHelpers.GetComputeCommandBuffer(cmd),request);
                cmd.SetRenderTarget(rt);cmd.ClearRenderTarget(true,true,Color.black);
                gpu.Draw(CommandBufferHelpers.GetRasterCommandBuffer(cmd),request);
                Graphics.ExecuteCommandBuffer(cmd);
            }
            void Read(){
                var old=RenderTexture.active;
                RenderTexture.active=rt;
                tex.ReadPixels(new Rect(0,0,w,h),0,0,false);tex.Apply(false);
                RenderTexture.active=old;
            }
            int tick=0;
            try{
                for(int window=0;window<3;window++){
                    float start=window==0?0:window==1?5.4f:13.6f;
                    for(int i=-160;i<48;i++){
                        var model=Camera(clip,name,start+Mathf.Max(0,i+1)/72f);
                        RigsGpu.View Eye(float sign)=>new RigsGpu.View(model,Matrix4x4.Translate(Vector3.left*(sign*.032f)),projection,w,h);
                        var r=new RigsGpu.Request{left=Eye(-1),right=Eye(1),width=w,height=h,limit=50000};
                        if(i>=0){
                            Draw(r,false);Read();
                            var raw=tex.GetRawTextureData<Color32>();
                            for(int k=0;k<pixels.Length;k++){
                                var c=raw[k];pixels[k]=(byte)((77*c.r+150*c.g+29*c.b)>>8);
                            }
                        }
                        p.ReplayTime=++tick/72f;
                        while(p.DecodeNext(source)){}
                        p.Publish(gpu);p.Observe(r);
                        if(i>=-2||i%12==0)Draw(r,true);
                        if(i>=-1){
                            Read();
                            if(i==-1||i==23||i==47)
                                File.WriteAllBytes(Path.Combine(root,name+"-"+window+"-"+(i+1)+".png"),tex.EncodeToPNG());
                            if(i>=0){
                                gpu.args.GetData(args);
                                var raw=tex.GetRawTextureData<Color32>();
                                int sum=0,small=0,big=0,peak=0;
                                for(int y=41;y<h-41;y++)for(int x=38;x<w-38;x++){
                                    int k=y*w+x;var c=raw[k];
                                    int d=Mathf.Abs(((77*c.r+150*c.g+29*c.b)>>8)-pixels[k]);
                                    sum+=d;if(d>5)small++;if(d>20)big++;if(d>peak)peak=d;
                                }
                                result.AppendLine(System.FormattableString.Invariant($"{window},{i},{p.TierBudget},{p.Selected},{args[1]},{p.Switches},{p.Missing},{sum/(674.0*742):F7},{small},{big},{peak}"));
                            }
                        }
                        if(i>=-1||i%8==0)yield return null;
                    }
                    Debug.Log($"Quest comparison {name} window={window} silk={p.Silk} peak={p.Peak}");
                }
                File.WriteAllText(Path.Combine(root,name+"-quality.csv"),result.ToString());
            }finally{
                rt.Release();Object.Destroy(rt);Object.Destroy(tex);
            }
            Debug.Log("Quest comparison complete "+name);
        }
    }
}
