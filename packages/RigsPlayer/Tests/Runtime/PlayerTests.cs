using System;
using System.Collections;
using System.IO;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.TestTools;

namespace RigsV6.Tests
{
    public sealed class PlayerTests
    {
        string folder;
        GameObject host;
        RigsPlayer player;
        int loaded;
        Exception failure;
        [SetUp] public void Create(){
            if(!SystemInfo.supportsComputeShaders)Assert.Ignore("Needs a GPU with compute shaders");
            folder=Path.Combine(Application.temporaryCachePath,"rigs-tests-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            host=new GameObject("RIGS test");player=host.AddComponent<RigsPlayer>();
            loaded=0;failure=null;
            player.Loaded+=()=>loaded++;player.Failed+=e=>failure=e;
        }
        [TearDown] public void Remove(){
            if(host)UnityEngine.Object.DestroyImmediate(host);
            // The decoder thread closes its file just after the player is gone.
            for(int i=0;Directory.Exists(folder);i++){
                try{Directory.Delete(folder,true);}catch(IOException) when(i<100){System.Threading.Thread.Sleep(20);}
            }
        }
        string Save(byte[] archive,string name="clip.rigs"){
            string path=Path.Combine(folder,name);File.WriteAllBytes(path,archive);return path;
        }
        static IEnumerator Until(Func<bool> done,string what){
            float end=Time.realtimeSinceStartup+20;
            while(!done()){
                if(Time.realtimeSinceStartup>end)Assert.Fail("Timeout: "+what);
                yield return null;
            }
        }
        IEnumerator Open(byte[] archive){
            int before=loaded;
            player.Load(Save(archive,loaded+".rigs"));
            yield return Until(()=>loaded>before||failure!=null,"load");
            Assert.IsNull(failure);
            Assert.IsTrue(player.Ready);
        }
        [UnityTest] public IEnumerator EveryProfileOpens(){
            foreach(var (archive,frames,radius) in new[]{
                (TestArchives.Static(),1,5.9f),(TestArchives.SharedSpatial,1,5.9f),(TestArchives.Frames(),24,5.9f),
                (TestArchives.Curves(),11,5.9f),(TestArchives.Surface(),9,4f)}){
                yield return Open(archive);
                Assert.AreEqual(frames,player.FrameCount);
                Assert.AreEqual(2*radius,player.Bounds.size.x,.01f);
                Assert.AreEqual(0,player.NetworkBytes);
            }
            Assert.AreEqual(5,loaded);
        }
        [UnityTest] public IEnumerator BoundsFollowTheTransform(){
            host.transform.SetPositionAndRotation(new Vector3(3,4,5),Quaternion.Euler(0,90,0));
            host.transform.localScale=Vector3.one*.1f;
            yield return Open(TestArchives.Static(5000));
            Assert.Less(Vector3.Distance(player.Bounds.center,host.transform.position),.001f);
            Assert.AreEqual(1.18f,player.Bounds.size.z,.001f);
        }
        [UnityTest] public IEnumerator ArchiveColliderStopsRays(){
            host.transform.position=new Vector3(100,0,0);host.layer=4;
            yield return Open(TestArchives.Static(5000,0,TestArchives.Ground()));
            yield return Until(()=>player.Collider,"collider");
            Assert.AreEqual(4,player.Collider.gameObject.layer);
            Physics.SyncTransforms();
            // The archive has radius 2 and is drawn 5.9 / 2 times as large.
            Assert.IsTrue(Physics.Raycast(new Vector3(101,5,1),Vector3.down,out var hit,20));
            Assert.AreEqual(player.Collider,hit.collider);
            Assert.AreEqual(-2.95f,hit.point.y,.001f);
            Assert.Greater(hit.normal.y,.99f);
            player.CreateCollider=false;yield return null;yield return null;
            Assert.IsFalse(player.Collider);
            Assert.AreEqual(0,host.transform.childCount);
            player.CreateCollider=true;
            yield return Until(()=>player.Collider,"collider again");
            yield return Open(TestArchives.Static(5000));
            yield return null;
            Assert.IsFalse(player.Collider);
            Assert.AreEqual(0,host.transform.childCount);
        }
        [UnityTest] public IEnumerator BrokenColliderFails(){
            LogAssert.Expect(LogType.Error,new Regex("RIGS cannot play this clip"));
            player.Load(Save(TestArchives.Static(5000,0,TestArchives.Ground(9))));
            yield return Until(()=>failure!=null,"failure");
            Assert.IsFalse(player.Ready);
        }
        [UnityTest] public IEnumerator PlaysSeeksAndStops(){
            foreach(var archive in new[]{TestArchives.Frames(),TestArchives.Curves(),TestArchives.Surface()}){
                player.Pause();player.Loop=true;player.Speed=1;
                yield return Open(archive);
                Assert.IsFalse(player.Playing);
                int far=player.FrameCount-2;
                player.Seek(far);
                yield return Until(()=>player.Frame==far,"seek forward");
                player.Seek(1);
                yield return Until(()=>player.Frame==1,"seek back");
                for(int i=0;i<5;i++)yield return null;
                Assert.AreEqual(1,player.Frame,"A paused clip must not move");
                player.Play();
                yield return Until(()=>player.Frame>3,"play");
                yield return Until(()=>player.Frame<3,"loop");
                player.Loop=false;player.Speed=3;
                yield return Until(()=>!player.Playing,"stop at the end");
                yield return Until(()=>player.Frame==player.FrameCount-1,"last frame");
                player.Speed=.5f;player.Play();
                yield return Until(()=>player.Playing&&player.Frame<player.FrameCount-1,"start over");
            }
        }
        [UnityTest] public IEnumerator FarSeekShowsOnlyItsTarget(){
            player.Pause();
            yield return Open(TestArchives.Frames(500,200));
            player.Seek(150);
            for(int i=0;player.Frame!=150;i++){
                Assert.AreEqual(0,player.Frame,"Frames between must not flash");
                Assert.Less(i,2000);
                yield return null;
            }
            // A second seek before the first one arrives.
            player.Seek(20);yield return null;player.Seek(90);
            yield return Until(()=>player.Frame==90,"second seek");
        }
        [UnityTest] public IEnumerator SettingsApplyLive(){
            player.Pause();
            player.Quality=RigsQuality.Fixed;player.VisibleBudget=50000;
            yield return Open(TestArchives.Curves(60000));
            yield return null;
            Assert.AreEqual(50000,player.gpu.clip.animated.Visible);
            player.VisibleBudget=30000;
            yield return null;yield return null;
            Assert.AreEqual(30000,player.gpu.clip.animated.Visible);
            Assert.AreEqual(1,loaded,"Fewer splats need no reload");
            player.VisibleBudget=60000;
            yield return Until(()=>loaded==2&&player.Ready,"more splats than loaded");
            Assert.AreEqual(60000,player.gpu.capacity);

            yield return Open(TestArchives.SharedSpatial);
            player.DetailPriority=DetailPriority.Fov;
            player.VisibleBudget=400000;
            yield return null;yield return null;
            Assert.AreEqual(DetailPriority.Fov,player.gpu.clip.spatial.Priority);
            Assert.AreEqual(400000,player.gpu.clip.spatial.FixedBudget);
            player.Quality=RigsQuality.Auto;
            yield return null;yield return null;
            Assert.AreEqual(0,player.gpu.clip.spatial.FixedBudget);
            Assert.AreEqual(3,loaded);
        }
        [UnityTest] public IEnumerator TheSliderMovesAScan(){
            if(Application.isMobilePlatform)Assert.Ignore("Depends on the speed of the headset");
            var urp=GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            if(!urp||!HasFeature(urp))Assert.Ignore("Run RIGS > Add to URP renderer first");
            var view=new GameObject("RIGS test camera");var camera=view.AddComponent<Camera>();
            var target=new RenderTexture(256,256,24,RenderTextureFormat.ARGB32);camera.targetTexture=target;
            view.transform.position=new Vector3(0,0,-4);
            // Batch mode draws no cameras by itself.
            IEnumerator Drawing(Func<bool> done,string what){
                float end=Time.realtimeSinceStartup+30;
                while(!done()){
                    if(Time.realtimeSinceStartup>end)Assert.Fail("Timeout: "+what);
                    camera.Render();yield return null;
                }
            }
            try{
                yield return Open(TestArchives.SharedSpatial);
                var pages=player.gpu.clip.spatial;
                Assert.AreEqual(400000,pages.Most);Assert.AreEqual(200000,pages.Ceiling);
                RigsScene.Quality=0;
                yield return Drawing(()=>pages.Ceiling==62500&&pages.Capacity==62500,"the fastest step");
                RigsScene.Quality=.4f;
                yield return Drawing(()=>pages.Ceiling==150000,"a step that the slider allows");
            }finally{
                RigsScene.Quality=1;camera.targetTexture=null;
                UnityEngine.Object.DestroyImmediate(view);target.Release();UnityEngine.Object.DestroyImmediate(target);
            }
        }
        [UnityTest] public IEnumerator DetailSettingsReopen(){
            if(Application.isMobilePlatform)Assert.Ignore("Mobile has one level");
            yield return Open(TestArchives.Static());
            Assert.AreEqual(120000,player.gpu.clip.info.count);
            player.LoadFineDetail=false;
            yield return Until(()=>loaded==2,"reopen");
            Assert.AreEqual(50000,player.gpu.clip.info.count);
            player.DetailSlots=8;
            yield return null;yield return null;
            Assert.AreEqual(2,loaded,"Still scans have no detail slots");
            yield return Open(TestArchives.Surface());
            player.LoadFineDetail=true;
            yield return Until(()=>loaded==4,"reopen surface");
            Assert.AreEqual(8,player.network.Slots);
            player.DetailSlots=2;
            yield return Until(()=>loaded==5,"reopen with fewer slots");
            Assert.AreEqual(2,player.network.Slots);
        }
        [UnityTest] public IEnumerator FailuresAreReported(){
            LogAssert.Expect(LogType.Error,new Regex("FileNotFoundException|DirectoryNotFoundException"));
            player.Load(Path.Combine(folder,"missing.rigs"));
            yield return Until(()=>failure!=null,"missing file");
            Assert.IsFalse(player.Ready);

            failure=null;
            var broken=TestArchives.Frames();broken[20]^=1;
            LogAssert.Expect(LogType.Error,new Regex("InvalidDataException"));
            player.Load(Save(broken,"broken.rigs"));
            yield return Until(()=>failure!=null,"corrupt header");
            Assert.IsInstanceOf<InvalidDataException>(failure);

            failure=null;
            LogAssert.Expect(LogType.Error,new Regex("Use HTTPS or a loopback"));
            player.Load("http://example.com/clip.rigs");
            yield return Until(()=>failure!=null,"plain HTTP");

            failure=null;
            yield return Open(TestArchives.Frames());
            Assert.Throws<ArgumentException>(()=>player.Load(" "));
            Assert.Throws<ArgumentNullException>(()=>player.Load((TextAsset)null));
            Assert.IsTrue(player.Ready,"A rejected call keeps the clip");
        }
        [UnityTest] public IEnumerator UnloadAndDisableReleaseTheClip(){
            player.Pause();
            yield return Open(TestArchives.Frames());
            player.Seek(9);
            yield return Until(()=>player.Frame==9,"seek");
            player.enabled=false;
            Assert.IsFalse(player.Ready);Assert.IsEmpty(RigsPlayer.Active);
            player.enabled=true;
            yield return Until(()=>loaded==2&&player.Frame==9,"same frame after enabling");
            player.Unload();
            Assert.IsFalse(player.Ready);Assert.AreEqual(0,player.FrameCount);
            player.enabled=false;player.enabled=true;
            yield return null;yield return null;
            Assert.AreEqual(2,loaded,"Unload forgets the source");
        }
        [UnityTest] public IEnumerator HandlerMayReplaceTheClip(){
            string second=Save(TestArchives.Static(5000),"second.rigs");
            Action once=null;
            once=()=>{player.Loaded-=once;player.Load(second);};
            player.Loaded+=once;
            player.Load(Save(TestArchives.Frames()));
            yield return Until(()=>loaded==2,"second clip");
            Assert.AreEqual(1,player.FrameCount);
        }
        [UnityTest] public IEnumerator DrawsThroughTheRendererFeature(){
            var urp=GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            if(!urp||!HasFeature(urp))Assert.Ignore("Run RIGS > Add to URP renderer first");
            var view=new GameObject("RIGS test camera");
            var camera=view.AddComponent<Camera>();
            camera.clearFlags=CameraClearFlags.SolidColor;camera.backgroundColor=Color.black;
            var target=new RenderTexture(256,256,24,RenderTextureFormat.ARGB32);
            camera.targetTexture=target;
            host.transform.SetPositionAndRotation(Vector3.forward*2,Quaternion.identity);
            host.transform.localScale=Vector3.one*.1f;
            var image=new Texture2D(256,256,TextureFormat.RGB24,false);
            try{
                foreach(var archive in new[]{TestArchives.Static(),TestArchives.SharedSpatial,TestArchives.Frames(),TestArchives.Curves(),TestArchives.Surface()}){
                    yield return Open(archive);
                    for(int i=0;i<10;i++)yield return null;
                    camera.Render();
                    RenderTexture.active=target;
                    image.ReadPixels(new Rect(0,0,256,256),0,0);
                    RenderTexture.active=null;
                    int lit=0;
                    foreach(var c in image.GetPixels32())if(c.r+c.g+c.b>60)lit++;
                    Assert.Greater(lit,500,player.gpu.clip.info.profile+" is not visible");
                }
            }finally{
                camera.targetTexture=null;
                UnityEngine.Object.DestroyImmediate(view);
                target.Release();UnityEngine.Object.DestroyImmediate(target);UnityEngine.Object.DestroyImmediate(image);
            }
        }
        // One player draws alone. The others join, share one list, and leave again.
        [UnityTest] public IEnumerator SeveralPlayersShareOneList(){
            var urp=GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            if(!urp||!HasFeature(urp))Assert.Ignore("Run RIGS > Add to URP renderer first");
            var view=new GameObject("RIGS test camera");
            var camera=view.AddComponent<Camera>();
            camera.clearFlags=CameraClearFlags.SolidColor;camera.backgroundColor=Color.black;camera.fieldOfView=90;
            var target=new RenderTexture(300,100,24,RenderTextureFormat.ARGB32);
            camera.targetTexture=target;
            var image=new Texture2D(300,100,TextureFormat.RGB24,false);
            var others=new System.Collections.Generic.List<GameObject>();
            // Lit pixels of the left, middle and right third.
            int[] Lit(){
                camera.Render();
                RenderTexture.active=target;image.ReadPixels(new Rect(0,0,300,100),0,0);RenderTexture.active=null;
                var lit=new int[3];var pixels=image.GetPixels32();
                for(int i=0;i<pixels.Length;i++)if(pixels[i].r+pixels[i].g+pixels[i].b>60)lit[i%300/100]++;
                return lit;
            }
            RigsPlayer Add(byte[] archive,float x){
                var other=new GameObject("RIGS other");others.Add(other);
                other.transform.position=new Vector3(x,0,2);other.transform.localScale=Vector3.one*.1f;
                var p=other.AddComponent<RigsPlayer>();
                p.Failed+=e=>failure=e;p.Load(Save(archive,"other"+others.Count+".rigs"));
                return p;
            }
            try{
                host.transform.position=Vector3.forward*2;host.transform.localScale=Vector3.one*.1f;
                yield return Open(TestArchives.Static());
                for(int i=0;i<10;i++)yield return null;
                var lit=Lit();
                Assert.IsNull(RigsScene.Current,"One player draws on its own");
                Assert.Greater(lit[1],200);Assert.Less(lit[0]+lit[2],200);

                var still=Add(TestArchives.Static(5000),-4);var movie=Add(TestArchives.Frames(),4);
                Assert.IsTrue(movie.Waiting||movie.Opening);
                yield return Until(()=>failure!=null||still.Ready&&movie.Ready&&player.gpu.Layered&&RigsScene.Current!=null,"others join");
                Assert.IsNull(failure);
                for(int i=0;i<10;i++)yield return null;
                lit=Lit();
                for(int i=0;i<3;i++)Assert.Greater(lit[i],200,"Third "+i);
                Assert.AreEqual(1,loaded,"The first clip stays open");

                still.gameObject.SetActive(false);
                yield return null;
                lit=Lit();
                Assert.Less(lit[0],200);Assert.Greater(lit[2],200);
                Assert.IsNotNull(RigsScene.Current);
                movie.Unload();
                yield return null;yield return null;
                lit=Lit();
                Assert.IsNull(RigsScene.Current,"The list is gone with the second player");
                Assert.Greater(lit[1],200);Assert.Less(lit[2],200);
            }finally{
                camera.targetTexture=null;
                foreach(var g in others)UnityEngine.Object.DestroyImmediate(g);
                UnityEngine.Object.DestroyImmediate(view);
                target.Release();UnityEngine.Object.DestroyImmediate(target);UnityEngine.Object.DestroyImmediate(image);
            }
        }
        static bool HasFeature(UniversalRenderPipelineAsset urp){
            foreach(var data in urp.rendererDataList)
                if(data&&data.rendererFeatures.Exists(f=>f is RigsFeature&&f.isActive))return true;
            return false;
        }
    }
}
