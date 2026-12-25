#if GODOT
using Cysharp.Threading.Tasks;
using Godot;
using MajdataPlay.GodotPlayer;
using MajdataPlay.IO;
using MajdataPlay.Settings;
using MajdataPlay.Settings.Runtime;
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using Color = MajdataPlay.GodotPlayer.LedColor;
#else
using Cysharp.Threading.Tasks;
using LitMotion;
using MajdataPlay.Collections;
using MajdataPlay.i18n;
using MajdataPlay.IO;
using MajdataPlay.Recording;
using MajdataPlay.Settings;
using MajdataPlay.Settings.Runtime;
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using TMPro;
using UnityEngine;
using UnityEngine.Serialization;
using SceneTiming = Cysharp.Threading.Tasks.UniTask;
#endif
#nullable enable

namespace MajdataPlay.Scenes.Setting
{
#if GODOT
    /// <summary>Runs the same setting models and input state machine without the Unity view pool.</summary>
    internal sealed class SettingManager : IUiInputRoot, IDisposable
#else
    public class SettingManager : MonoBehaviour, IUiInputRoot
#endif
    {
        /// <inheritdoc/>
        MajScenes IUiInputRoot.InputScene => MajScenes.Setting;

        /// <summary>Input actions owned by this view.</summary>
        private readonly SettingInputActions _actions = new();

        private const float MenuTitleVisibleDistance = 3.5f;

        // Metadata survives scene changes, but never retains a setting or ChartSetting instance.
        private static readonly Dictionary<Type, MenuMetadata[]> s_menuMetadataCache = new();

        public int Index { get; private set; } = 0;
        /// <summary>
        /// Gets the user and system settings edited by the menus, which menu conditions are evaluated against.
        /// </summary>
        /// <remarks>
        /// The roots are read from <see cref="MajEnv"/> on every access, so replaced settings instances are followed;
        /// the holder is only recreated when one of them changed.
        /// </remarks>
        public SettingRoot Setting
        {
            get
            {
                var user = MajEnv.UserSettings;
                var system = MajEnv.SystemSettings;
                if (_setting is null || !ReferenceEquals(_setting.User, user) || !ReferenceEquals(_setting.System, system))
                {
                    _setting = new SettingRoot(user, system);
                }
                return _setting;
            }
        }

        private SettingRoot? _setting;

#if GODOT
        /// <summary>Gets the active category.</summary>
        internal Menu Current => _menus[Index];

        /// <summary>Gets the number of revisions needing a new binding on the converted displayers.</summary>
        internal int Revision { get; private set; }

        /// <summary>The original title presenter for every source menu.</summary>
        private MenuTitleDisplayer[] _menuTitleDisplayers = Array.Empty<MenuTitleDisplayer>();

        /// <summary>The original navigation arrow opacity group.</summary>
        private SceneGroup? _navigationArrows;

        /// <summary>Interpolated category cursor.</summary>
        private float _listCursorPos;

        /// <summary>Target index after applying category visibility.</summary>
        private int _listCursorTarget;

        /// <summary>Animation driving the original progress and arrow calculations.</summary>
        private Tween? _menuTitleDisplayerAnim;

        /// <summary>Instantiates the same title prefab per category as SettingManager.Start.</summary>
        /// <param name="parent">The original title container and navigation controls.</param>
        internal void BindTitles(Control parent)
        {
            var prefab = GD.Load<PackedScene>("res://Prefabs/Setting/MenuTitleDisplayer.tscn");
            _navigationArrows = new SceneGroup(parent.GetNode<Control>("CategoryNavigation"));
            _menuTitleDisplayers = new MenuTitleDisplayer[_menus.Length];
            for (var i = 0; i < _menus.Length; i++)
            {
                var instance = prefab.Instantiate<Control>();
                instance.Name = $"Title{i}";
                parent.AddChild(instance);
                SceneControls.BindControls(instance);
                var displayer = new MenuTitleDisplayer(instance);
                displayer.Initialize(_menus[i].GetLocalizedTitle);
                _menuTitleDisplayers[i] = displayer;
            }
            parent.MoveChild(_navigationArrows.Root, -1);
            NormalizeMenuTitleCursor();
        }

        /// <summary>Updates the selected tab's marquee and refreshes translated titles after an edit.</summary>
        /// <param name="delta">Frame interval in seconds.</param>
        /// <param name="refresh">Whether an input command changed a setting.</param>
        internal void UpdateTitles(float delta, bool refresh)
        {
            foreach (var title in _menuTitleDisplayers)
            {
                if (refresh)
                {
                    title.RefreshLanguage();
                }
                title.Update(delta);
            }
        }

        /// <summary>Marks the converted controls for refresh after a navigation or edit.</summary>
        internal void Invalidate()
        {
            Revision++;
        }

        /// <summary>The original menu models in configuration order.</summary>
        private readonly Menu[] _menus;

        /// <summary>Visibility snapshot of the bound menu categories.</summary>
        private readonly bool[] _isMenuDisplayed;

        /// <summary>Stops input handling during scene transitions.</summary>
        private bool _isExited;

        /// <summary>Indicates that every settings enumerator is initialized.</summary>
        private bool _isInited;

        /// <summary>Ends with the scene, as destroyCancellationToken does for the source component.</summary>
        private readonly CancellationTokenSource _lifetime = new();

        /// <summary>Cancels pending menu initialization when the scene closes.</summary>
        private CancellationTokenSource? _initializationCancellationSource;

        /// <summary>Remembers the unit used by the stored timing offsets.</summary>
        private OffsetUnitOption _lastOffsetUnit;

        /// <summary>Selection repeat state shared with the cabinet bindings.</summary>
        private InputRepeatState _optionInput;

        /// <summary>Retains the category and option across visits.</summary>
        private readonly SettingConfig _settingConfig = MajEnv.RuntimeConfig.Setting;

        /// <summary>The source option pool, shared across all categories.</summary>
        private readonly Stack<Option> _optionPool = new(Menu.OPTION_POOL_CAPACITY);

        /// <summary>The active description from the source option presenter.</summary>
        private string? _descriptionText;

        /// <summary>Converted label retaining the original description bounds.</summary>
        private readonly SceneText _descriptionTextDisplayer;

        /// <summary>Parent for the small pool of converted option controls.</summary>
        internal Control OptionsRoot { get; }

        /// <summary>Binds the original chart and system categories to the current local selection.</summary>
        /// <param name="song">Selected chart, when one exists.</param>
        /// <param name="options">The exported setting menu's option container.</param>
        /// <param name="description">The original settings description field.</param>
        internal SettingManager(ISongDetail? song, Control options, Label description)
        {
            OptionsRoot = options;
            _descriptionTextDisplayer = new SceneText(description);
            var prefab = GD.Load<PackedScene>("res://Prefabs/Setting/Option.tscn");
            for (var i = 0; i < Menu.OPTION_POOL_CAPACITY; i++)
            {
                var root = prefab.Instantiate<Control>();
                root.Name = $"Option{i}";
                options.AddChild(root);
                root.Hide();
                _optionPool.Push(new Option(root));
            }
            _lastOffsetUnit = Setting.User.Judge.OffsetUnit;
            var menus = new List<Menu>();
            if (song != null && !_settingConfig.IgnoreChartSettingPage)
            {
                menus.Add(new Menu(this, nameof(ChartSetting), ChartSettingStorage.GetSetting(song)));
            }
            foreach (var category in GetMenuMetadata(typeof(SettingRoot)))
            {
                menus.Add(new Menu(this, category.Name, category.GetInstance(Setting))
                {
                    TitleTranslation = category.TitleTranslation,
                    Visibility = category.Visibility
                });
            }
            _menus = menus.ToArray();
            _isMenuDisplayed = new bool[_menus.Length];
            foreach (var menu in _menus)
            {
                menu.Init();
            }
            RestoreSelectedMenu();
            Current.ToOption(_settingConfig.SelectedOption);
            InitializeCurrentMenu().Forget();
        }

        /// <inheritdoc/>
        void IUiInputHandler.CancelInput()
        {
            CancelInput();
        }

        /// <summary>Releases the original option enumerators when the scene closes.</summary>
        public void Dispose()
        {
            _lifetime.Cancel();
            _lifetime.Dispose();
            CancelInput();
            _menuTitleDisplayerAnim.TryCancel();
            foreach (var menu in _menus)
            {
                menu.Dispose();
            }
        }
#else
        [SerializeField]
        [FormerlySerializedAs("menuPrefab")]
        private GameObject _menuPrefab = null!;

        [SerializeField]
        [FormerlySerializedAs("menuTitleDisplayerPrefab")]
        private MenuTitleDisplayer _menuTitleDisplayerPrefab = null!;

        [SerializeField]
        [FormerlySerializedAs("menuListRoot")]
        private GameObject _menuListRoot = null!;

        [SerializeField]
        [FormerlySerializedAs("menuTitleDisplayerListRoot")]
        private GameObject _menuTitleDisplayerListRoot = null!;

        /// <summary>Fades only the independent category navigation arrows while the title strip moves.</summary>
        [SerializeField]
        [FormerlySerializedAs("NavigationArrows")]
        private CanvasGroup? _navigationArrows;

        [SerializeField]
        [FormerlySerializedAs("descriptionText")]
        private TextMeshProUGUI _descriptionTextDisplayer = null!;

        private Menu[] _menus = Array.Empty<Menu>();
        // Whether each menu is listed; its title cursor counts listed menus only.
        private bool[] _isMenuDisplayed = Array.Empty<bool>();
        private MenuTitleDisplayer[] _menuTitleDisplayers = Array.Empty<MenuTitleDisplayer>();

        private float _listCursorPos = 0;
        private int _listCursorTarget = 0;
        private MotionHandle _menuTitleDisplayerAnim;
        private readonly Stack<Option> _optionPool = new(Menu.OPTION_POOL_CAPACITY);
        private readonly HashSet<TMP_FontAsset> _optionFonts = new();
        private Transform _optionPoolRoot = null!;
        private string _descriptionText = null!;

        private bool _isExited = false;
        private bool _isInited = false;
        /// <summary>Cancels pending menu initialization when the component is disabled or destroyed.</summary>
        private CancellationTokenSource? _initializationCancellationSource;
        private OffsetUnitOption _lastOffsetUnit;
        private InputRepeatState _optionInput;

        private readonly SettingConfig _settingConfig = MajEnv.RuntimeConfig?.Setting ?? new();
        private void Awake()
        {
            Majdata<SettingManager>.Instance = this;
            InputManager.TouchButtonRingEdge = 4.8f;
            _lastOffsetUnit = Setting.User.Judge.OffsetUnit;
        }
        private void Start()
        {
            var categories = GetMenuMetadata(typeof(SettingRoot));
            var offset = 0;
            var listRoot = _menuListRoot.transform;
            var selectedSong = _settingConfig.IgnoreChartSettingPage ? null : SongStorage.FindSelectedSong();
            if (selectedSong is not null)
            {
                _menus = new Menu[categories.Length + 1];
                offset = 1;
                var chartSetting = ChartSettingStorage.GetSetting(selectedSong);
                var chartSettingType = chartSetting.GetType();
                var menuObj = Instantiate(_menuPrefab, listRoot);
                menuObj.SetActive(false);
                menuObj.name = chartSettingType.Name;
                var menu = menuObj.GetComponent<Menu>();
                _menus[0] = menu;
                menu.Instance = chartSetting;
                menu.Name = chartSettingType.Name;
                menu.TitleTranslation = SettingReflectionCache.GetMenuTranslation(null, chartSettingType.Name);
            }
            else
            {
                _menus = new Menu[categories.Length];
            }
            foreach (var (i, category) in categories.WithIndex())
            {
                var menuObj = Instantiate(_menuPrefab, listRoot);
                menuObj.SetActive(false);
                menuObj.name = category.Name;
                var menu = menuObj.GetComponent<Menu>();
                _menus[i + offset] = menu;
                menu.Instance = category.GetInstance(Setting);
                menu.Name = category.Name;
                menu.TitleTranslation = category.TitleTranslation;
                menu.Visibility = category.Visibility;
            }
            _isMenuDisplayed = new bool[_menus.Length];
            // Build scene-local enumerators before the fade opens and before any navigation.
            // Only immutable reflection metadata is shared with subsequent Setting visits.
            foreach (var menu in _menus)
            {
                menu.Init();
            }
            RestoreSelectedMenu();
            _menus[Index].ToOption(_settingConfig.SelectedOption);
            _menus[Index].gameObject.SetActive(true);

            MajInstances.AudioManager.PlaySFX("settings.wav");

            _menuTitleDisplayers = new MenuTitleDisplayer[_menus.Length];
            var menuTitleDisplayerListRoot = _menuTitleDisplayerListRoot.transform;
            for (var i = 0; i < _menus.Length; i++)
            {
                var menu = _menus[i];
                var displayer = Instantiate(_menuTitleDisplayerPrefab, menuTitleDisplayerListRoot);
                displayer.Initialize(menu.GetLocalizedTitle);
                _menuTitleDisplayers[i] = displayer;
            }
            WarmupTextFonts();
            Localization.OnLanguageChanged += OnLanguageChanged;
            UpdateMenuTitleDisplayerPosition();
            InitializeCurrentMenu().Forget();
        }
        private void OnLanguageChanged(object? sender, Language language)
        {
            // Complete glyph/feature discovery before TMP reaches Canvas PreRender.
            WarmupTextFonts();
        }
        private void WarmupTextFonts()
        {
            var warmup = new SettingFontWarmup();
            var descriptionFont = _descriptionTextDisplayer.font;
            foreach (var font in _optionFonts)
            {
                // Numeric values may change without visiting a new enum label.
                warmup.AddText(font, "0123456789.,+-:%/()eE NaNInfinity∞");
            }
            foreach (var menu in _menus)
            {
                menu.CollectWarmupText(warmup, _optionFonts, descriptionFont);
            }
            for (var i = 0; i < _menuTitleDisplayers.Length; i++)
            {
                warmup.AddText(_menuTitleDisplayers[i].Font, _menus[i].GetLocalizedTitle());
            }
            warmup.AddText(descriptionFont, $"MAJTEXT_SETTING_OFFSETUNIT_{OffsetUnitOption.Second}".i18n());
            warmup.AddText(descriptionFont, $"MAJTEXT_SETTING_OFFSETUNIT_{OffsetUnitOption.Frame}".i18n());
            warmup.Warmup();
        }
#endif
        private static MenuMetadata[] GetMenuMetadata(Type settingType)
        {
            if (s_menuMetadataCache.TryGetValue(settingType, out var cached))
            {
                return cached;
            }

            // The menus are the categories of every setting root, user settings first.
            var categories = new List<MenuMetadata>();
            foreach (var rootProperty in SettingReflectionCache.GetVisibleProperties(settingType))
            {
                foreach (var categoryProperty in SettingReflectionCache.GetVisibleProperties(rootProperty.PropertyType))
                {
                    categories.Add(new MenuMetadata(rootProperty, categoryProperty));
                    SettingReflectionCache.GetVisibleProperties(categoryProperty.PropertyType);
                }
            }
            // Include chart options even if the first visit has no selected chart.
            SettingReflectionCache.GetVisibleProperties(typeof(ChartSetting));
            var result = categories.ToArray();
            s_menuMetadataCache.Add(settingType, result);
            return result;
        }

        private sealed class MenuMetadata
        {
            private readonly PropertyInfo _rootProperty;
            private readonly PropertyInfo _categoryProperty;
            internal string Name => _categoryProperty.Name;
            // The translation attributes live on the category property; {0} is the displayed menu name.
            internal SettingTranslation TitleTranslation { get; }
            // Like the translation attributes, the visibility conditions live on the category property.
            internal SettingVisibility Visibility { get; }

            internal MenuMetadata(PropertyInfo rootProperty, PropertyInfo categoryProperty)
            {
                _rootProperty = rootProperty;
                _categoryProperty = categoryProperty;
                TitleTranslation = SettingReflectionCache.GetMenuTranslation(categoryProperty, categoryProperty.Name);
                Visibility = SettingReflectionCache.GetVisibility(categoryProperty);
            }

            internal object GetInstance(SettingRoot setting)
            {
                return _categoryProperty.GetValue(_rootProperty.GetValue(setting))!;
            }
        }
        /// <summary>Processes the published input frame for navigation, editing and the advanced gesture.</summary>
        /// <param name="context">The active input dispatch.</param>
        void IUiInputHandler.HandleInput(ref UiInputContext context)
        {
            var frame = context.Frame;
            if (_isExited || !_isInited || !frame.IsValid)
            {
                return;
            }
            var currentMenu = _menus[Index];
            var previousCategoryTouched = context.TryConsume(_actions.PreviousCategory, UiTrigger.Pressed);
            var nextCategoryTouched = context.TryConsume(_actions.NextCategory, UiTrigger.Pressed);
            var categoryTouchHeld = context.Read(_actions.CategoryHeld).IsPressed;
            var isCalibratorRequested = context.TryConsume(_actions.Calibrator, UiTrigger.ClickCompleted);
            if (isCalibratorRequested)
            {
                currentMenu.ResetRenderingAdvancedInput();
                MajInstances.AudioManager.ReadVolumeFromSettings();
                _isExited = true;
                MajInstances.SceneSwitcher.SwitchScene("Calibrator");
                return;
            }
            var advancedPressedThisFrame = context.TryConsume(_actions.Advanced, UiTrigger.Pressed);
            var isExitRequested = context.TryConsume(_actions.Exit, UiTrigger.ClickCompleted);
            // Calibration / exit retain their delayed completed-click actions, but a held
            // navigation control must interrupt the consecutive A8 gesture immediately.
            var sceneNavigationHeld = context.Read(_actions.NavigationHeld).IsPressed;
            var nextOptionValuePressed = context.TryConsume(_actions.IncreaseValue, UiTrigger.Held);
            var previousOptionValuePressed = context.TryConsume(_actions.DecreaseValue, UiTrigger.Held);
            var optionValuePressed = nextOptionValuePressed || previousOptionValuePressed;
            var nextOptionPressed = context.TryConsume(_actions.NextOption, UiTrigger.Held);
            var previousOptionPressed = context.TryConsume(_actions.PreviousOption, UiTrigger.Held);
            var interruptsAdvancedInput = isExitRequested || sceneNavigationHeld ||
                previousCategoryTouched || nextCategoryTouched || categoryTouchHeld ||
                nextOptionPressed || previousOptionPressed || optionValuePressed;
            if (interruptsAdvancedInput)
            {
                currentMenu.ResetRenderingAdvancedInput();
            }
            // Navigation / edits discard a simultaneous press rather than postponing it.
            // Unrelated release events do not reset the counter or unlock the A8 latch.
            // A1 keeps its original completed-click calibrator behavior in every context.
            currentMenu.TryHandleRenderingAdvancedInput(advancedPressedThisFrame && !interruptsAdvancedInput);
            if (isExitRequested)
            {
                MajInstances.AudioManager.ReadVolumeFromSettings();
                _isExited = true;
                if (MajEnv.Mode == RunningMode.View)
                {
                    MajInstances.SceneSwitcher.SwitchScene("View");
                }
                else
                {
                    MajInstances.SceneSwitcher.SwitchScene("List", false);
                }
                return;
            }
            if (previousCategoryTouched || nextCategoryTouched)
            {
                if (UpdateMenuVisibility())
                {
                    _menuTitleDisplayerAnim.TryCancel();
                    NormalizeMenuTitleCursor();
                }
                if (previousCategoryTouched)
                {
                    PreviousMenu();
                }
                else
                {
                    NextMenu();
                }
                _optionInput.SuppressUntilRelease();
                return;
            }
            currentMenu.HandleInput(nextOptionValuePressed, previousOptionValuePressed);
            if (UpdateOffsetUnitIfNeeded())
            {
                currentMenu.RefreshVisibleEnumerators();
            }
            // An edited option can list or unlist other menus; update the list before navigating it.
            if (UpdateMenuVisibility())
            {
                _menuTitleDisplayerAnim.TryCancel();
                NormalizeMenuTitleCursor();
            }
            if (nextOptionPressed || previousOptionPressed)
            {
                if (_optionInput.Update(
                    nextOptionPressed,
                    previousOptionPressed,
                    MajTimeline.DeltaTime,
                    0.7f,
                    0.2f,
                    out var direction))
                {
                    SwitchOption(direction);
                }
                return;
            }
            _optionInput.Reset();
        }

        /// <summary>Cancels every input binding and repeat timer owned by this manager.</summary>
        private void CancelInput()
        {
            _actions.CancelAll();
            _optionInput.Reset();
        }

        private void SwitchOption(int direction)
        {
            _menus[Index].SwitchOption(direction);
        }

        /// <summary>Opens the prepared menu after three active frames, without affecting a disabled or destroyed scene.</summary>
        /// <returns>The scene-bound menu initialization operation.</returns>
        private async UniTask InitializeCurrentMenu()
        {
#if GODOT
            var destroyCancellationToken = _lifetime.Token;
#endif
            var initializationCancellation = CancellationTokenSource.CreateLinkedTokenSource(destroyCancellationToken);
            _initializationCancellationSource = initializationCancellation;
            try
            {
                await SceneTiming.DelayFrame(3, cancellationToken: initializationCancellation.Token);
                MajInstances.SceneSwitcher.FadeOut();
                SetSettingLights();
                _optionInput.SuppressUntilRelease();
                _isInited = true;
            }
            finally
            {
                if (ReferenceEquals(_initializationCancellationSource, initializationCancellation))
                {
                    _initializationCancellationSource = null;
                }
                initializationCancellation.Dispose();
            }
        }

        /// <summary>Lights the buttons which navigate the settings.</summary>
        private void SetSettingLights()
        {
#if !GODOT || GODOT_PC
            CabinetLed.SetAllLight(Color.white);
            CabinetLed.SetButtonLight(Color.green, 3);
            CabinetLed.SetButtonLight(Color.red, 4);
            CabinetLed.SetButtonLight(Color.blue, 2);
            CabinetLed.SetButtonLight(Color.blue, 5);
            CabinetLed.SetButtonLight(Color.blue, 0);
            CabinetLed.SetButtonLight(Color.blue, 7);
#endif
        }

        private void RestoreSelectedMenu()
        {
            var index = Array.FindIndex(_menus, x => x.Name == _settingConfig.SelectedMenu);
            if (index == -1 || !_menus[index].Visibility.IsVisible(Setting))
            {
                index = Array.FindIndex(_menus, x => x.Name == nameof(UserSetting.Game));
                _settingConfig.SelectedOption = string.Empty;
            }

            Index = index;
            UpdateMenuVisibility();
#if !GODOT
            var position = GetDisplayedMenuPosition(index);
            _listCursorPos = position;
            _listCursorTarget = position;
#endif
        }

        internal void PreviousMenu()
        {
            MoveMenu(-1);
        }
        internal void NextMenu()
        {
            MoveMenu(1);
        }
        private void MoveMenu(int direction)
        {
            if (_menus.Length == 0)
            {
                return;
            }

            // Skip unlisted menus; a full cycle ends back on the current menu, which is always listed.
            var targetIndex = Index;
            var crossesBoundary = false;
            for (var step = 0; step < _menus.Length; step++)
            {
                targetIndex += direction;
                if (targetIndex < 0)
                {
                    targetIndex = _menus.Length - 1;
                    crossesBoundary = true;
                }
                else if (targetIndex >= _menus.Length)
                {
                    targetIndex = 0;
                    crossesBoundary = true;
                }
                if (_isMenuDisplayed[targetIndex])
                {
                    break;
                }
            }

            Index = targetIndex;
            _settingConfig.SelectedMenu = _menus[Index].Name;
            // The previous menu leaves the list here when only being selected kept it listed;
            // the title positions then shift, so they snap instead of animating.
            var isListChanged = UpdateMenuVisibility();
            _listCursorTarget = GetDisplayedMenuPosition(Index);
            UpdateMenu(direction, !crossesBoundary && !isListChanged);
        }
        public void SetDescriptionText(string text)
        {
            if (_descriptionText == text)
            {
                return;
            }
            _descriptionText = text;
            _descriptionTextDisplayer.text = text.Replace('\n', ',');
        }
#if GODOT
        /// <summary>Provides one existing option when it enters Menu's visible window.</summary>
        /// <returns>The next idle presenter.</returns>
        internal Option RentOption()
        {
            return _optionPool.Pop();
        }

        /// <summary>Releases a scrolled-out option without destroying its source controls.</summary>
        /// <param name="option">Bound presenter released by the menu.</param>
        internal void ReturnOption(Option option)
        {
            option.Unbind();
            option.Root.Hide();
            _optionPool.Push(option);
        }
#else
        internal void InitializeOptionPool(GameObject prefab)
        {
            if (_optionPoolRoot != null)
            {
                return;
            }

            var poolRoot = new GameObject("Option Pool", typeof(RectTransform));
            _optionPoolRoot = poolRoot.transform;
            _optionPoolRoot.SetParent(_menuListRoot.transform, false);
            poolRoot.SetActive(false);
            for (var i = 0; i < Menu.OPTION_POOL_CAPACITY; i++)
            {
                var optionObject = Instantiate(prefab, _optionPoolRoot);
                optionObject.SetActive(false);
                var option = optionObject.GetComponent<Option>();
                option.CollectFontAssets(_optionFonts);
                _optionPool.Push(option);
            }
        }
        internal Option RentOption(Transform parent)
        {
            var option = _optionPool.Pop();
            option.transform.SetParent(parent, false);
            return option;
        }
        internal void ReturnOption(Option option)
        {
            option.Unbind();
            option.gameObject.SetActive(false);
            // OnDisable can run while Unity is deactivating the parent hierarchy.
            // Reparent only on rent, after that transition has finished.
            _optionPool.Push(option);
        }
#endif
        private void UpdateMenu(int direction, bool animateTitle = true)
        {
#if GODOT
            foreach (var menu in _menus)
            {
                if (!ReferenceEquals(menu, Current))
                {
                    menu.ResetRenderingAdvancedInput();
                    menu.ReleaseVisibleOptions();
                }
            }
            if (direction > 0)
            {
                Current.ToHead();
            }
            else
            {
                Current.ToTail();
            }
            Invalidate();
#else
            // Return the old category's views before the new category rents them.
            foreach (var (i, menu) in _menus.WithIndex())
            {
                if (i != Index)
                {
                    // A switch that threw before activating its menu leaves an inactive menu holding views.
                    menu.ReleaseVisibleOptions();
                    menu.gameObject.SetActive(false);
                }
            }
            var currentMenu = _menus[Index];
            currentMenu.Init();
            if (direction > 0)
            {
                currentMenu.ToHead();
            }
            else
            {
                currentMenu.ToTail();
            }
            currentMenu.gameObject.SetActive(true);
#endif
            var startPos = _listCursorPos;
            var initialArrowAlpha = _navigationArrows != null ? _navigationArrows.alpha : 1f;
            _menuTitleDisplayerAnim.TryCancel();
            if (!animateTitle)
            {
                NormalizeMenuTitleCursor();
                return;
            }
            var targetPos = _listCursorTarget;
#if GODOT
            if (_navigationArrows == null)
            {
                NormalizeMenuTitleCursor();
                return;
            }
            _menuTitleDisplayerAnim = _navigationArrows.Root.CreateTween();
            _menuTitleDisplayerAnim.TweenMethod(Callable.From<float>(progress =>
            {
                UpdateMenuTitlePresentation(progress, startPos, targetPos, initialArrowAlpha);
            }), 0f, 1f, 0.25f);
            _menuTitleDisplayerAnim.Finished += NormalizeMenuTitleCursor;
#else
            _menuTitleDisplayerAnim = LMotion.Create(0f, 1f, 0.25f)
                                             .WithScheduler(MotionScheduler.PostLateUpdate)
                                             .WithEase(Ease.Linear)
                                             .WithOnComplete(NormalizeMenuTitleCursor)
                                             .Bind(progress => UpdateMenuTitlePresentation(progress, startPos, targetPos, initialArrowAlpha));
#endif
        }

        /// <summary>Shares the List arrow fade clock while retaining the original OutQuad category motion.</summary>
        /// <param name="progress">The linear zero-to-one transition progress.</param>
        /// <param name="startPos">The cursor position retained when an earlier transition was interrupted.</param>
        /// <param name="targetPos">The desired displayed menu position.</param>
        /// <param name="initialArrowAlpha">The arrow opacity at the start of this transition.</param>
        private void UpdateMenuTitlePresentation(float progress, float startPos, float targetPos, float initialArrowAlpha)
        {
            progress = Mathf.Clamp(progress, 0f, 1f);
            _listCursorPos = Mathf.Lerp(startPos, targetPos, progress * (2f - progress));
            UpdateMenuTitleDisplayerPosition();
            SetNavigationAlpha(MenuTitleDisplayer.GetNavigationAlpha(progress, initialArrowAlpha));
        }

        /// <summary>Changes only arrow visibility without altering category opacity or touch input.</summary>
        /// <param name="alpha">The navigation arrow opacity to apply.</param>
        private void SetNavigationAlpha(float alpha)
        {
            if (_navigationArrows != null)
            {
                _navigationArrows.alpha = alpha;
            }
        }
        private void UpdateMenuTitleDisplayerPosition()
        {
            var position = 0;
            for (var i = 0; i < _menuTitleDisplayers.Length; i++)
            {
                var displayer = _menuTitleDisplayers[i];
                if (!_isMenuDisplayed[i])
                {
                    displayer.SetVisible(false);
                    continue;
                }
                var distance = position - _listCursorPos;
                position++;
                var isVisible = Mathf.Abs(distance) <= MenuTitleVisibleDistance;
                displayer.SetVisible(isVisible);
                if (isVisible)
                {
                    displayer.SetDistance(distance);
                }
            }
        }
        private void NormalizeMenuTitleCursor()
        {
            SetNavigationAlpha(1f);
            var position = GetDisplayedMenuPosition(Index);
            _listCursorPos = position;
            _listCursorTarget = position;
            UpdateMenuTitleDisplayerPosition();
        }
        /// <summary>
        /// Re-evaluates which menus the category list shows from their <see cref="ShowInSettingUIWhenAttribute"/> conditions.
        /// </summary>
        /// <remarks>
        /// The selected menu is always listed, so a menu never vanishes while it is being edited and the list is never empty.
        /// Menus without conditions are not read, so the check is free until a menu declares one.
        /// </remarks>
        /// <returns>True when a menu was listed or unlisted since the last evaluation.</returns>
        private bool UpdateMenuVisibility()
        {
            var hasChanged = false;
            for (var i = 0; i < _menus.Length; i++)
            {
                var isDisplayed = i == Index || _menus[i].Visibility.IsVisible(Setting);
                if (_isMenuDisplayed[i] != isDisplayed)
                {
                    _isMenuDisplayed[i] = isDisplayed;
                    hasChanged = true;
                }
            }
            return hasChanged;
        }
        /// <summary>
        /// Gets the position of a menu in the category list, which counts listed menus only.
        /// </summary>
        /// <param name="menuIndex">The index of the menu in the full menu array.</param>
        /// <returns>The number of listed menus before the menu.</returns>
        private int GetDisplayedMenuPosition(int menuIndex)
        {
            var position = 0;
            for (var i = 0; i < menuIndex; i++)
            {
                if (_isMenuDisplayed[i])
                {
                    position++;
                }
            }
            return position;
        }
        private bool UpdateOffsetUnitIfNeeded()
        {
            var currentOffsetUnit = Setting.User.Judge.OffsetUnit;
            if (currentOffsetUnit == _lastOffsetUnit)
            {
                return false;
            }

            var convertToSecond = currentOffsetUnit == OffsetUnitOption.Second;
            Setting.User.Game.SlideFadeInOffset = ConvertOffsetUnit(Setting.User.Game.SlideFadeInOffset, convertToSecond);
            Setting.User.Judge.AudioOffset = ConvertOffsetUnit(Setting.User.Judge.AudioOffset, convertToSecond);
            Setting.User.Judge.JudgeOffset = ConvertOffsetUnit(Setting.User.Judge.JudgeOffset, convertToSecond);
            Setting.User.Judge.AnswerOffset = ConvertOffsetUnit(Setting.User.Judge.AnswerOffset, convertToSecond);
            Setting.User.Judge.TouchPanelOffset = ConvertOffsetUnit(Setting.User.Judge.TouchPanelOffset, convertToSecond);
            Setting.System.Debug.DisplayOffset = ConvertOffsetUnit(Setting.System.Debug.DisplayOffset, convertToSecond);

            if (convertToSecond)
            {
                ChartSettingStorage.ConvertUnitToSecond();
            }
            else
            {
                ChartSettingStorage.ConvertUnitToFrame();
            }
            _lastOffsetUnit = currentOffsetUnit;
            return true;
        }
        private static float ConvertOffsetUnit(float value, bool convertToSecond)
        {
            var decimalValue = Convert.ToDecimal(value);
            if (convertToSecond)
            {
                return Convert.ToSingle(Math.Round((decimal)MajEnv.FRAME_LENGTH_SEC * decimalValue, 3));
            }
            return Convert.ToSingle(Math.Round(decimalValue / (decimal)MajEnv.FRAME_LENGTH_SEC, 1));
        }
#if !GODOT
        private void OnEnable()
        {
            UiInputRouter.Register(this);
            SetNavigationAlpha(1f);
            if (_menuTitleDisplayers.Length > 0)
            {
                NormalizeMenuTitleCursor();
                if (!_isInited && !_isExited)
                {
                    InitializeCurrentMenu().Forget();
                }
            }
            _optionInput.SuppressUntilRelease();
        }

        private void OnDisable()
        {
            UiInputRouter.Unregister(this);
            _initializationCancellationSource?.Cancel();
            _menuTitleDisplayerAnim.TryCancel();
            _listCursorPos = _listCursorTarget;
            SetNavigationAlpha(1f);
        }

        /// <inheritdoc/>
        void IUiInputHandler.CancelInput()
        {
            CancelInput();
        }

        private void OnDestroy()
        {
            if (ReferenceEquals(Majdata<SettingManager>.Instance, this))
            {
                Majdata<SettingManager>.Free();
            }
            _isExited = true;
            CancelInput();
            Localization.OnLanguageChanged -= OnLanguageChanged;
            _menuTitleDisplayerAnim.TryCancel();
            InputManager.TouchButtonRingEdge = 5.4f;
            GameManager.RequestSave(this);
            Recorder.OnSettingsChanged();
        }
#endif
    }
}
