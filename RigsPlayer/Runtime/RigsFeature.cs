using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

namespace RigsV6
{
    /// <summary>Draws all open RIGS players. Add it to the URP renderer with RIGS > Add to URP renderer.</summary>
    // One cut per player and camera. Both eyes in a single-pass camera share the buffers.
    public sealed class RigsFeature : ScriptableRendererFeature
    {
        sealed class Pass : ScriptableRenderPass
        {
            sealed class Data { public RigsGpu gpu; public RigsGpu.Request request; public TextureHandle color; }
            public override void RecordRenderGraph(RenderGraph graph,ContextContainer context)
            {
                var camera=context.Get<UniversalCameraData>();
                var resources=context.Get<UniversalResourceData>();
                if(camera.cameraType!=CameraType.Game&&camera.cameraType!=CameraType.SceneView
                    &&camera.cameraType!=CameraType.VR && !(camera.xr?.enabled??false))return;
                int w=camera.cameraTargetDescriptor.width,h=camera.cameraTargetDescriptor.height;
                bool stereo=camera.xr!=null&&camera.xr.singlePassEnabled;
                foreach(var player in RigsPlayer.Active){
                    if(!player.Ready || (camera.camera.cullingMask&(1<<player.gameObject.layer))==0)continue;
                    var gpu=player.gpu;
                    var model=RigsGpu.Model(gpu.clip,player.transform.localToWorldMatrix);
                    if(stereo&&player.PoseOverride!=null)
                        model=player.PoseOverride(gpu,camera.GetViewMatrix(0),camera.GetViewMatrix(1),w,model);
                    RigsGpu.View Eye(int i)=>new RigsGpu.View(model,camera.GetViewMatrix(i),
                        GL.GetGPUProjectionMatrix(camera.GetProjectionMatrix(i),false),w,h);
                    var left=Eye(0);
                    gpu.SinglePass=stereo;
                    gpu.Passes++;
                    gpu.Ndc=left.vp.MultiplyPoint(gpu.clip.Center);
                    var request=new RigsGpu.Request{left=left,right=stereo?Eye(1):left,width=w,height=h,
                        frame=player.Frame,limit=player.Limit,instanced=stereo&&!SystemInfo.supportsMultiview};
                    gpu.clip.spatial?.Observe(request);
                    // Buffers live across frames. Explicit global ordering keeps the compute
                    // work on the graphics queue before the consuming transparent draw.
                    using(var build=graph.AddComputePass<Data>("RIGS • Select and sort",out var p)){
                        p.gpu=gpu;p.request=request;
                        build.AllowPassCulling(false);build.AllowGlobalStateModification(true);
                        build.SetRenderFunc(static (Data data,ComputeGraphContext ctx)=>data.gpu.Prepare(ctx.cmd,data.request));
                    }
                    using(var draw=graph.AddRasterRenderPass<Data>("RIGS • Stereo splats",out var p)){
                        p.gpu=gpu;p.request=request;
                        p.color=resources.activeColorTexture;
                        gpu.FoveationSupported=stereo&&camera.xr.supportsFoveatedRendering;
                        if(gpu.FoveationSupported&&gpu.clip.spatial?.Focused==true)
                            draw.EnableFoveatedRasterization(true);
                        draw.SetRenderAttachment(p.color,0,AccessFlags.ReadWrite);
                        draw.SetRenderAttachmentDepth(resources.activeDepthTexture,AccessFlags.Read);
                        draw.AllowPassCulling(false);draw.AllowGlobalStateModification(true);
                        draw.SetRenderFunc(static (Data data,RasterGraphContext ctx)=>{
                            var r=data.request;
                            if(SystemInfo.graphicsUVStartsAtTop && ctx.GetTextureUVOrigin(data.color)==TextureUVOrigin.BottomLeft){
                                r.left.vp.SetRow(1,-r.left.vp.GetRow(1));
                                r.right.vp.SetRow(1,-r.right.vp.GetRow(1));
                            }
                            data.gpu.Draw(ctx.cmd,r);
                        });
                    }
                }
            }
        }
        // The RigsUnity test app explicitly queues the pass at camera start, including on
        // mobile quality levels where URP may omit serialized renderer features.
        static Camera sampleCamera;
        static Pass samplePass;
        internal static int Began;
        internal static void Attach(Camera camera){
            Detach();
            sampleCamera=camera;
            samplePass=new Pass{renderPassEvent=RenderPassEvent.BeforeRenderingTransparents};
            RenderPipelineManager.beginCameraRendering+=Begin;
        }
        internal static void Detach(){
            RenderPipelineManager.beginCameraRendering-=Begin;
            sampleCamera=null;samplePass=null;
        }
        static void Begin(ScriptableRenderContext context,Camera camera){
            if(camera!=sampleCamera)return;
            Began++;
            if(RigsPlayer.Active.Count>0)camera.GetUniversalAdditionalCameraData().scriptableRenderer.EnqueuePass(samplePass);
        }
        Pass pass;
        public override void Create()=>pass=new Pass{renderPassEvent=RenderPassEvent.BeforeRenderingTransparents};
        public override void AddRenderPasses(ScriptableRenderer renderer,ref RenderingData renderingData)
        {
            if(RigsPlayer.Active.Count>0 && renderingData.cameraData.camera!=sampleCamera)renderer.EnqueuePass(pass);
        }
    }
}
