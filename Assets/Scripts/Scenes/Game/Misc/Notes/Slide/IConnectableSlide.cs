using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
#if GODOT
using Quaternion = Godot.Quaternion;
#else
using UnityEngine;
#endif

namespace MajdataPlay.Scenes.Game.Notes.Slide
{
    public interface IConnectableSlide : IStatefulNote
    {
        ConnSlideInfo ConnectInfo { get; }
#if !GODOT
        GameObject GameObject { get; }
#endif
        bool IsEnded { get; }
        /// <summary>
        /// If all judgment areas have been completed, return True, otherwise False
        /// </summary>
        bool IsFinished { get; }
        /// <summary>
        /// If there is 1 unfinished judgment area left in the judgment queue, return True
        /// </summary>
        bool IsPendingFinish { get; }
        /// <summary>
        /// Returns the number of unfinished judgment areas in the judgment queue
        /// </summary>
        int QueueRemaining { get; }
        Quaternion FinalStarAngle { get; }
        /// <summary>
        /// Connection Slide
        /// <para>Force finish this Slide</para>
        /// </summary>
        void ForceFinish();
        void End();
    }
}
