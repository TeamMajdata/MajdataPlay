#nullable enable
#if GODOT_PC
using Godot;
using MajdataPlay.IO;
using MajdataPlay.Scenes.Game;

namespace MajdataPlay.GodotPlayer
{
    /// <summary>Binds the Unity scene light cues to the original cabinet programs and protocol devices.</summary>
    internal sealed class CabinetLights
    {
        /// <summary>Source screen colors in the order supplied by IOManager.</summary>
        private readonly Color _white, _red, _green, _blue, _yellow, _black;

        /// <summary>Reads Unity's color constants from the exported input root.</summary>
        /// <param name="source">The converted IOManager.</param>
        internal CabinetLights(Node source)
        {
            var colors = source.GetMeta("cabinetColors").AsColorArray();
            _white = colors[0];
            _red = colors[1];
            _green = colors[2];
            _blue = colors[3];
            _yellow = colors[4];
            _black = colors[5];
        }

        /// <summary>Applies the initial light cues from the corresponding source scene managers.</summary>
        /// <param name="scene">Current scene identifier.</param>
        /// <param name="root">The exported scene root containing the gameplay palette.</param>
        internal void Enter(MajScenes scene, Node root)
        {
            switch (scene)
            {
                case MajScenes.Game:
                case MajScenes.View:
                    CabinetLed.SetAllLight(_black);
                    CabinetLed.SetSineFunc(0, _green, 1000);
                    break;
                case MajScenes.TotalResult:
                case MajScenes.Title:
                case MajScenes.Result:
                    CabinetLed.SetAllLight(_white);
                    break;
                case MajScenes.List:
                    CabinetLed.SetButtonLight(_green, 3);
                    CabinetLed.SetButtonLight(_red, 4);
                    CabinetLed.SetButtonLight(_blue, 2);
                    CabinetLed.SetButtonLight(_blue, 5);
                    CabinetLed.SetButtonLight(_yellow, 6);
                    CabinetLed.SetButtonLight(_yellow, 1);
                    break;
                case MajScenes.SortFind:
                case MajScenes.Practice:
                case MajScenes.Setting:
                    CabinetLed.SetAllLight(scene == MajScenes.SortFind ? _black : _white);
                    CabinetLed.SetButtonLight(_green, 3);
                    CabinetLed.SetButtonLight(_red, 4);
                    if (scene == MajScenes.Setting)
                    {
                        CabinetLed.SetButtonLight(_blue, 2);
                        CabinetLed.SetButtonLight(_blue, 5);
                        CabinetLed.SetButtonLight(_blue, 0);
                        CabinetLed.SetButtonLight(_blue, 7);
                    }
                    break;
            }
        }

        /// <summary>Applies the eight download steps from GamePlayManager.LedRingLoadingUpdate.</summary>
        /// <param name="percent">Completed fraction of this download.</param>
        /// <param name="lastPercent">Previously displayed fraction.</param>
        internal void Loading(float percent, float lastPercent)
        {
            var progress = (int)(8 * percent);
            var lastProgress = (int)(8 * lastPercent);
            if (progress == lastProgress)
            {
                return;
            }
            CabinetLed.SetAllLight(_black);
            if (progress == 0)
            {
                CabinetLed.SetSineFunc(0, _green, 1000);
                return;
            }
            else if (progress == 8)
            {
                CabinetLed.SetAllLight(_green);
                return;
            }
            for (var i = 0; i < progress; i++)
            {
                CabinetLed.SetButtonLight(_green, i);
            }
            CabinetLed.SetSineFunc(progress, _green, 1000);
        }

        /// <summary>Ends the progress animation as soon as the chart is playable.</summary>
        /// <param name="ready">Whether preparation succeeded.</param>
        internal void Prepared(bool ready)
        {
            CabinetLed.SetAllLight(ready ? _white : _red);
        }

        /// <summary>Applies the original full combo or all perfect light program.</summary>
        /// <param name="state">The round's completed combo award.</param>
        internal void Combo(ComboState state)
        {
            var color = state switch
            {
                ComboState.APPlus => _yellow,
                ComboState.AP => _red,
                _ => _green
            };
            CabinetLed.SetAllLightSineFunc(color, 2000);
        }

        /// <summary>Lights A4 after the source total-results delay has elapsed.</summary>
        internal void ConfirmCourse()
        {
            CabinetLed.SetButtonLight(_green, 3);
        }

        /// <summary>Lights the favorite key at the end of the initial result animation.</summary>
        internal void InitializeResult()
        {
            CabinetLed.SetButtonLight(_yellow, 4);
        }

        /// <summary>Lights the advance key after scores and recording have settled.</summary>
        internal void ConfirmResult()
        {
            CabinetLed.SetButtonLight(_green, 3);
        }
    }
}
#endif
