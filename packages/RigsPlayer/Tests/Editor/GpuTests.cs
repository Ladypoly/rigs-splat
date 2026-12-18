using NUnit.Framework;

namespace RigsV6.Tests
{
    public sealed class GpuTests
    {
        [OneTimeSetUp] public void Check()=>GpuFixture.RequireCompute();

        [Test] public void StillScansSortAndKeepTheLimit([Values(false,true)] bool stereo,[Values(false,true)] bool dense){
            var clip=RigsClip.Decode(TestArchives.Static(120000,24),dense);
            using var gpu=GpuFixture.Create(clip);
            var rt=GpuFixture.Target(stereo);
            foreach(int limit in new[]{gpu.capacity,30000}){
                var r=GpuFixture.View(clip,limit,stereo);
                GpuFixture.Draw(gpu,r,rt);
                Assert.AreEqual(System.Math.Min(limit,clip.info.count),GpuFixture.Inspect(gpu,r));
                for(int eye=0;eye<(stereo?2:1);eye++)Assert.Greater(GpuFixture.Lit(rt,eye),1000);
            }
            // With the scan behind the camera every group is culled.
            var away=GpuFixture.View(clip,30000,stereo,0,0,-15);
            GpuFixture.Draw(gpu,away,rt);
            var args=new uint[4];gpu.args.GetData(args);
            Assert.AreEqual(0,args[1]);Assert.AreEqual(0,GpuFixture.Lit(rt));
            GpuFixture.Release(rt);
        }
        [Test] public void SurfaceClipsKeepTheBudget([Values(false,true)] bool stereo){
            var clip=RigsClip.Decode(TestArchives.Surface(),false);
            using var gpu=GpuFixture.Create(clip);
            var rt=GpuFixture.Target(stereo);
            for(int t=0;t<clip.info.frames;t++){
                var r=GpuFixture.View(clip,50000,stereo,t);
                GpuFixture.Draw(gpu,r,rt);
                Assert.LessOrEqual(GpuFixture.Inspect(gpu,r),clip.info.count);
                Assert.Greater(GpuFixture.Lit(rt),1000);
            }
            GpuFixture.Release(rt);
        }
    }
}
