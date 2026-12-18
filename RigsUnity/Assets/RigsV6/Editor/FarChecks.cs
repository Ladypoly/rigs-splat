using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEngine;
using UnityEngine.Rendering;
namespace RigsV6.Editor
{
    // Flicker of distant surfaces while a person stands and looks around.
    // RIGS_CASES holds tag|scene|path under outputs;... and RIGS_LOG names the result files.
    public static partial class Checks
    {
        static readonly FieldInfo CurrentLevels=typeof(SpatialCache).GetField("current",BindingFlags.NonPublic|BindingFlags.Instance);
        static readonly FieldInfo FocusPoints=typeof(SpatialCache).GetField("focus",BindingFlags.NonPublic|BindingFlags.Instance);
        // Three seconds at rest, then a turn of the head, with the small sway of a standing person throughout.
        static Matrix4x4 Standing(string scene,int stop,float t,bool still){
            float[] stops={0,5.4f,13.6f};
            bool church=scene=="Church";
            MotionTrial.ScenePose(church,stops[stop],out var eye,out var rot);
            float scale=church?.24f:1f;
            float[] looks={0,24,-18,10,-30,6};
            float Look(int k)=>looks[k%looks.Length];
            int leg=(int)(t/4);float u=Mathf.Clamp01((t-4*leg-3)/1f);u=u*u*(3-2*u);
            float yaw=Mathf.Lerp(Look(leg),Look(leg+1),u),pitch=.25f*yaw*Mathf.Cos(leg);
            var sway=new Vector3(.012f*Mathf.Sin(1.9f*t)+.008f*Mathf.Sin(.7f*t),.004f*Mathf.Sin(2.7f*t),.012f*Mathf.Sin(1.3f*t+1));
            if(still){yaw=pitch=0;sway=Vector3.zero;}
            else{yaw+=.5f*Mathf.Sin(1.1f*t)+.2f*Mathf.Sin(3.1f*t);pitch+=.35f*Mathf.Sin(1.6f*t);}
            rot=rot*Quaternion.Euler(pitch,yaw,0);
            return Matrix4x4.Scale(Vector3.one*scale)*Matrix4x4.TRS(eye+rot*sway/scale,rot,new Vector3(1,1,-1)).inverse*Matrix4x4.Scale(new Vector3(1,-1,1));
        }
        // Quick turns of the head from a resting cut. Writes half-size brightness and distance images.
        // far_turns.py turns every image back to the one before it, so anything left over is flicker.
        static Matrix4x4 Turning(string scene,int stop,float t){
            bool church=scene=="Church";
            MotionTrial.ScenePose(church,new[]{0,5.4f,13.6f}[stop],out var eye,out var rot);
            float scale=church?.24f:1f;
            float[] yaws={0,35,-20,40,-35,0},pitches={0,8,-6,14,5,0};
            int leg=Mathf.Min((int)t,4);float u=Mathf.Clamp01((t-leg-.4f)/.45f);u=u*u*(3-2*u);
            rot=rot*Quaternion.Euler(Mathf.Lerp(pitches[leg],pitches[leg+1],u),Mathf.Lerp(yaws[leg],yaws[leg+1],u),0);
            return Matrix4x4.Scale(Vector3.one*scale)*Matrix4x4.TRS(eye,rot,new Vector3(1,1,-1)).inverse*Matrix4x4.Scale(new Vector3(1,-1,1));
        }
        public static void FarTurns(){
            var tex=new Texture2D(750,824,TextureFormat.RGBA32,false);
            foreach(var row in Environment.GetEnvironmentVariable("RIGS_CASES").Split(';')){
                var c=row.Split('|');
                for(int stop=0;stop<3;stop++){
                    using var rig=new Rig(c[2],DetailPriority.Balanced);
                    string name=$"../outputs/Refine/unity/turn-{c[0]}-{stop}";
                    using var raw=new BinaryWriter(File.Create(name+".bin"));
                    using var log=new StreamWriter(name+".csv");
                    log.WriteLine("frame,target,selected,near,far,switches,interrupted,ms,m00,m01,m02,m10,m11,m12,m20,m21,m22");
                    void Write(){
                        var old=RenderTexture.active;Graphics.SetRenderTarget(rig.rt,0,CubemapFace.Unknown,0);
                        tex.ReadPixels(new Rect(0,0,750,824),0,0);tex.Apply();RenderTexture.active=old;
                        var a=tex.GetRawTextureData();var b=new byte[375*412];
                        for(int y=0;y<412;y++)for(int x=0;x<375;x++){
                            int s=0;for(int j=0;j<2;j++)for(int i=0;i<2;i++){int k=4*((2*y+j)*750+2*x+i);s+=77*a[k]+150*a[k+1]+29*a[k+2];}
                            b[y*375+x]=(byte)(s>>10);
                        }
                        raw.Write(b);
                    }
                    for(int frame=-420;frame<360;frame++){
                        var model=Turning(c[1],stop,Mathf.Max(0,frame)/72f);
                        var projection=GL.GetGPUProjectionMatrix(Matrix4x4.Perspective(90f,750f/824,.01f,10000),true);
                        RigsGpu.View Eye(float sign)=>new RigsGpu.View(model,Matrix4x4.Translate(Vector3.left*(sign*.032f)),projection,750,824);
                        var r=new RigsGpu.Request{left=Eye(-1),right=Eye(1),instanced=true,limit=50000,width=750,height=824};
                        double ms=rig.Step(r);
                        if(frame<0)continue;
                        Write();
                        Shader.SetGlobalFloat("_FarView",1);
                        using(var cmd=new CommandBuffer()){
                            cmd.SetRenderTarget(rig.rt,0,CubemapFace.Unknown,-1);cmd.ClearRenderTarget(true,true,Color.clear);
                            cmd.EnableShaderKeyword("STEREO_INSTANCING_ON");
                            rig.gpu.Draw(CommandBufferHelpers.GetRasterCommandBuffer(cmd),r);
                            cmd.DisableShaderKeyword("STEREO_INSTANCING_ON");cmd.SetInstanceMultiplier(1);
                            Graphics.ExecuteCommandBuffer(cmd);
                        }
                        Shader.SetGlobalFloat("_FarView",0);Write();
                        // Splats on display within and past the limit of the distant cells.
                        var eye=(Vector3)((r.left.camera+r.right.camera)*.5f);int near=0,away=0;
                        rig.p.Describe(eye,((Vector3)r.left.depth).normalized,(d,a,level,n)=>{if(d>10)away+=n;else near+=n;});
                        var m=model;
                        log.WriteLine(FormattableString.Invariant($"{frame},{rig.p.TierBudget},{rig.p.Selected},{near},{away},{rig.p.Switches},{rig.p.Interrupted},{ms:F3},{m.m00},{m.m01},{m.m02},{m.m10},{m.m11},{m.m12},{m.m20},{m.m21},{m.m22}"));
                    }
                    Debug.Log($"RIGS far turns {c[0]} {stop} peak={rig.p.Peak} interrupted={rig.p.Interrupted}");
                }
            }
            UnityEngine.Object.DestroyImmediate(tex);
            Debug.Log("RIGS far turns finished");
        }
        public static void FarFlicker(){
            string name="../outputs/Refine/unity/"+(Environment.GetEnvironmentVariable("RIGS_LOG")??"far");
            using var log=new StreamWriter(name+".csv"){AutoFlush=true};
            using var moves=new StreamWriter(name+"-switches.csv"){AutoFlush=true};
            log.WriteLine("case,path,frame,target,selected,switches,fading,band,pixels,over3,over8,over20,mae,rests,slow8,slow20");
            moves.WriteLine("case,path,frame,target,cell,distance,from,to");
            var tex=new Texture2D(750,824,TextureFormat.RGBA32,false);
            foreach(var row in Environment.GetEnvironmentVariable("RIGS_CASES").Split(';')){
                var c=row.Split('|');
                foreach(string path in new[]{"stand0","stand1","stand2","route"}){
                    using var rig=new Rig(c[2],DetailPriority.Balanced);
                    // The same walk half a second late. Drawn at the current pose it shows what changed since then.
                    using var late=new Rig(c[2],DetailPriority.Balanced);
                    var p=rig.p;var focus=(Vector3[])FocusPoints.GetValue(p);
                    int[] Levels()=>(int[])((int[])CurrentLevels.GetValue(p)).Clone();
                    RigsGpu.Request Pose(int frame){
                        if(path=="route")return rig.View(c[1],Mathf.Max(0,frame)/72f);
                        var model=Standing(c[1],path[5]-'0',Mathf.Max(0,frame)/72f,false);
                        var projection=GL.GetGPUProjectionMatrix(Matrix4x4.Perspective(90f,750f/824,.01f,10000),true);
                        RigsGpu.View Eye(float sign)=>new RigsGpu.View(model,Matrix4x4.Translate(Vector3.left*(sign*.032f)),projection,750,824);
                        return new RigsGpu.Request{left=Eye(-1),right=Eye(1),instanced=true,limit=50000,width=750,height=824};
                    }
                    byte[] Read(Rig rig){
                        var old=RenderTexture.active;Graphics.SetRenderTarget(rig.rt,0,CubemapFace.Unknown,0);
                        tex.ReadPixels(new Rect(0,0,750,824),0,0);tex.Apply();RenderTexture.active=old;
                        return tex.GetRawTextureData();
                    }
                    void Redraw(Rig rig,RigsGpu.Request r){
                        using var cmd=new CommandBuffer();
                        cmd.SetRenderTarget(rig.rt,0,CubemapFace.Unknown,-1);cmd.ClearRenderTarget(true,true,Color.clear);
                        cmd.EnableShaderKeyword("STEREO_INSTANCING_ON");
                        rig.gpu.Draw(CommandBufferHelpers.GetRasterCommandBuffer(cmd),r);
                        cmd.DisableShaderKeyword("STEREO_INSTANCING_ON");cmd.SetInstanceMultiplier(1);
                        Graphics.ExecuteCommandBuffer(cmd);
                    }
                    static int Luma(byte[] a,int i)=>(77*a[i]+150*a[i+1]+29*a[i+2])>>8;
                    int length=path=="route"?1800:1728;
                    var before=Levels();int shots=0;
                    for(int frame=-360;frame<length;frame++){
                        var r=Pose(frame);
                        bool measured=frame>0&&frame%2==0;
                        byte[] prior=null;
                        if(measured){Redraw(rig,r);prior=Read(rig);}
                        rig.Step(r);
                        var past=Pose(frame-36);late.Step(past);
                        var after=Levels();
                        var eye=(Vector3)((r.left.camera+r.right.camera)*.5f);
                        int cells=after.Length;
                        if(frame>0)for(int i=0;i<cells;i++){
                            if(after[i]==before[i])continue;
                            moves.WriteLine(FormattableString.Invariant($"{c[0]},{path},{frame},{p.TierBudget},{i},{(focus[i]-eye).magnitude:F2},{(before[i]<0?-1:before[i]/cells)},{(after[i]<0?-1:after[i]/cells)}"));
                        }
                        before=after;
                        if(!measured)continue;
                        var now=Read(rig);
                        // Only while the head rests, otherwise the old selection lacks the new part of the view.
                        bool rests=frame%8==0&&Vector3.Dot(((Vector3)past.left.depth).normalized,((Vector3)r.left.depth).normalized)>.9986f&&path!="route";
                        byte[] earlier=null;
                        if(rests){Redraw(late,r);earlier=Read(late);}
                        Shader.SetGlobalFloat("_FarView",1);Redraw(rig,r);Shader.SetGlobalFloat("_FarView",0);
                        var mask=Read(rig);
                        var n=new int[8];var small=new int[8];var mid=new int[8];var big=new int[8];var sum=new double[8];var slow=new int[8];var slowBig=new int[8];
                        for(int i=0;i<now.Length;i+=4){
                            // Bands 4 to 7 are the border, where a turn also brings in surfaces the prior cut never had.
                            int px=i/4%750,py=i/4/750;
                            int band=(px<75||px>=675||py<82||py>=742?4:0)+(mask[i+2]>127?3:mask[i+1]>127?2:mask[i]>127?1:0);
                            int d=Math.Abs(Luma(now,i)-Luma(prior,i));
                            n[band]++;sum[band]+=d;if(d>3)small[band]++;if(d>8)mid[band]++;if(d>20)big[band]++;
                            if(rests){int e=Math.Abs(Luma(now,i)-Luma(earlier,i));if(e>8)slow[band]++;if(e>20)slowBig[band]++;}
                        }
                        for(int b=0;b<8;b++)log.WriteLine(FormattableString.Invariant($"{c[0]},{path},{frame},{p.TierBudget},{p.Selected},{p.Switches},{(p.Blends)},{b},{n[b]},{small[b]},{mid[b]},{big[b]},{sum[b]/Math.Max(1,n[b]):F4},{(rests?1:0)},{slow[b]},{slowBig[b]}"));
                        // Keep the frames in which the distance changes the most, for a look at the cause.
                        if(mid[2]+mid[3]+mid[1]>60&&shots++<14){
                            void Keep(byte[] raw,string label){tex.LoadRawTextureData(raw);tex.Apply();File.WriteAllBytes($"../outputs/Refine/unity/pop-{c[0]}-{path}-{frame}-{label}.png",tex.EncodeToPNG());}
                            Keep(prior,"a");Keep(now,"b");
                        }
                        if(frame==2||frame==720){
                            File.WriteAllBytes($"../outputs/Refine/unity/far-{c[0]}-{path}-{frame}-mask.png",tex.EncodeToPNG());
                            Redraw(rig,r);Read(rig);File.WriteAllBytes($"../outputs/Refine/unity/far-{c[0]}-{path}-{frame}.png",tex.EncodeToPNG());
                        }
                    }
                    Debug.Log($"RIGS far flicker {c[0]} {path} peak={p.Peak} switches={p.Switches}");
                }
            }
            UnityEngine.Object.DestroyImmediate(tex);
            Debug.Log("RIGS far flicker finished");
        }
    }
}
