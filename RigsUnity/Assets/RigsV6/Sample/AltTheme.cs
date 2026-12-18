using UnityEngine;

namespace RigsV6
{
    // Colours and files from https://altvr.app/branding
    internal static class AltTheme
    {
        internal static readonly Color32 Panel=new Color32(0x1B,0x1B,0x1B,255),Head=new Color32(0x30,0x30,0x30,255),
            Deep=new Color32(0x14,0x14,0x14,255),Chip=new Color32(0x3D,0x3D,0x3D,255),
            Porcelain=new Color32(255,255,255,255),Grey=new Color32(0xC4,0xC4,0xC4,255),Outline=new Color32(255,255,255,184),
            Teal=new Color32(0x2A,0xA2,0xA6,255),TealBright=new Color32(0x28,0xC5,0xCA,255),TealFill=new Color32(0x1C,0x80,0x84,255);
        // Varela Round for sentences, Montserrat for labels in capitals, and the white logo as supplied.
        internal static Font Text()=>Resources.Load<Font>("AltVR/VarelaRound-Regular")??Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        internal static Font Label()=>Resources.Load<Font>("AltVR/Montserrat-SemiBold")??Text();
        internal static Texture2D Logo()=>Resources.Load<Texture2D>("AltVR/altspacevr-horizontal-white");
    }
}
