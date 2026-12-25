using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

#nullable enable
namespace MajdataPlay
{
    public enum MajScenes
    {
        Init,
        Title,
        Login,
        Calibrator,
        List,
        Game,
        Result,
        Setting,
        SortFind,
        TotalResult,
        /// <summary>The practice range selection scene.</summary>
        Practice,
        View,
        Test,
        Empty,
#if GODOT
        /// <summary>The slide test scene, which the Unity editor loads by its path instead of its name.</summary>
        SlideTest,
#endif
    }
}
