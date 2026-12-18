using System;
using RigsV6.Convert;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
namespace RigsV6.Editor
{
    // Draws a converted archive with the real player renderer and splat budget, outside play mode.
    internal sealed class ConvertPreview : IConvertPreview
    {
        [InitializeOnLoadMethod]static void Register()=>ConvertWindow.Preview=path=>new ConvertPreview(path);
        const int W=750,H=824;
        readonly RangeSource source;
        readonly RigsClip clip;
        readonly RigsGpu gpu;
        readonly SpatialCache pages;
        readonly RenderTexture eyes;
        internal readonly RenderTexture image;
        readonly Vector3 home;
        Vector3 target;
        internal float yaw,pitch,distance;
        int tick,quiet;
        public Texture Image=>image;
        public bool Busy=>quiet<45;
        public int Selected=>pages?.Selected??Mathf.Min(gpu.capacity,clip.info.count);
        internal float Radius=>clip.info.radius;

        internal ConvertPreview(string path){
            try{
                source=new RangeSource("",Application.temporaryCachePath,default,path);
                clip=RigsClip.Open(null,source,true);
                if(clip.Movie)throw new NotSupportedException("Animated clips play in the simulator and on the headset.");
                pages=clip.spatial;
                if(pages!=null){pages.EnableResidency();pages.EnableFlow();}
                gpu=new RigsGpu(clip,AssetDatabase.LoadAssetAtPath<ComputeShader>(Checks.Root+"Select.compute"),
                    AssetDatabase.LoadAssetAtPath<Shader>(Checks.Root+"Splat.shader"),pages?.Capacity??200000);
                if(pages!=null){gpu.Compact();gpu.SetMotion(true);gpu.Focus(true);}
                eyes=new RenderTexture(W,H,24,RenderTextureFormat.ARGB32){dimension=TextureDimension.Tex2DArray,volumeDepth=2,hideFlags=HideFlags.HideAndDontSave};
                image=new RenderTexture(W,H,0,RenderTextureFormat.ARGB32){hideFlags=HideFlags.HideAndDontSave};
                eyes.Create();image.Create();
                home=Vector3.Scale(clip.Center,new Vector3(1,-1,1));
                Outside();
            }catch{Dispose();throw;}
        }
        public void Outside(){target=home;yaw=20;pitch=12;distance=1.6f*Radius;quiet=0;}
        public void Inside(){target=home;yaw=0;pitch=0;distance=.02f*Radius;quiet=0;}
        public void Turn(Vector2 d){yaw+=d.x*.25f;pitch=Mathf.Clamp(pitch+d.y*.25f,-89,89);quiet=0;}
        public void Pan(Vector2 d){
            target+=Quaternion.Euler(pitch,yaw,0)*new Vector3(-d.x,d.y,0)*(Mathf.Max(distance,.1f*Radius)*.0025f);quiet=0;
        }
        public void Zoom(float d){
            float step=Mathf.Exp(d*.04f);
            // Close to the target, keep moving forward instead of slowing to a stop.
            if(d<0&&distance<.05f*Radius)target+=Quaternion.Euler(pitch,yaw,0)*Vector3.forward*(.03f*Radius);
            distance=Mathf.Clamp(distance*step,.01f*Radius,8*Radius);quiet=0;
        }
        public void Step(){
            var rotation=Quaternion.Euler(pitch,yaw,0);var position=target+rotation*Vector3.back*distance;
            var projection=GL.GetGPUProjectionMatrix(Matrix4x4.Perspective(70,(float)W/H,.01f,10000),true);
            RigsGpu.View Eye(float sign){
                var pose=Matrix4x4.TRS(position+rotation*Vector3.right*(.032f*sign),rotation,new Vector3(1,1,-1));
                return new RigsGpu.View(Matrix4x4.Scale(new Vector3(1,-1,1)),pose.inverse,projection,W,H);
            }
            var r=new RigsGpu.Request{left=Eye(-1),right=Eye(1),instanced=true,limit=pages!=null?Math.Max(50000,pages.TierBudget):200000,width=W,height=H};
            bool steady=true;
            if(pages!=null){
                int before=pages.Switches,count=pages.Selected;
                pages.ReplayTime=++tick/72f;
                for(int n=0;n<24&&pages.DecodeNext(source);n++){}
                pages.Publish(gpu);pages.Observe(r);
                steady=before==pages.Switches&&count==pages.Selected&&pages.Missing==0;
            }
            using var cmd=new CommandBuffer{name="RIGS convert preview"};
            gpu.Prepare(CommandBufferHelpers.GetComputeCommandBuffer(cmd),r);
            cmd.SetRenderTarget(eyes,0,CubemapFace.Unknown,-1);cmd.ClearRenderTarget(true,true,Color.black);
            cmd.EnableShaderKeyword("STEREO_INSTANCING_ON");
            gpu.Draw(CommandBufferHelpers.GetRasterCommandBuffer(cmd),r);
            cmd.DisableShaderKeyword("STEREO_INSTANCING_ON");cmd.SetInstanceMultiplier(1);
            cmd.CopyTexture(eyes,0,0,image,0,0);
            Graphics.ExecuteCommandBuffer(cmd);
            quiet=steady?quiet+1:0;
        }
        public void Dispose(){
            gpu?.Dispose();source?.Dispose();
            foreach(var t in new[]{eyes,image})if(t){t.Release();UnityEngine.Object.DestroyImmediate(t);}
        }
    }
}
