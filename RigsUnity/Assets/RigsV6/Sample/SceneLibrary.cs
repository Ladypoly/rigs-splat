using System;
using System.IO;
using System.Collections.Generic;
using UnityEngine;

namespace RigsV6
{
    // Use the app's shared USB media directory. Never request all-files access.
    internal static class SceneLibrary
    {
        static string folder;
        internal static string Folder=>folder??=OpenFolder();
        static string OpenFolder(){
#if UNITY_ANDROID && !UNITY_EDITOR
            try{
                using var unity=new AndroidJavaClass("com.unity3d.player.UnityPlayer");
                using var activity=unity.GetStatic<AndroidJavaObject>("currentActivity");
                using var env=new AndroidJavaClass("android.os.Environment");
                using var volume=env.CallStatic<AndroidJavaObject>("getExternalStorageDirectory");
                string root=volume.Call<string>("getAbsolutePath");
                var path=Path.Combine(root,"Android","media",Application.identifier,"RIGS");
                Directory.CreateDirectory(path);
                Debug.Log("RIGS scene folder "+path);
                return path;
            }catch(Exception e){Debug.LogWarning("RIGS media folder unavailable "+e.Message);}
#endif
            return Directory.CreateDirectory(Path.Combine(Application.persistentDataPath,"RIGS")).FullName;
        }
        internal static string FileFor(int id){
            string name=RigsTestHarness.Files[id],path=Path.Combine(Folder,name);
            if(File.Exists(Full(path)))return Full(path);
            return File.Exists(path)?path:Path.Combine(Application.persistentDataPath,name);
        }
        // A complete movie named "clip-full.rigs" replaces the reduced "clip.rigs" beside it.
        const string FullSuffix="-full.rigs";
        static string Full(string path)=>path.Substring(0,path.Length-5)+FullSuffix;
        internal static string Preferred(string path)=>File.Exists(Full(path))?Full(path):path;
        internal static List<string> Discover(string directory){
            var paths=new List<string>();
            try{
                foreach(var path in Directory.EnumerateFiles(directory)){
                    if(!path.EndsWith(".rigs",StringComparison.OrdinalIgnoreCase))continue;
                    string leaf=Path.GetFileName(path);
                    if(leaf.StartsWith(".")||Array.Exists(HausMenu.Scenes,id=>leaf==RigsTestHarness.Files[id]||leaf==Full(RigsTestHarness.Files[id])))continue;
                    paths.Add(path);
                }
            }catch(Exception e){Debug.LogWarning("RIGS folder read failed "+e.Message);}
            paths.Sort(StringComparer.OrdinalIgnoreCase);
            return paths;
        }
        [Serializable] sealed class Profile { public string profile; }
        // Only identify the playback path. The stream decoder still validates the complete archive.
        internal static int Preset(string path){
            try{
                using var reader=new BinaryReader(File.OpenRead(path));
                if(reader.ReadUInt32()!=0x36534752)return -1;
                int size=reader.ReadInt32();
                if(size<=0||size>8388608||size+12L>reader.BaseStream.Length)return -1;
                reader.ReadUInt32();
                var h=JsonUtility.FromJson<Profile>(System.Text.Encoding.UTF8.GetString(reader.ReadBytes(size)));
                switch(h.profile){
                    case "spatial-gs-1":return RigsTestHarness.LionessFlow;
                    case "static-gs-1":return 5;
                    case "frame-gs-1":case "anim-1":case "mint-gs-1":return 16;
                    case null:case "":return 3;
                    default:return -1;
                }
            }catch(Exception e){Debug.LogWarning("RIGS cannot open file "+e.Message);return -1;}
        }
    }
}
