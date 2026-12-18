using System;
using UnityEngine;
namespace RigsV6.Convert
{
    // A project that has the RIGS player sets ConvertWindow.Preview to show the finished archive in the window.
    public interface IConvertPreview : IDisposable
    {
        Texture Image{get;}
        bool Busy{get;}
        int Selected{get;}
        void Step();
        void Outside();
        void Inside();
        void Turn(Vector2 d);
        void Pan(Vector2 d);
        void Zoom(float d);
    }
}
