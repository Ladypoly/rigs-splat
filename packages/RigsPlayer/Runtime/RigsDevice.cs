using System.Text.RegularExpressions;
using UnityEngine;

namespace RigsV6
{
    // Picks where automatic quality starts and how far it may go. The measured frame rate decides the rest.
    internal static class RigsDevice
    {
        internal enum Kind{Headset,FastHeadset,Desktop}
        // The chip decides, not the operating system: a PC build can run on a headset too.
        internal static Kind Detect(bool mobile,string gpu){
            var m=Regex.Match(gpu??"",@"Adreno\D*(\d{3})(?!\d)");
            if(m.Success)return int.Parse(m.Groups[1].Value)>=730?Kind.FastHeadset:Kind.Headset;
            return mobile?Kind.Headset:Kind.Desktop;
        }
        static Kind? kind;
        internal static Kind Current=>kind??=Detect(Application.isMobilePlatform,SystemInfo.graphicsDeviceName);
        // Splats that the buffers of a spatial scan hold.
        internal static int Most=>Current==Kind.Desktop?400000:Current==Kind.FastHeadset?150000:100000;
    }
}
