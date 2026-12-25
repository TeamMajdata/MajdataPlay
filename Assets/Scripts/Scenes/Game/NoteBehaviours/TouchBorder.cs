using MajdataPlay.Collections;
using MajdataPlay.Scenes.Game.Utils;
using MajdataPlay.IO;
using MajdataPlay.Utils;
using System.Collections.Generic;
#if GODOT
using MajdataPlay.GodotPlayer;
using Sprite = Godot.Texture2D;
#else
using UnityEngine;
#endif

#nullable enable
namespace MajdataPlay.Scenes.Game.Notes.Behaviours
{
#if GODOT
    internal sealed class TouchBorder
#else
    public class TouchBorder : MonoBehaviour
#endif
    {
        public SensorArea AreaPosition { get; set; } = SensorArea.C;

        List<NoteRegister> queue = new(64);

#if GODOT
        /// <summary>Second contact in the original per-sensor queue.</summary>
        private readonly NoteSprite _twoRenderer = new();

        /// <summary>Third contact in the original per-sensor queue.</summary>
        private readonly NoteSprite _threeRenderer = new();

        /// <summary>Default stacked outlines.</summary>
        private readonly Sprite?[] _normal = new Sprite?[2];

        /// <summary>Simultaneous stacked outlines.</summary>
        private readonly Sprite?[] _each = new Sprite?[2];

        /// <summary>Break stacked outlines.</summary>
        private readonly Sprite?[] _break = new Sprite?[2];

        /// <summary>Gets the corresponding playfield renderer.</summary>
        internal NoteSprite Two => _twoRenderer;

        /// <summary>Gets the optional third contact renderer.</summary>
        internal NoteSprite Three => _threeRenderer;

        /// <summary>Gets the source position in Unity units.</summary>
        internal Godot.Vector3 Position { get; private set; }

        /// <summary>Gets the source border scale.</summary>
        internal float Scale => USERSETTING_TOUCH_SCALE;
#else
        GameObject _two = null!, _three = null!;
        SpriteRenderer _twoRenderer = null!, _threeRenderer = null!;
        Sprite[] _normal = new Sprite[2];
        Sprite[] _each = new Sprite[2];
        Sprite[] _break = new Sprite[2];

#endif
        readonly float USERSETTING_TOUCH_SCALE = MajEnv.UserSettings?.Display.TouchScale ?? 1;
#if GODOT
        /// <summary>Resolves the area, scale and textures once when the playfield opens.</summary>
        internal void Start()
#else
        void Start()
#endif
        {
            var index = AreaPosition.GetIndex();
            var area = AreaPosition.GetGroup() switch
            {
                SensorGroup.A => 'A',
                SensorGroup.B => 'B',
                SensorGroup.D => 'D',
                SensorGroup.E => 'E',
                _ => 'C',
            };
            var pos = NoteHelper.GetTouchAreaPosition(index, area);
#if GODOT
            Position = pos;
#else
            NoteHelper.Sorting.SetPosition(transform, pos);
            var scale = transform.localScale;
            transform.localScale = new Vector3(scale.x * USERSETTING_TOUCH_SCALE, scale.y * USERSETTING_TOUCH_SCALE, 1f);
            _two = transform.GetChild(0).gameObject;
            _three = transform.GetChild(1).gameObject;
            _twoRenderer = _two.GetComponent<SpriteRenderer>();
            _threeRenderer = _three.GetComponent<SpriteRenderer>();
            NoteHelper.Sorting.Apply(_twoRenderer, NoteHelper.Sorting.NoteLayer.Touch);
            NoteHelper.Sorting.Apply(_threeRenderer, NoteHelper.Sorting.NoteLayer.Touch);
#endif
            var skin = MajInstances.SkinManager.GetTouchSkin();
            skin.Border_Normal.CopyTo(_normal);
            skin.Border_Each.CopyTo(_each);
            skin.Border_Break.CopyTo(_break);

            _twoRenderer.sprite = _normal[0];
            _threeRenderer.sprite = _normal[1];

            _twoRenderer.enabled = false;
            _threeRenderer.enabled = false;

#if !GODOT
            _two.SetActive(true);
            _three.SetActive(true);
#endif
        }
        public void Add(bool isBreak, bool isEach)
        {
            var register = new NoteRegister()
            {
                IsBreak = isBreak,
                IsEach = isEach
            };
            queue.Add(register);
            Refresh();
        }
        public void Remove()
        {
            if (!queue.IsEmpty())
            {
                queue.RemoveAt(0);
            }
            Refresh();
        }
        internal void Clear()
        {
            queue.Clear();
            Refresh();
        }
        void Refresh()
        {
            if (queue.Count < 2)
            {
                _twoRenderer.enabled = false;
                _threeRenderer.enabled = false;
                return;
            }

            var first = queue[1];
            NoteRegister? second = null;
            if (queue.Count > 2)
            {
                second = queue[2];
            }

            _twoRenderer.enabled = true;
            if (first.IsBreak)
            {
                _twoRenderer.sprite = _break[0];
            }
            else if (first.IsEach)
            {
                _twoRenderer.sprite = _each[0];
            }
            else
            {
                _twoRenderer.sprite = _normal[0];
            }

            if (second is not null)
            {
                var _second = (NoteRegister)second;
                _threeRenderer.enabled = true;
                if (_second.IsBreak)
                {
                    _threeRenderer.sprite = _break[1];
                }
                else if (_second.IsEach)
                {
                    _threeRenderer.sprite = _each[1];
                }
                else
                {
                    _threeRenderer.sprite = _normal[1];
                }
            }
            else
            {
                _threeRenderer.enabled = false;
            }

        }
        struct NoteRegister
        {
            public bool IsBreak { get; set; }
            public bool IsEach { get; set; }
        }
    }
}
