using System.Collections;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;
namespace RigsV6
{
    internal static class SurfaceViews
    {
        // Isolate readback from stereo timing. Reuse the same decoder, cache and materials.
        public static IEnumerator Capture(RigsTestHarness player,string name){
            while(!player.trial.Complete)yield return null;
            RigsPlayer.Active.Remove(player.Viewer);
            player.benchmarking=true;
            const int w=750,h=824;
            var gpu=player.gpu;
            var page=gpu.clip.spatial;
            var rt=new RenderTexture(w,h,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.Default);
            rt.Create();
            var tex=new Texture2D(w,h,TextureFormat.RGB24,false);
            var projection=GL.GetGPUProjectionMatrix(Matrix4x4.Perspective(90f,(float)w/h,.01f,10000),true);
            using var cmd=new CommandBuffer{name="RIGS matched view"};
            var args=new uint[page.Efficient?9:4];
            var layerTarget=new RenderTexture(w,h,0,RenderTextureFormat.ARGBHalf,RenderTextureReadWrite.Linear);
            layerTarget.Create();
            var counter=new Texture2D(w,h,TextureFormat.RGBAHalf,false,true);
            foreach(int frame in new[]{11,431,1007,1583}){
                MotionTrial.ScenePose(name.Contains("Church"),frame/72f,out var pos,out var rot);
                var view=Matrix4x4.TRS(pos-rot*Vector3.right*.032f,rot,new Vector3(1,1,-1)).inverse;
                var eye=new RigsGpu.View(Matrix4x4.Scale(new Vector3(1,-1,1)),view,projection,w,h);
                var r=new RigsGpu.Request{left=eye,right=eye,width=w,height=h,limit=62500};
                page.Plan(r);
                int guard=0;
                while(page.Missing>0&&guard++<900)yield return null;
                yield return new WaitForSecondsRealtime(.18f);
                page.Publish(gpu);
                cmd.Clear();
                gpu.Prepare(CommandBufferHelpers.GetComputeCommandBuffer(cmd),r);
                cmd.SetRenderTarget(rt);cmd.ClearRenderTarget(true,true,Color.black);
                gpu.Draw(CommandBufferHelpers.GetRasterCommandBuffer(cmd),r);
                Graphics.ExecuteCommandBuffer(cmd);
                gpu.args.GetData(args);
                var old=RenderTexture.active;RenderTexture.active=rt;
                tex.ReadPixels(new Rect(0,0,w,h),0,0);tex.Apply();RenderTexture.active=old;
                File.WriteAllBytes(Path.Combine(Application.persistentDataPath,name+frame+".png"),tex.EncodeToPNG());
                if(page.Efficient&&(args[4]!=6*args[1]||args[5]!=1))throw new InvalidDataException("Indexed draw count mismatch");
                cmd.Clear();
                cmd.SetRenderTarget(layerTarget);cmd.ClearRenderTarget(false,true,Color.clear);
                gpu.Draw(CommandBufferHelpers.GetRasterCommandBuffer(cmd),r,true);
                Graphics.ExecuteCommandBuffer(cmd);
                RenderTexture.active=layerTarget;
                counter.ReadPixels(new Rect(0,0,w,h),0,0);counter.Apply();
                RenderTexture.active=old;
                var pixels=counter.GetPixels();
                long fragments=0;int peak=0,clipped=0;
                for(int i=0;i<pixels.Length;i++){
                    int value=Mathf.RoundToInt(pixels[i].r);
                    fragments+=value;peak=Mathf.Max(peak,value);if(value>=2048)clipped++;
                }
                Debug.Log($"RIGS layers {name} {frame} fragments={fragments} peak={peak} clipped={clipped}");
                Debug.Log($"RIGS view {name} {frame} selected={page.Selected} drawn={args[1]} pending={page.Missing}");
            }
            layerTarget.Release();Object.Destroy(layerTarget);Object.Destroy(counter);
            rt.Release();Object.Destroy(rt);Object.Destroy(tex);
            Debug.Log("RIGS views complete "+name);
        }
    }
}
