using MajdataPlay.Collections;
using MajdataPlay.Extensions;
using MajdataPlay.IO;
using MajdataPlay.Utils;
using System;
#if !GODOT
using TMPro;
using UnityEngine;
#endif
#nullable enable
namespace MajdataPlay.Scenes.Test
{
#if GODOT
    /// <summary>Drives the original test page logic using the exported cabinet mesh and label objects.</summary>
    internal sealed class IOListener
#else
    internal class IOListener : MajComponent
#endif
    {
        public static string NextScene { get; set; } = "List";


        bool _exitFlag = false;
        bool _exitRequested = false;
        float _testBtnPressTime = 0f;
        TestPages _currentPage = TestPages.Sensor;

#if GODOT
        /// <summary>Converted service page groups in the original scene order.</summary>
        private readonly Godot.Node2D[] _pages;

        /// <summary>Projected meshes indexed by raw sensor number, preserving both center contacts.</summary>
        private readonly Godot.Polygon2D[] _materials;

        /// <summary>Source text mesh objects that show button states.</summary>
        private readonly GodotPlayer.SceneText[] _btnStateTexts;

        /// <summary>Binds the source groups to the service page controller.</summary>
        /// <param name="objects">The original IOListener transform.</param>
        internal IOListener(Godot.Node2D objects)
        {
            _pages = new Godot.Node2D[objects.GetChildCount()];
            for (var i = 0; i < _pages.Length; i++)
            {
                _pages[i] = objects.GetChild<Godot.Node2D>(i);
            }
            _materials = new Godot.Polygon2D[_pages[0].GetChildCount()];
            for (var i = 0; i < _materials.Length; i++)
            {
                _materials[i] = _pages[0].GetChild<Godot.Polygon2D>(i);
            }
            _btnStateTexts = new GodotPlayer.SceneText[_pages[3].GetChildCount()];
            for (var i = 0; i < _btnStateTexts.Length; i++)
            {
                _btnStateTexts[i] = new GodotPlayer.SceneText(_pages[3].GetChild<Godot.Label>(i));
            }
        }

        /// <summary>Applies one published input frame to the active service page.</summary>
        internal void Update()
#else
        GameObject _sensorParent;
        GameObject _sensorTextParent;
        GameObject _btnParent;
        GameObject _btnStateTextParent;

        readonly GameObject[] _btnObjects = new GameObject[12];
        readonly GameObject[] _btnStateObjects = new GameObject[12];
        readonly TextMeshPro[] _btnTexts = new TextMeshPro[12];
        readonly TextMeshPro[] _btnStateTexts = new TextMeshPro[12];

        readonly GameObject[] _sensorObjects = new GameObject[35];
        readonly Material[] _materials = new Material[35];
        readonly MeshRenderer[] _meshRenderers = new MeshRenderer[35];
        protected override void Awake()
        {
            base.Awake();
            _sensorParent = transform.GetChild(0).gameObject;
            _sensorTextParent = transform.GetChild(1).gameObject;
            _btnParent = transform.GetChild(2).gameObject;
            _btnStateTextParent = transform.GetChild(3).gameObject;
            for (var i = 0; i < _sensorParent.transform.childCount; i++)
            {
                var child = _sensorParent.transform.GetChild(i);
                _sensorObjects[i] = child.gameObject;
                _materials[i] = new Material(Shader.Find("Sprites/Default"));
                _meshRenderers[i] = child.GetComponent<MeshRenderer>();
                _meshRenderers[i].material = _materials[i];
                _materials[i].color = Color.blue;
            }
            for (var i = 0; i < _btnParent.transform.childCount; i++)
            {
                var child = _btnParent.transform.GetChild(i);
                var stateChild = _btnStateTextParent.transform.GetChild(i);
                _btnObjects[i] = child.gameObject;
                _btnStateObjects[i] = stateChild.gameObject;
                _btnTexts[i] = child.GetComponent<TextMeshPro>();
                _btnStateTexts[i] = stateChild.GetComponent<TextMeshPro>();
            }
            MajInstances.BackgroundVideo.Hide();
        }
        void Update()
#endif
        {
            if (_exitFlag)
            {
                return;
            }
            switch (_currentPage)
            {
                case TestPages.Sensor:
                    SensorPageUpdate();
                    break;
                case TestPages.Button:
                    ButtonPageUpdate();
                    break;
            }
            if (string.IsNullOrEmpty(NextScene))
            {
                return;
            }
            if (_exitRequested)
            {
                _exitFlag = true;
                MajInstances.SceneSwitcher.SwitchScene(NextScene);
                MajEnv.Mode = RunningMode.Play;
            }
        }
        void NextPage()
        {
            var currentPage = _currentPage;
            var nextPage = _currentPage + 1;
            if(nextPage > TestPages.Button)
            {
                nextPage = (TestPages)0;
            }
#if GODOT
            _pages[0].Visible = nextPage == TestPages.Sensor;
            _pages[1].Visible = _pages[0].Visible;
            _pages[2].Visible = !_pages[0].Visible;
            _pages[3].Visible = _pages[2].Visible;
#else
            switch(currentPage)
            {
                case TestPages.Sensor:
                    _sensorParent.SetActive(false);
                    _sensorTextParent.SetActive(false);

                    _btnParent.SetActive(true);
                    _btnStateTextParent.SetActive(true);
                    break;
                case TestPages.Button:
                    _sensorParent.SetActive(true);
                    _sensorTextParent.SetActive(true);

                    _btnParent.SetActive(false);
                    _btnStateTextParent.SetActive(false);
                    break;
            }
#endif
            _currentPage = nextPage;
        }
        void SensorPageUpdate()
        {
            var rawData = InputManager.GetTouchPanelRawData();
            foreach (var (i, state) in rawData.Span.WithIndex())
            {
                if (i == 34)
                {
                    continue;
                }
#if GODOT
                _materials[i].Color = state ? Godot.Colors.Red : Godot.Colors.Blue;
#else
                switch (state)
                {
                    case true:
                        _materials[i].color = Color.red;
                        break;
                    default:
                        _materials[i].color = Color.blue;
                        break;
                }
#endif
            }
            if(InputManager.IsButtonPressedInThisFrame(ButtonZone.Test))
            {
                NextPage();
            }
            if(InputManager.IsButtonClickCompletedInThisFrame(ButtonZone.A5))
            {
                _exitRequested = true;
            }
        }
        void ButtonPageUpdate()
        {
            const string ON_STRING = "ON";
            const string OFF_STRING = "OFF";
            Span<ButtonZone> btns = stackalloc ButtonZone[12]
            {
                ButtonZone.A1,
                ButtonZone.A2,
                ButtonZone.A3,
                ButtonZone.A4,
                ButtonZone.A5,
                ButtonZone.A6,
                ButtonZone.A7,
                ButtonZone.A8,
                ButtonZone.Test,
                ButtonZone.P1,
                ButtonZone.Service,
                ButtonZone.P2,
            };
            for (var i = 0; i < btns.Length; i++)
            {
                var state = InputManager.GetButtonStatusInThisFrame(btns[i]) is SwitchStatus.On ? ON_STRING: OFF_STRING;
                _btnStateTexts[i].text = state;
            }
            if(_testBtnPressTime >= 5f)
            {
                _testBtnPressTime = 0f;
                NextPage();
            }
            else if (InputManager.CheckButtonStatusInThisFrame(ButtonZone.Test, SwitchStatus.On))
            {
                _testBtnPressTime += MajTimeline.DeltaTime;
            }
            else
            {
                _testBtnPressTime = 0f;
            }
        }
#if !GODOT
        void OnDestroy()
        {
            MajInstances.BackgroundVideo.Show();
        }
#endif
        enum TestPages
        {
            Sensor,
            Button
        }
    }
}
