#if GODOT
using Godot;
using MajdataPlay.GodotPlayer;
using MajdataPlay.IO;
using System;
using TMP_InputField = MajdataPlay.GodotPlayer.SceneField;
#else
using MajdataPlay.Editor;
using MajdataPlay.IO;
using TMPro;
using UnityEngine;
using UnityEngine.Serialization;
#endif
#nullable enable

namespace MajdataPlay.Scenes.SortFind
{
    /// <summary>Edits a pending search and sort choice, applying it only when explicitly confirmed.</summary>
#if GODOT
    internal sealed class SortFindManager : IUiInputRoot, IDisposable
#else
    public class SortFindManager : MonoBehaviour, IUiInputRoot
#endif
    {
        /// <inheritdoc/>
        MajScenes IUiInputRoot.InputScene => MajScenes.SortFind;

        /// <summary>Input actions owned by this view.</summary>
        private readonly SortFindInputActions _actions = new();

#if GODOT
        /// <summary>The authored sort option label.</summary>
        private readonly SceneText _slotText;

        /// <summary>Search editor and native text submission control.</summary>
        private readonly TMP_InputField _searchBar;

        /// <summary>Native field whose submission confirms the pending edit.</summary>
        private readonly LineEdit _editor;

        /// <summary>The source clear button.</summary>
        private readonly Control _clearButton;

        /// <summary>Connects the original input and sorting logic to the converted controls.</summary>
        /// <param name="scene">Current sort and search scene.</param>
        internal SortFindManager(SortFindScene scene)
        {
            var panel = scene.GetNode<Control>("CanvasTemplate/Main_Display");
            _slotText = new SceneText(panel.GetNode<Label>("Text (TMP) (3)"));
            var search = panel.GetNode<Control>("Search input");
            _editor = search.GetNode<LineEdit>("Text Area/Text (Legacy)");
            _clearButton = search.GetNode<Control>("Image");
            _searchBar = new TMP_InputField(search, () => OnKeywordChanged(_editor.Text), "Image", clearOnPress: true);
            _editor.TextSubmitted += OnSearchSubmitted;
            SceneControls.Bind(panel.GetNode<Control>("LeftBtn"), PreviousSort, onPress: true);
            SceneControls.Bind(panel.GetNode<Control>("RightBtn"), NextSort, onPress: true);
            var confirm = panel.GetNode<Control>("Buttons/Button4");
            var cancel = panel.GetNode<Control>("Buttons/Button5");
            SceneControls.Observe(confirm, _actions.Confirm);
            SceneControls.Observe(cancel, _actions.Cancel);
            SceneControls.Bind(confirm, SortAndExit);
            SceneControls.Bind(cancel, () => Exit(false));
            UiInputRouter.Register(this, scene);
            Start();
        }

        /// <summary>Disconnects the native editor and input route when the scene closes.</summary>
        public void Dispose()
        {
            UiInputRouter.Unregister(this);
            _editor.TextSubmitted -= OnSearchSubmitted;
        }

        /// <summary>Retains the pending sort choice until confirmation.</summary>
#else
        /// <summary>Displays the pending sort order without changing stored selection.</summary>
        [SerializeField]
        [FormerlySerializedAs("SlotText")]
        private TextMeshProUGUI _slotText = null!;

        /// <summary>Edits the pending keyword and provides the native desktop submit action.</summary>
        [SerializeField]
        [FormerlySerializedAs("SearchBar")]
        private TMP_InputField _searchBar = null!;

        /// <summary>Shows the existing clear affordance only while the pending keyword is nonempty.</summary>
        [SerializeField]
        [FormerlySerializedAs("ClearButton")]
        private GameObject _clearButton = null!;

        /// <summary>Retains the pending sort choice until confirmation.</summary>
        [SerializeField, ReadOnlyField]
        [FormerlySerializedAs("SortType")]
#endif
        private SortType _sortType;

        /// <summary>Prevents duplicate navigation or submission after either exit action.</summary>
        private bool _isExited;

        /// <summary>Tracks the pending sort choice in the existing six-item order.</summary>
        private int _selectIndex = (int)SortType.Default;

        /// <summary>Retains the existing sort-option count and enum mapping.</summary>
        private readonly SortType[] _slots = new SortType[6];

        /// <summary>Maps sort choices to their existing localized labels.</summary>
        private readonly string[] _slotTexts = new string[6]
        {
            "MAJTEXT_SORTFIND_SortbyDefault",
            "MAJTEXT_SORTFIND_SortbyTime",
            "MAJTEXT_SORTFIND_SortbyDiff",
            "MAJTEXT_SORTFIND_SortbyDes",
            "MAJTEXT_SORTFIND_SortbyTitle",
            "MAJTEXT_SORTFIND_SortbyRank"
        };

#if !GODOT
        private void Awake()
        {
            Majdata<SortFindManager>.Instance = this;
            InputManager.TouchButtonRingEdge = 4.8f;
        }

#endif
        private void Start()
        {
            for (var i = 0; i < _slots.Length; i++)
            {
                _slots[i] = (SortType)i;
            }
#if !GODOT
            CabinetLed.SetAllLight(Color.black);
            CabinetLed.SetButtonLight(Color.green, 3);
            CabinetLed.SetButtonLight(Color.red, 4);
#endif
            _searchBar.text = SongStorage.OrderBy.Keyword;
#if !GODOT
            _searchBar.onValueChanged.AddListener(OnKeywordChanged);
            _clearButton.SetActive(!string.IsNullOrEmpty(_searchBar.text));
            _searchBar.onSubmit.AddListener(OnSearchSubmitted);
#endif
            _selectIndex = (int)SongStorage.OrderBy.SortBy;
            SetActiveSort((SortType)_selectIndex);
            Focus(_searchBar);
        }

#if !GODOT
        private void OnEnable()
        {
            UiInputRouter.Register(this);
        }

        private void OnDisable()
        {
            UiInputRouter.Unregister(this);
        }

#endif
        /// <inheritdoc/>
        void IUiInputHandler.CancelInput()
        {
            _actions.CancelAll();
        }

        /// <summary>Processes the sampled input frame for sort, search and focus actions.</summary>
        /// <param name="context">The active input dispatch.</param>
        void IUiInputHandler.HandleInput(ref UiInputContext context)
        {
            var frame = context.Frame;
            if (_isExited || !frame.IsValid)
            {
                return;
            }
            if (context.TryConsume(_actions.Cancel, UiTrigger.ClickCompleted))
            {
                Exit(false);
                return;
            }
            if (context.TryConsume(_actions.Confirm, UiTrigger.ClickCompleted))
            {
                SortAndExit();
                return;
            }
            if (context.TryConsume(_actions.PreviousSort, UiTrigger.Pressed))
            {
                PreviousSort();
            }
            else if (context.TryConsume(_actions.NextSort, UiTrigger.Pressed))
            {
                NextSort();
            }

            if (context.TryConsume(_actions.Clear, UiTrigger.Pressed))
            {
                _searchBar.text = string.Empty;
            }
            else if (context.TryConsume(_actions.Focus, UiTrigger.Pressed))
            {
                Focus(_searchBar);
            }
        }

        /// <summary>Moves to the previous source slot and wraps at the beginning.</summary>
        private void PreviousSort()
        {
            _selectIndex--;
            if (_selectIndex < 0)
            {
                _selectIndex = _slots.Length - 1;
            }
            SetActiveSort((SortType)_selectIndex);
        }

        /// <summary>Moves to the next source slot and wraps at the end.</summary>
        private void NextSort()
        {
            _selectIndex++;
            if (_selectIndex > _slots.Length - 1)
            {
                _selectIndex = 0;
            }
            SetActiveSort((SortType)_selectIndex);
        }

#if !GODOT
        private void OnDestroy()
        {
            if (ReferenceEquals(Majdata<SortFindManager>.Instance, this))
            {
                Majdata<SortFindManager>.Free();
            }
            InputManager.TouchButtonRingEdge = 5.4f;
            if (_searchBar != null)
            {
                _searchBar.onValueChanged.RemoveListener(OnKeywordChanged);
                _searchBar.onSubmit.RemoveListener(OnSearchSubmitted);
            }
        }

#endif
        /// <summary>Updates the authored clear affordance when the pending keyword changes.</summary>
        /// <param name="keyword">The text currently shown by the input field.</param>
        private void OnKeywordChanged(string keyword)
        {
            _clearButton.SetActive(!string.IsNullOrEmpty(keyword));
        }

        /// <summary>Preserves native input-field submission, including desktop Enter, as an explicit confirmation.</summary>
        /// <param name="keyword">The text submitted by the input field; the live field remains the authoritative edit.</param>
        private void OnSearchSubmitted(string keyword)
        {
            SortAndExit();
        }

        /// <summary>Focuses an existing input field only at initialization or after an explicit focus gesture.</summary>
        /// <param name="inputField">The authored search field whose caret should move to the end.</param>
        private static void Focus(TMP_InputField inputField)
        {
#if GODOT
            inputField.Focus();
#else
            if (!inputField.interactable || inputField.readOnly || inputField.isFocused)
            {
                return;
            }
            inputField.Select();
            inputField.ActivateInputField();
            inputField.MoveTextEnd(false);
#endif
        }

        /// <summary>Displays a pending sort choice without writing the shared collection order.</summary>
        /// <param name="sortType">The pending sort choice selected by the arrow controls.</param>
        private void SetActiveSort(SortType sortType)
        {
            _slotText.text = _slotTexts[(int)sortType].i18n();
            _sortType = sortType;
        }

        /// <summary>Confirms the pending keyword and sort choice once before returning to the collection list.</summary>
        private void SortAndExit()
        {
            Exit(true);
        }

        /// <summary>Returns to the list, committing edits only for the confirm action.</summary>
        /// <param name="applyOrder">Whether the pending keyword and sort choice should replace the stored values.</param>
        private void Exit(bool applyOrder)
        {
            if (_isExited || !UiInputRouter.IsCurrentRoot(this))
            {
                return;
            }
            _isExited = true;
            if (applyOrder)
            {
                var orderBy = SongStorage.OrderBy;
                orderBy.Keyword = _searchBar.text;
                orderBy.SortBy = _sortType;
            }
#if GODOT
            PlayerSession.Instance.Switch(MajScenes.List, false);
#else
            MajInstances.SceneSwitcher.SwitchScene("List", false);
#endif
        }
    }
}
