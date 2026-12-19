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
        // Compact pages hold the same splats with fewer bits. Every value must come back close to the original.
        [TestCase(5000,0,false)] [TestCase(50001,9,false)] [TestCase(70000,24,false)] [TestCase(60000,45,false)]
        [TestCase(5000,9,true)] [TestCase(70000,24,true)] [TestCase(60000,45,true)]
        public void CompactPagesKeepTheSplats(int source,int rest,bool shared){
            var plain=Read(TestArchives.Static(source,rest,varied:true)).records;
            var compact=Read(TestArchives.Static(source,rest,compact:true,varied:true,shared:shared)).records;
            Assert.AreEqual(plain.Length,compact.Length);
            int words=9+(rest+1)/2;
            float F(uint[] r,int at)=>BitConverter.Int32BitsToSingle(unchecked((int)r[at]));
            float H(uint[] r,int at,int k)=>UnityEngine.Mathf.HalfToFloat((ushort)(r[at+k/2]>>(16*(k&1))));
            float Q(uint[] r,int at,int k)=>(short)(r[at+3+k/2]>>(16*(k&1)))/32767f;
            double worstTurn=0;
            for(int i=0;i<plain.Length/words;i++){
                int d=i*words;
                for(int k=0;k<3;k++)Assert.AreEqual(F(plain,d+k),F(compact,d+k),2e-4f,"position");
                double dot=0,a=0,b=0;for(int k=0;k<4;k++){dot+=Q(plain,d,k)*Q(compact,d,k);a+=Q(plain,d,k)*Q(plain,d,k);b+=Q(compact,d,k)*Q(compact,d,k);}
                dot/=Math.Sqrt(a*b);
                worstTurn=Math.Max(worstTurn,2*Math.Acos(Math.Min(1,Math.Abs(dot)))*180/Math.PI);
                for(int k=10;k<13;k++)Assert.AreEqual(H(plain,d,k),H(compact,d,k),.003f,"scale");
                Assert.AreEqual(H(plain,d,13),H(compact,d,13),.003f,"opacity");
                for(int k=14;k<17;k++)Assert.AreEqual(H(plain,d,k),H(compact,d,k),.005f,"colour");
                Assert.AreEqual(0,H(compact,d,17));
                for(int k=0;k<rest;k++)Assert.AreEqual(H(plain,d,18+k),H(compact,d,18+k),.002f,"harmonics");
            }
            Assert.Less(worstTurn,.3);
        }
        [TestCase(false)] [TestCase(true)] public void CompactSpatialScansOpen(bool shared){
            var plain=Read(TestArchives.SharedSpatial);var compact=Read(TestArchives.Spatial(true,shared));
            Assert.IsNotNull(compact.spatial);Assert.AreEqual(plain.records.Length,compact.records.Length);
            for(int i=0;i<50000;i++)for(int k=0;k<3;k++)
                Assert.AreEqual(BitConverter.Int32BitsToSingle(unchecked((int)plain.records[i*21+k])),BitConverter.Int32BitsToSingle(unchecked((int)compact.records[i*21+k])),2e-4f);
            // The checksum of the first page.
            var copy=TestArchives.Spatial(true,shared);copy[Payload(copy)+compact.info.sizes[0]-1]^=1;
            Assert.Throws<InvalidDataException>(()=>Read(copy));
        }
        // A palette archive without its palette, or with a splat that names an entry past the end, is refused.
        [Test] public void BrokenPalettesAreRefused(){
            string Text(byte[] file)=>System.Text.Encoding.UTF8.GetString(file,12,BitConverter.ToInt32(file,4));
            byte[] With(byte[] file,Func<string,string> change){
                var meta=System.Text.Encoding.UTF8.GetBytes(change(Text(file)));int old=BitConverter.ToInt32(file,4);
                var made=new byte[12+meta.Length+file.Length-12-old];
                Buffer.BlockCopy(file,0,made,0,4);Buffer.BlockCopy(BitConverter.GetBytes(meta.Length),0,made,4,4);
                Buffer.BlockCopy(BitConverter.GetBytes(TestArchives.Crc(meta)),0,made,8,4);
                Buffer.BlockCopy(meta,0,made,12,meta.Length);Buffer.BlockCopy(file,12+old,made,12+meta.Length,file.Length-12-old);
                return made;
            }
            var good=TestArchives.Static(5000,9,varied:true,shared:true);
            Assert.DoesNotThrow(()=>Read(With(good,t=>t)));
            Assert.Throws<InvalidDataException>(()=>Read(With(good,t=>t.Replace("\"count\":1000","\"count\":999"))));
            Assert.Throws<InvalidDataException>(()=>Read(With(good,t=>t.Replace("\"data\":\"","\"data\":\"!"))));
            Assert.Throws<InvalidDataException>(()=>Read(With(TestArchives.Static(5000,9,compact:true,varied:true),t=>t.Replace("zlib-quant-1","zlib-quant-2"))));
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
