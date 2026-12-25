using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
#if GODOT
using Color = MajdataPlay.GodotPlayer.LedColor;
#else
using UnityEngine;
#endif

namespace MajdataPlay.IO;
public interface ILedUpdateFunction
{
    Color Current { get; }

    void Update(float deltaMs);
    void Reset();
}
