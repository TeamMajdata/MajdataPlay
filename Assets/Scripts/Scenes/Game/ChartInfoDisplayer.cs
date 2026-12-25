#if GODOT
using Godot;
using MajdataPlay.GodotPlayer;
using Sprite = Godot.Texture2D;
#else
using Cysharp.Threading.Tasks;
using MajdataPlay.Utils;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using TMPro;
using Unity.VisualScripting;
using UnityEngine;
using UnityEngine.Serialization;
using UnityEngine.UI;
#endif

#nullable enable
namespace MajdataPlay.Scenes.Game
{
#if GODOT
    /// <summary>Renders the selected chart and cover on the source sub-display.</summary>
    internal sealed class ChartInfoDisplayer
    {
        /// <summary>Original song metadata labels.</summary>
        private readonly SceneText title, artist, designer, level;

        /// <summary>Original jacket texture rectangle.</summary>
        private readonly SceneImage coverImg;

        /// <summary>Source loading spinner associated with the cover request.</summary>
        private readonly Control _loadingObj;

        /// <summary>Binds the original serialized children to their exported counterparts.</summary>
        /// <param name="panel">The converted ChartInfo panel.</param>
        internal ChartInfoDisplayer(Control panel)
        {
            title = new SceneText(panel.GetNode<Label>("Metadata/Title"));
            artist = new SceneText(panel.GetNode<Label>("Metadata/Artist"));
            designer = new SceneText(panel.GetNode<Label>("Metadata/Designer"));
            var cover = panel.GetNode<Control>("EmbeddedSongCoverDisplayer");
            level = new SceneText(cover.GetNode<Label>("LevelCircle/Level"));
            coverImg = new SceneImage(cover.GetNode<TextureRect>("CoverImage"));
            coverImg.sprite = SceneSprites.White;
            _loadingObj = panel.GetNode<Control>("LoadingPrefab");
        }
#else
    public class ChartInfoDisplayer: MonoBehaviour
    {
        public TextMeshProUGUI title = null!;
        public TextMeshProUGUI artist = null!;
        public TextMeshProUGUI designer = null!;
        public TextMeshProUGUI level = null!;

        public Image coverImg = null!;

        [SerializeField]
        [FormerlySerializedAs("loadingObj")]
        GameObject _loadingObj = null!;

#endif
        public void SetMetadata(ISongDetail songDetail, ChartLevel currentLevel)
        {
            title.text = songDetail.Title;
            artist.text = songDetail.Artist;
            designer.text = songDetail.Designers[(int)currentLevel];
            level.text = songDetail.Levels[(int)currentLevel];
        }
        /// <summary>Displays a jacket or clears the loading state for a chart without one.</summary>
        /// <param name="cover">Loaded chart cover when available.</param>
        public void SetCover(Sprite? cover)
        {
            coverImg.sprite = cover;
            _loadingObj.SetActive(false);
        }
    }
}
