using System;
using System.IO;
using System.Security.Cryptography;
using UnityEditor;
using UnityEngine;
namespace RigsV6.Editor
{
    public static partial class Checks
    {
        public const string Root="Packages/com.sidequest.creator-sdk.rigs-player/Runtime/Shaders/";
        public const string Sample="Assets/Sample/Perch-v6.bytes";
        public const string Out="../outputs/UnityV6/";
        public static void Validate(){
            var cs=AssetDatabase.LoadAssetAtPath<ComputeShader>(Root+"Select.compute");
            var shader=AssetDatabase.LoadAssetAtPath<Shader>(Root+"Splat.shader");
            foreach(var m in ShaderUtil.GetComputeShaderMessages(cs))Debug.Log("RIGS compute "+m.severity+" "+m.line+" "+m.message);
            foreach(var m in ShaderUtil.GetShaderMessages(shader))Debug.Log("RIGS shader "+m.severity+" "+m.line+" "+m.message);
            var d=RigsClip.Decode(File.ReadAllBytes(Sample),true);
            using var sha=SHA256.Create();
            using var writer=new StreamWriter(Out+"poses.txt");
            foreach(var v in d.poses){
                byte[] a=new byte[v.Length*4];Buffer.BlockCopy(v,0,a,0,a.Length);
                writer.WriteLine(BitConverter.ToString(sha.ComputeHash(a)).Replace("-","").ToLowerInvariant());
            }
            Debug.Log("RIGS validated "+d.poses.Length+" poses "+d.Groups+" groups "+d.records.Length/9+" records");
        }
    }
}
