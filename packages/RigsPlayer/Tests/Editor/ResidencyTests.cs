using System;
using NUnit.Framework;
using UnityEngine;

namespace RigsV6.Tests
{
    public sealed class ResidencyTests
    {
        RangeSource source;
        RigsClip clip;
        SpatialCache pages;
        RigsGpu gpu;
        RenderTexture target;
        RigsGpu.Request last;
        int tick;
        [SetUp] public void Open(){
            GpuFixture.RequireCompute();
            source=new RangeSource(TestArchives.SharedSpatial,default);
            clip=RigsClip.Open(null,source,true);pages=clip.spatial;
            RigsPlayer.DefaultSpatial(pages);
            gpu=GpuFixture.Create(clip);target=GpuFixture.Target(true);tick=0;
        }
        [TearDown] public void Close(){
            gpu?.Dispose();source?.Dispose();
            if(target)GpuFixture.Release(target);
        }
        // The same order as the player: pages, plan, draw. A fixed clock at 72 Hz.
        void Step(float yaw,int frames=1,Action before=null){
            for(int i=0;i<frames;i++){
                pages.ReplayTime=++tick/72f;
                while(pages.DecodeNext(source)){}
                pages.Publish(gpu);
                before?.Invoke();
                last=GpuFixture.View(clip,Math.Max(50000,pages.TierBudget),true,0,yaw,4);
                pages.Observe(last);
                GpuFixture.Draw(gpu,last,target);
                Assert.LessOrEqual(pages.Selected,pages.Capacity);
            }
        }
        [Test] public void DetailArrivesAndFillsTheBudget(){
            Step(0,300);
            Assert.AreEqual(62500,pages.Capacity);
            Assert.AreEqual(62500,pages.TierBudget,"A still head gets the full budget");
            Assert.AreEqual(0,pages.Missing);
            Assert.Greater(pages.Loads,0);Assert.Greater(pages.Selected,50000);
            for(int eye=0;eye<2;eye++)Assert.Greater(GpuFixture.Lit(target,eye),1000);
        }
        // Motion sets splats aside for fades. They must not stay unused once the head rests.
        [Test] public void RestAfterATurnUsesTheWholeBudget([Values(0,57500)]int budget){
            pages.FixedBudget=budget;
            Step(0,400);
            int still=pages.Selected;
            for(int i=1;i<=180;i++)Step(2*i);
            Step(0,600);
            Assert.AreEqual(0,pages.Missing);
            Assert.Greater(pages.Selected,still-1000);
        }
        [Test] public void TurningLowersTheBudget(){
            Step(0,200);
            for(int i=0;i<240;i++){
                Step(2*i);
                Assert.That(pages.TierBudget,Is.InRange(50000,62500));
                if(i%24!=0)continue;
                var args=new uint[9];gpu.args.GetData(args);
                Assert.That(args[1]/2,Is.GreaterThan(0).And.LessThanOrEqualTo(62500));
            }
            Assert.Less(pages.TierBudget,62500);
            Step(478,400);
            Assert.AreEqual(62500,pages.TierBudget);
        }
        [Test] public void MissedFramesLowerTheBudget(){
            Step(0,300);
            pages.ReportGpuPressure();
            Step(0,10);
            Assert.AreEqual(50000,pages.TierBudget);
            Step(0,300);
            Assert.AreEqual(62500,pages.TierBudget);
        }
        [Test] public void FixedBudgetIgnoresMotionAndLoad(){
            pages.FixedBudget=400000;
            Step(0,100);
            for(int i=0;i<60;i++)Step(3*i,1,pages.ReportGpuPressure);
            Assert.AreEqual(62500,pages.TierBudget);
            pages.FixedBudget=55000;
            Step(0,40);
            Assert.AreEqual(55000,pages.TierBudget);
        }
        // A faster device draws more, and gives it back without dropping a fade or going over.
        [Test] public void TheCeilingMovesWhileLooking(){
            gpu.Dispose();source.Dispose();
            source=new RangeSource(TestArchives.SharedSpatial,default);
            clip=RigsClip.Open(null,source,true);pages=clip.spatial;
            pages.EnableResidency(200000);pages.EnableFlow();
            gpu=new RigsGpu(clip,RigsShaders.Shared.select,RigsShaders.Shared.splat,pages.Most,0);
            RigsPlayer.DefaultGpu(gpu);
            Assert.AreEqual(200000,gpu.capacity);
            Step(0,300);
            int small=pages.Selected;Assert.LessOrEqual(small,62500);
            pages.Ceiling=200000;
            Step(0,600);
            Assert.AreEqual(200000,pages.TierBudget);Assert.Greater(pages.Selected,small*3/2);Assert.AreEqual(0,pages.Missing);
            int cut=pages.Interrupted;
            pages.Ceiling=62500;
            Step(0,200);
            Assert.AreEqual(62500,pages.Capacity);Assert.LessOrEqual(pages.Selected,62500);
            Assert.AreEqual(cut,pages.Interrupted,"Detail fades out");
            for(int i=0;i<120;i++){pages.Ceiling=i%40<20?200000:62500;Step(3*i);}
        }
        [Test] public void EveryPriorityStaysWithinTheLimits(){
            foreach(DetailPriority priority in Enum.GetValues(typeof(DetailPriority))){
                pages.Priority=priority;
                Step(0,200);
                Assert.Greater(pages.Selected,50000,priority.ToString());
            }
        }
        [Test] public void LargeChunksSpreadOverFrames(){
            int most=0;
            for(int i=0;i<60;i++){int before=pages.Loads;Step(0);most=Math.Max(most,pages.Loads-before);}
            // The chunks here hold 1171 splats or more and a frame takes 4096.
            Assert.That(most,Is.InRange(1,3));
        }
        [Test] public void LookingAroundKeepsTheAccountsBalanced(){
            for(int i=0;i<400;i++)Step(3*i);
            Assert.AreEqual(pages.Resident,pages.Loads-pages.Evictions);
            Step(0,400);
            Assert.AreEqual(0,pages.Missing);
        }
        [Test] public void ChecksumMatchesTheDefinition(){
            var data=new byte[20000];new System.Random(5).NextBytes(data);Array.Fill(data,(byte)255,0,12000);
            uint a=1,b=0;
            foreach(byte v in data){a=(a+v)%65521;b=(b+a)%65521;}
            Assert.AreEqual(b<<16|a,SpatialCache.Adler(data));
        }
    }
}
