using System;
using System.IO;
using NUnit.Framework;

namespace RigsV6.Tests
{
    public sealed class FormatTests
    {
        static RigsClip Read(byte[] file,bool dense=true)=>RigsClip.Open(null,new RangeSource(file,default),dense);
        static int Payload(byte[] file)=>12+BitConverter.ToInt32(file,4);

        [TestCase(5000,0)] [TestCase(50000,9)] [TestCase(120000,24)] [TestCase(230000,45)]
        public void StillScansHaveTwoTiers(int source,int rest){
            var file=TestArchives.Static(source,rest);
            foreach(bool dense in new[]{true,false}){
                var clip=Read(file,dense);
                Assert.IsTrue(clip.IsStatic&&!clip.Movie);
                Assert.AreEqual(Math.Min(dense?200000:50000,source),clip.info.count);
                Assert.IsTrue(clip.records.AsSpan().SequenceEqual(RigsClip.Decode(file,dense).records));
            }
        }
        [Test] public void ProfilesAreRecognised(){
            Assert.IsNotNull(Read(TestArchives.SharedSpatial).spatial);
            Assert.IsTrue(Read(TestArchives.Frames()).Movie);
            Assert.IsNotNull(Read(TestArchives.Curves()).animated);
            // Archives made before the profile was renamed.
            Assert.IsNotNull(Read(TestArchives.Curves(profile:"mint-gs-1")).animated);
            var surface=Read(TestArchives.Surface());
            Assert.IsFalse(surface.IsStatic);Assert.AreEqual(64,surface.Groups);
        }
        [Test] public void MoviesLoadAPrefix(){
            var file=TestArchives.Curves(60000);
            Assert.AreEqual(60000,RigsClip.Open(null,new RangeSource(file,default),false).animated.Budget);
            Assert.AreEqual(40000,RigsClip.Open(null,new RangeSource(file,default),false,40000).animated.Budget);
        }
        [Test] public void DamagedFilesAreRejected(){
            foreach(var file in new[]{TestArchives.Static(),TestArchives.SharedSpatial,TestArchives.Frames(),TestArchives.Curves(),TestArchives.Surface()}){
                foreach(int at in new[]{0,8,30}){
                    var copy=(byte[])file.Clone();copy[at]^=1;
                    Assert.Throws<InvalidDataException>(()=>Read(copy),"byte "+at);
                }
                var shorter=new byte[file.Length-1];Array.Copy(file,shorter,shorter.Length);
                Assert.Throws<InvalidDataException>(()=>Read(shorter),"cut short");
            }
            // The compressed blocks carry their own checksum.
            foreach(var file in new[]{TestArchives.Static(5000),TestArchives.Surface()}){
                var copy=(byte[])file.Clone();
                copy[Payload(file)+Read(file).info.sizes[0]-1]^=1;
                Assert.Throws<InvalidDataException>(()=>Read(copy));
            }
        }
        [Test] public void SurfaceFramesFollowTheirKeyframes(){
            var all=RigsClip.Decode(TestArchives.Surface(),true);
            for(int t=0;t<9;t++)Assert.IsNotNull(all.poses[t]);
            // Halfway between two keyframes a vertex is halfway.
            int Depth(int t)=>(int)(all.poses[t][2*288]>>16);
            Assert.AreEqual((Depth(0)+Depth(4))/2,Depth(2),1);Assert.Greater(Depth(4),Depth(0));
        }
    }
}
