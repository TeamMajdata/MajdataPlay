using MajdataPlay.Editor;
using MajdataPlay.IO;
using TMPro;
using UnityEngine;
using UnityEngine.Serialization;
#nullable enable

namespace MajdataPlay.Scenes.SortFind
{
    /// <summary>Edits a pending search and sort choice, applying it only when explicitly confirmed.</summary>
    public class SortFindManager : MonoBehaviour
    {
        /// <summary>Gets the enabled manager instance that receives the current scene's input frames.</summary>
        internal static SortFindManager? Active { get; private set; }

        /// <summary>The confirm action over the physical and touch A4 controls.</summary>
        private readonly UiActionBinding _confirmInput = new(UiActionSampling.ControlState, UiActionAggregation.PerSource, ButtonZone.A4, SensorArea.A4);

        /// <summary>The cancel action over the physical and touch A5 controls.</summary>
        private readonly UiActionBinding _cancelInput = new(UiActionSampling.ControlState, UiActionAggregation.PerSource, ButtonZone.A5, SensorArea.A5);

        /// <summary>The decrement action over the E6 and B5 sensors.</summary>
        private readonly UiActionBinding _previousSortInput = new(UiActionSampling.ControlState, UiActionAggregation.PerSource, SensorArea.E6, SensorArea.B5);

        /// <summary>The increment action over the B4 and E4 sensors.</summary>
        private readonly UiActionBinding _nextSortInput = new(UiActionSampling.ControlState, UiActionAggregation.PerSource, SensorArea.B4, SensorArea.E4);

        /// <summary>The clear-keyword action on the E3 sensor.</summary>
        private readonly UiActionBinding _clearInput = new(UiActionSampling.ControlState, UiActionAggregation.PerSource, SensorArea.E3);

        /// <summary>The focus action over the search field's touch sensors.</summary>
        private readonly UiActionBinding _focusInput = new(UiActionSampling.ControlState, UiActionAggregation.PerSource, SensorArea.E7, SensorArea.B7, SensorArea.C, SensorArea.B2);

        /// <summary>The frame number of the last dispatched input frame.</summary>
        private ulong _lastInputFrame;

        /// <summary>The input generation of the last dispatched input frame.</summary>
        private uint _lastInputGeneration;

        /// <summary>Whether an input frame has been dispatched to this manager.</summary>
        private bool _hasInputFrame;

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

        private void Awake()
        {
            InputManager.TouchButtonRingEdge = 4.8f;
        }

        private void Start()
        {
            for (var i = 0; i < _slots.Length; i++)
            {
                _slots[i] = (SortType)i;
            }
            CabinetLed.SetAllLight(Color.black);
            CabinetLed.SetButtonLight(Color.green, 3);
            CabinetLed.SetButtonLight(Color.red, 4);
            _searchBar.text = SongStorage.OrderBy.Keyword;
            _searchBar.onValueChanged.AddListener(OnKeywordChanged);
            _clearButton.SetActive(!string.IsNullOrEmpty(_searchBar.text));
            _searchBar.onSubmit.AddListener(OnSearchSubmitted);
            _selectIndex = (int)SongStorage.OrderBy.SortBy;
            SetActiveSort((SortType)_selectIndex);
            Focus(_searchBar);
        }

        /// <summary>Registers this manager as the receiver for the SortFind scene.</summary>
        private void OnEnable()
        {
            Active = this;
        }

        /// <summary>Unregisters this manager and cancels its pending input actions.</summary>
        private void OnDisable()
        {
            if (ReferenceEquals(Active, this))
            {
                Active = null;
            }
            CancelInput();
            _hasInputFrame = false;
        }

        /// <summary>Processes the sampled input frame for sort, search and focus actions.</summary>
        /// <param name="frame">The published input frame.</param>
        internal void OnPreUpdate(in UiInputFrame frame)
        {
            if (_isExited || !frame.IsValid)
            {
                return;
            }
            if (_hasInputFrame && _lastInputFrame == frame.Frame && _lastInputGeneration == frame.Generation)
            {
                return;
            }
            _hasInputFrame = true;
            _lastInputFrame = frame.Frame;
            _lastInputGeneration = frame.Generation;

            if (_cancelInput.Sample(frame).ClickCompletedThisFrame)
            {
                Exit(false);
                return;
            }
            if (_confirmInput.Sample(frame).ClickCompletedThisFrame)
            {
                SortAndExit();
                return;
            }
            if (_previousSortInput.Sample(frame).PressedThisFrame)
            {
                _selectIndex--;
                if (_selectIndex < 0)
                {
                    _selectIndex = _slots.Length - 1;
                }
                SetActiveSort((SortType)_selectIndex);
            }
            else if (_nextSortInput.Sample(frame).PressedThisFrame)
            {
                _selectIndex++;
                if (_selectIndex > _slots.Length - 1)
                {
                    _selectIndex = 0;
                }
                SetActiveSort((SortType)_selectIndex);
            }

            if (_clearInput.Sample(frame).PressedThisFrame)
            {
                _searchBar.text = string.Empty;
            }
            else if (_focusInput.Sample(frame).PressedThisFrame)
            {
                Focus(_searchBar);
            }
        }

        /// <summary>Cancels every pending input action of this manager.</summary>
        private void CancelInput()
        {
            _confirmInput.Cancel();
            _cancelInput.Cancel();
            _previousSortInput.Cancel();
            _nextSortInput.Cancel();
            _clearInput.Cancel();
            _focusInput.Cancel();
        }

        private void OnDestroy()
        {
            if (ReferenceEquals(Active, this))
            {
                Active = null;
            }
            InputManager.TouchButtonRingEdge = 5.4f;
            if (_searchBar != null)
            {
                _searchBar.onValueChanged.RemoveListener(OnKeywordChanged);
                _searchBar.onSubmit.RemoveListener(OnSearchSubmitted);
            }
        }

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
            if (!inputField.interactable || inputField.readOnly || inputField.isFocused)
            {
                return;
            }
            inputField.Select();
            inputField.ActivateInputField();
            inputField.MoveTextEnd(false);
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
            if (_isExited)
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
            MajInstances.SceneSwitcher.SwitchScene("List", false);
        }
    }
}
