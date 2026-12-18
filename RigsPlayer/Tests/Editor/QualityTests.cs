using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace RigsV6.Tests
{
    public sealed class QualityTests
    {
        static float Load(AutoQuality a,float k)=>k*(4.2f*a.Current.scale*a.Current.scale/.27f+5.6f*a.Splats/62500f);

        [Test] public void StepsOnlyGoUp(){
            foreach(var table in new[]{AutoQuality.Movie,AutoQuality.Tree})
                for(int i=1;i<table.Length;i++){
                    Assert.GreaterOrEqual(table[i].scale,table[i-1].scale);
                    Assert.GreaterOrEqual(table[i].splats,table[i-1].splats);
                }
        }
        [Test] public void SettingsRemoveTheirPartOfTheTable(){
            var both=AutoQuality.Build(true,true,true,0,out int start);
            Assert.AreEqual(AutoQuality.Movie.Length,both.Length);Assert.AreEqual(4,start);
            var splats=AutoQuality.Build(true,true,false,0,out start);
            foreach(var s in splats)Assert.AreEqual(1f,s.scale);
            Assert.AreEqual(62500,splats[start].splats);
            var scale=AutoQuality.Build(true,false,true,90000,out start);
            foreach(var s in scale)Assert.AreEqual(90000,s.splats);
            Assert.AreEqual(.52f,scale[start].scale);
            Assert.AreEqual(1,AutoQuality.Build(false,false,false,50000,out _).Length);
        }
        // A simulated headset with noise. The viewer steps closer after 90 seconds.
        [Test] public void HoldsTheDisplayRate([Values(false,true)] bool timing,[Values(.5f,.8f,1f,1.15f,1.5f)] float load){
            var random=new System.Random(4);
            var auto=new AutoQuality(AutoQuality.Movie,4);
            int changes=0,late=0;
            for(double t=0;t<150;){
                float ms=Load(auto,t<90?load:load*1.35f)*(1+.04f*(float)(random.NextDouble()*2-1));
                float fps=Mathf.Min(72,1000f/Mathf.Max(ms+.4f,1));
                t+=36/fps;
                for(int k=0;k<36;k++)auto.Glide();
                bool changed=auto.Decide(t,fps,timing?ms:0,72);
                if(t>30&&t<90&&changed)changes++;
                if(t>30&&!(t>90&&t<96)&&fps<70&&auto.Level>0)late++;
            }
            Assert.LessOrEqual(changes,6,"Quality oscillates");
            Assert.LessOrEqual(late,timing?3:12,"Quality misses frames");
        }
        [Test] public void RenderScaleReturnsToTheProjectValue(){
            var urp=GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            if(!urp)Assert.Ignore("Needs a URP asset");
            float before=urp.renderScale;object a=new object(),b=new object();
            PipelineScale.Claim(a,before*.5f);PipelineScale.Claim(b,before*.8f);
            Assert.AreEqual(before*.5f,urp.renderScale,1e-4f);
            PipelineScale.Release(a);
            Assert.AreEqual(before*.8f,urp.renderScale,1e-4f);
            PipelineScale.Release(b);PipelineScale.Release(b);
            Assert.AreEqual(before,urp.renderScale,1e-4f);
        }
    }
}
