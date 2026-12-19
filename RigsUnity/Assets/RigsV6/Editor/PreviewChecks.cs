using System;
using System.IO;
using UnityEngine;
namespace RigsV6.Editor
{
    // Pictures of finished archives from fixed views, to compare two encodings of one scan.
    // RIGS_PREVIEW holds archive paths separated by semicolons. Each gets <name>-view0.png to -view6.png beside it.
    public static partial class Checks
    {
        public static void PreviewFiles(){
            foreach(var path in Environment.GetEnvironmentVariable("RIGS_PREVIEW").Split(';')){
                using var image=new ConvertPreview(Path.GetFullPath(path));
                for(int view=0;view<7;view++){
                    // Four views from outside, a quarter turn apart, then three from the middle.
                    if(view==4)image.Inside();
                    else if(view>0)image.Turn(new Vector2(360,0));
                    int n=0;for(;n<2400&&(image.Busy||n<90);n++)image.Step();
                    Require(!image.Busy,"preview did not settle");
                    var tex=new Texture2D(750,824,TextureFormat.RGB24,false);var old=RenderTexture.active;
                    RenderTexture.active=image.image;tex.ReadPixels(new Rect(0,0,750,824),0,0);tex.Apply();RenderTexture.active=old;
                    File.WriteAllBytes(Path.ChangeExtension(path,null)+"-view"+view+".png",tex.EncodeToPNG());UnityEngine.Object.DestroyImmediate(tex);
                    Debug.Log($"RIGS preview {Path.GetFileName(path)} view {view} frames={n} selected={image.Selected}");
                }
            }
            Debug.Log("RIGS preview files passed");
        }
    }
}
