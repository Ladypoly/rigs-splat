using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

namespace RigsV6
{
    /// <summary>Draws all open RIGS players. Add it to the URP renderer with RIGS > Add to URP renderer.</summary>
    // One cut per player and camera. Several open players share one list instead, see RigsScene. Both eyes in a
    // single-pass camera share the buffers.
    // The compute work is recorded before the camera draws anything and the splats before transparent objects. A compute
    // pass between two raster passes ends the native render pass there; on a tile GPU with a memoryless MSAA target (Quest)
    // that loses the picture drawn so far. The draw declares foveation and multiview render regions as URP's own passes
    // do, so it merges into the same native render pass.
    public sealed class RigsFeature : ScriptableRendererFeature
    {
        sealed class Pass : ScriptableRenderPass
        {
            sealed class Data { public RigsGpu gpu; public RigsGpu.Request request; public RigsScene.View scene; public TextureHandle color; }
            readonly bool prepare;
            // The request the prepare pass recorded, for the draw of the same player and camera: both use the same views and limit.
            static readonly Dictionary<(RigsGpu,Camera),RigsGpu.Request> requests=new Dictionary<(RigsGpu,Camera),RigsGpu.Request>();
            static readonly Dictionary<Camera,RigsScene.View> scenes=new Dictionary<Camera,RigsScene.View>();
            public Pass(bool prepare){
                this.prepare=prepare;
                renderPassEvent=prepare?RenderPassEvent.BeforeRendering:RenderPassEvent.BeforeRenderingTransparents;
            }
            public override void RecordRenderGraph(RenderGraph graph,ContextContainer context)
            {
                var camera=context.Get<UniversalCameraData>();
                var resources=context.Get<UniversalResourceData>();
                if(camera.cameraType!=CameraType.Game&&camera.cameraType!=CameraType.SceneView
                    &&camera.cameraType!=CameraType.VR && !(camera.xr?.enabled??false))return;
                int w=camera.cameraTargetDescriptor.width,h=camera.cameraTargetDescriptor.height;
                bool stereo=camera.xr!=null&&camera.xr.singlePassEnabled;
                RigsScene.View scene=null;
                if(prepare){
                    scenes.Remove(camera.camera);
                    scene=RigsScene.For(camera.camera);scene?.Watch(camera.camera);scene?.Begin();
                }else if(scenes.Remove(camera.camera,out scene)){
                    Splats(graph,resources,camera,stereo,null,default,scene);
                    return;
                }
                foreach(var player in RigsPlayer.Active){
                    if(!player.Ready || (camera.camera.cullingMask&(1<<player.gameObject.layer))==0)continue;
                    if(RigsPlayer.Hides!=null&&RigsPlayer.Hides(player,camera.camera))continue;
                    var gpu=player.gpu;
                    var key=(gpu,camera.camera);
                    if(prepare){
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
                            frame=player.Frame,limit=player.Limit,instanced=stereo&&!SystemInfo.supportsMultiview,follower=!player.Follows(camera.camera)};
                        if(scene!=null){scene.Add(player,request,model);continue;}
                        if(!request.follower)gpu.clip.spatial?.Observe(request);
                        requests[key]=request;
                        // Buffers live across frames. Explicit global ordering keeps the compute
                        // work on the graphics queue before the consuming transparent draw.
                        using(var build=graph.AddComputePass<Data>("RIGS • Select and sort",out var p)){
                            p.gpu=gpu;p.request=request;
                            build.AllowPassCulling(false);build.AllowGlobalStateModification(true);
                            build.SetRenderFunc(static (Data data,ComputeGraphContext ctx)=>data.gpu.Prepare(ctx.cmd,data.request));
                        }
                        continue;
                    }
                    // A player that opened after this camera's prepare pass draws from the next frame.
                    if(requests.Remove(key,out var prepared))Splats(graph,resources,camera,stereo,gpu,prepared,null);
                }
                if(scene!=null&&scene.Plan()){
                    scenes[camera.camera]=scene;
                    using(var build=graph.AddComputePass<Data>("RIGS • Select and sort",out var p)){
                        p.scene=scene;
                        build.AllowPassCulling(false);build.AllowGlobalStateModification(true);
                        build.SetRenderFunc(static (Data data,ComputeGraphContext ctx)=>data.scene.Prepare(ctx.cmd));
                    }
                }
            }
            // Draws one player, or a scene.
            static void Splats(RenderGraph graph,UniversalResourceData resources,UniversalCameraData camera,bool stereo,RigsGpu gpu,RigsGpu.Request prepared,RigsScene.View scene)
            {
                using(var draw=graph.AddRasterRenderPass<Data>("RIGS • Stereo splats",out var p)){
                    p.gpu=gpu;p.request=prepared;p.scene=scene;
                    p.color=resources.activeColorTexture;
                    if(gpu!=null)gpu.FoveationSupported=stereo&&camera.xr.supportsFoveatedRendering;
                    else foreach(var i in scene.shown)i.gpu.FoveationSupported=stereo&&camera.xr.supportsFoveatedRendering;
                    if(camera.xr.enabled){
                        // URP's rule (DrawObjectsPass): an intermediate texture is foveated too, except in mobile XR
                        // with a scaled viewport. A pass that differs can't share the native render pass.
                        bool foveate=camera.xr.supportsFoveatedRendering&&(resources.isActiveTargetBackBuffer
                            ||!Application.isMobilePlatform||XRSystem.GetRenderViewportScale()==1f);
                        draw.EnableFoveatedRasterization(foveate);
                        draw.SetExtendedFeatureFlags(ExtendedFeatureFlags.MultiviewRenderRegionsCompatible);
                    }
                    draw.SetRenderAttachment(p.color,0,AccessFlags.ReadWrite);
                    draw.SetRenderAttachmentDepth(resources.activeDepthTexture,AccessFlags.Read);
                    draw.AllowPassCulling(false);draw.AllowGlobalStateModification(true);
                    draw.SetRenderFunc(static (Data data,RasterGraphContext ctx)=>{
                        var r=data.request;
                        bool flip=SystemInfo.graphicsUVStartsAtTop && ctx.GetTextureUVOrigin(data.color)==TextureUVOrigin.BottomLeft;
                        if(data.scene!=null){data.scene.Draw(ctx.cmd,flip);return;}
                        if(flip){
                            r.left.vp.SetRow(1,-r.left.vp.GetRow(1));
                            r.right.vp.SetRow(1,-r.right.vp.GetRow(1));
                        }
                        data.gpu.Draw(ctx.cmd,r);
                    });
                }
            }
        }
        // The RigsUnity test app explicitly queues the passes at camera start, including on
        // mobile quality levels where URP may omit serialized renderer features.
        static Camera sampleCamera;
        static Pass samplePrepare,sampleDraw;
        internal static int Began;
        internal static void Attach(Camera camera){
            Detach();
            sampleCamera=camera;
            samplePrepare=new Pass(true);sampleDraw=new Pass(false);
            RenderPipelineManager.beginCameraRendering+=Begin;
        }
        internal static void Detach(){
            RenderPipelineManager.beginCameraRendering-=Begin;
            sampleCamera=null;samplePrepare=sampleDraw=null;
        }
        static void Begin(ScriptableRenderContext context,Camera camera){
            if(camera!=sampleCamera)return;
            Began++;
            if(RigsPlayer.Active.Count>0){
                var renderer=camera.GetUniversalAdditionalCameraData().scriptableRenderer;
                renderer.EnqueuePass(samplePrepare);renderer.EnqueuePass(sampleDraw);
            }
        }
        Pass prepare,draw;
        public override void Create(){prepare=new Pass(true);draw=new Pass(false);}
        public override void AddRenderPasses(ScriptableRenderer renderer,ref RenderingData renderingData)
        {
            if(RigsPlayer.Active.Count>0 && renderingData.cameraData.camera!=sampleCamera){
                renderer.EnqueuePass(prepare);renderer.EnqueuePass(draw);
            }
        }
    }
}
