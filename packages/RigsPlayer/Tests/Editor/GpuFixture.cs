using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;

namespace RigsV6.Tests
{
    // Draws one clip off screen and checks the GPU cut, order and arguments.
    internal static class GpuFixture
    {
        internal const int Size=256;
        internal static void RequireCompute(){if(!SystemInfo.supportsComputeShaders)Assert.Ignore("Needs a GPU with compute shaders");}
        internal static RigsGpu Create(RigsClip clip,int slots=0){
            var gpu=new RigsGpu(clip,RigsShaders.Shared.select,RigsShaders.Shared.splat,clip.spatial?.Capacity??(clip.dense?200000:50000),slots);
            RigsPlayer.DefaultGpu(gpu);
            return gpu;
        }
        internal static RigsGpu.Request View(RigsClip clip,int limit,bool stereo,int frame=0,float yaw=0,float distance=15){
            var rotation=Quaternion.Euler(0,yaw,0);var position=rotation*Vector3.back*distance;
            var model=RigsGpu.Model(clip,Matrix4x4.identity);
            var projection=GL.GetGPUProjectionMatrix(Matrix4x4.Perspective(50,1,.05f,100),true);
            RigsGpu.View Eye(float x)=>new RigsGpu.View(model,
                Matrix4x4.TRS(position+rotation*Vector3.right*x,rotation,new Vector3(1,1,-1)).inverse,projection,Size,Size);
            return new RigsGpu.Request{left=Eye(stereo?-.3f:0),right=Eye(stereo?.3f:0),frame=frame,limit=limit,width=Size,height=Size,instanced=stereo};
        }
        internal static RenderTexture Target(bool stereo){
            var rt=new RenderTexture(Size,Size,24,RenderTextureFormat.ARGB32){
                dimension=stereo?TextureDimension.Tex2DArray:TextureDimension.Tex2D,volumeDepth=stereo?2:1};
            rt.Create();return rt;
        }
        internal static void Draw(RigsGpu gpu,RigsGpu.Request r,RenderTexture rt){
            using var cmd=new CommandBuffer{name="RIGS test"};
            gpu.Prepare(CommandBufferHelpers.GetComputeCommandBuffer(cmd),r);
            cmd.SetRenderTarget(rt,0,CubemapFace.Unknown,-1);cmd.ClearRenderTarget(true,true,Color.black);
            if(r.instanced)cmd.EnableShaderKeyword("STEREO_INSTANCING_ON");
            gpu.Draw(CommandBufferHelpers.GetRasterCommandBuffer(cmd),r);
            if(r.instanced){cmd.DisableShaderKeyword("STEREO_INSTANCING_ON");cmd.SetInstanceMultiplier(1);}
            Graphics.ExecuteCommandBuffer(cmd);
        }
        // Returns the splats drawn per eye. The order must be a sorted permutation of them.
        internal static int Inspect(RigsGpu gpu,RigsGpu.Request r){
            var args=new uint[gpu.args.count];gpu.args.GetData(args);
            int copies=r.instanced?2:1,n=(int)args[1]/copies;
            Assert.AreEqual(6,args[0]);Assert.AreEqual(n*copies,args[1]);
            Assert.That(n,Is.GreaterThan(0).And.LessThanOrEqualTo(r.limit));
            if(args.Length==9){Assert.AreEqual(6*n,args[4]);Assert.AreEqual(copies,args[5]);}
            var order=new uint[2*gpu.sorted.count];gpu.sorted.GetData(order);
            var seen=new bool[n];int bad=0;
            for(int i=0;i<n;i++){
                uint id=order[2*i+1];
                if(id>=n||seen[id]){bad++;continue;}
                seen[id]=true;
                if(i>0&&(order[2*i]<order[2*i-2]||order[2*i]==order[2*i-2]&&id<order[2*i-1]))bad++;
            }
            Assert.AreEqual(0,bad,"Wrong draw order");
            return n;
        }
        internal static int Lit(RenderTexture rt,int slice=0){
            var before=RenderTexture.active;
            Graphics.SetRenderTarget(rt,0,CubemapFace.Unknown,slice);
            var image=new Texture2D(Size,Size,TextureFormat.RGB24,false);
            image.ReadPixels(new Rect(0,0,Size,Size),0,0);
            RenderTexture.active=before;
            int lit=0;
            foreach(var c in image.GetPixels32())if(c.r+c.g+c.b>60)lit++;
            Object.DestroyImmediate(image);
            return lit;
        }
        internal static void Release(RenderTexture rt){rt.Release();Object.DestroyImmediate(rt);}
    }
}
