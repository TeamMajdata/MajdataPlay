using MajdataPlay.i18n;
using MajdataPlay.IO;
using MajdataPlay.Settings;
using System.Collections.Generic;
#if GODOT
using Godot;
using MajdataPlay.GodotPlayer;
#else
using TMPro;
using UnityEngine;
using UnityEngine.Serialization;
#endif
#nullable enable
namespace MajdataPlay.Scenes.Setting
{
#if GODOT
    /// <summary>Connects the original option binding, held-input suppression and localization to Godot labels.</summary>
    internal sealed class Option
    {
        /// <summary>The existing name field in the option prefab.</summary>
        private readonly SceneText _nameTextDisplayer;

        /// <summary>The existing value field in the option prefab.</summary>
        private readonly SceneText _valueTextDisplayer;

        /// <summary>One instance from the original option pool.</summary>
        internal Control Root { get; }

        /// <summary>Bound options are subscribed until the shared pool returns them.</summary>
        private bool isActiveAndEnabled => Root.IsInsideTree();

        /// <summary>Binds the two original text controls.</summary>
        /// <param name="root">Converted option instance.</param>
        internal Option(Control root)
        {
            Root = root;
            _nameTextDisplayer = new SceneText(root.GetNode<Label>("Name"));
            _valueTextDisplayer = new SceneText(root.GetNode<Label>("Value"));
        }

        /// <summary>Applies the source menu's animated local transform in canvas coordinates.</summary>
        /// <param name="position">Original local position.</param>
        /// <param name="scale">Original interpolated scale.</param>
        internal void Place(Vector3 position, Vector3 scale)
        {
            var center = Root.GetParent<Control>().Size / 2;
            Root.Position = center - Root.Size * Root.PivotOffsetRatio + new Vector2(position.X, -position.Y);
            Root.Scale = new Vector2(scale.X, scale.Y);
            Root.Show();
        }
#else
    public class Option : MonoBehaviour
    {
        [SerializeField]
        [FormerlySerializedAs("nameText")]
        private TextMeshProUGUI _nameTextDisplayer = null!;

        [SerializeField]
        [FormerlySerializedAs("valueText")]
        private TextMeshProUGUI _valueTextDisplayer = null!;

#endif
        private bool _isSelected;
        private bool _isLocalizationSubscribed;
        private string? _displayedName;
        private string? _displayedValue;
#if !GODOT
        private SettingTextTint? _nameTextTint;
        private SettingTextTint? _valueTextTint;
#endif
        private OptionData? _data;
        private SettingManager _manager = null!;
        private InputRepeatState _inputRepeat;
        private OffsetUnitOption _descriptionOffsetUnit;

        internal void Bind(SettingManager manager, OptionData data)
        {
            Unbind();
            _manager = manager;
            _data = data;
#if !GODOT
            _nameTextTint ??= new SettingTextTint(_nameTextDisplayer);
            _valueTextTint ??= new SettingTextTint(_valueTextDisplayer);
#endif
            data.Refresh();
            data.RefreshLocalization();
            RefreshTexts();
            SubscribeLocalization();
        }

        internal void Unbind()
        {
            UnsubscribeLocalization();
            _isSelected = false;
            _inputRepeat.SuppressUntilRelease();
            _data = null;
        }

        internal void SetSelected(bool isSelected)
        {
            if (_isSelected == isSelected)
            {
                return;
            }
            _inputRepeat.SuppressUntilRelease();
            _isSelected = isSelected;
            if (isSelected)
            {
                SetDescriptionText();
            }
        }

        internal void SetTextColor(Color newColor)
        {
#if GODOT
            _nameTextDisplayer.color = newColor;
            _valueTextDisplayer.color = newColor;
#else
            _nameTextTint?.SetColor(newColor);
            _valueTextTint?.SetColor(newColor);
#endif
        }

#if !GODOT
        internal void CollectFontAssets(HashSet<TMP_FontAsset> fonts)
        {
            if (_nameTextDisplayer.font != null)
            {
                fonts.Add(_nameTextDisplayer.font);
            }
            if (_valueTextDisplayer.font != null)
            {
                fonts.Add(_valueTextDisplayer.font);
            }
        }

#endif
        internal void HandleInput(bool moveNextPressed, bool movePreviousPressed)
        {
            if (!_isSelected || _data is null)
            {
                return;
            }

            // Synchronize before editing, too, so input starts from the latest setting.
            RefreshIfChanged();

            if (_inputRepeat.Update(
                moveNextPressed,
                movePreviousPressed,
                MajTimeline.DeltaTime,
                0.4f,
                GetRepeatInterval(),
                out var direction))
            {
                var hasChanged = direction > 0 ? _data.MoveNext() : _data.MovePrevious();
                if (hasChanged)
                {
                    RefreshTexts();
#if GODOT
                    _manager.Invalidate();
#endif
                }
            }
        }

        internal void RefreshEnumerator()
        {
            if (_data is null)
            {
                return;
            }
            _data.Refresh();
            RefreshTexts();
            RefreshDescriptionUnit();
        }

#if GODOT
        /// <summary>Refreshes a bound option during the setting scene's update pass.</summary>
        internal void LateUpdate()
#else
        private void LateUpdate()
#endif
        {
            RefreshIfChanged();
            RefreshDescriptionUnit();
        }

        private void RefreshIfChanged()
        {
            if (_data is not null && _data.RefreshIfChanged())
            {
                RefreshTexts();
            }
        }

        private void RefreshDescriptionUnit()
        {
            if (_isSelected && _data is not null && _data.IsOffsetOption &&
                _descriptionOffsetUnit != MajEnv.UserSettings.Judge.OffsetUnit)
            {
                SetDescriptionText();
            }
        }

        private void OnLangChanged(object? sender, Language newLanguage)
        {
            if (_data is null)
            {
                return;
            }
            _data.RefreshLocalization();
            RefreshTexts();
            if (_isSelected)
            {
                SetDescriptionText();
            }
        }

        private static float GetRepeatInterval()
        {
            var iterationSpeed = MajEnv.SystemSettings.Common.MenuOptionIterationSpeed;
            return 1f / (iterationSpeed is 0 ? 15 : iterationSpeed);
        }

        private void SetDescriptionText()
        {
            if (_data is null)
            {
                return;
            }
            _descriptionOffsetUnit = MajEnv.UserSettings.Judge.OffsetUnit;
            _manager.SetDescriptionText(_data.GetDescription());
        }

        private void RefreshTexts()
        {
            if (_data is null)
            {
                return;
            }
            var name = _data.LocalizedName;
            if (_displayedName != name)
            {
#if GODOT
                _nameTextDisplayer.Fit(name);
#else
                _nameTextDisplayer.text = name;
#endif
                _displayedName = name;
            }
            var value = _data.LocalizedValueText;
            if (_displayedValue != value)
            {
#if GODOT
                _valueTextDisplayer.Fit(value);
#else
                _valueTextDisplayer.text = value;
#endif
                _displayedValue = value;
            }
        }

#if !GODOT
        private void OnDestroy()
        {
            UnsubscribeLocalization();
            _nameTextTint?.Dispose();
            _valueTextTint?.Dispose();
        }

        private void OnEnable()
        {
            if (_data is null)
            {
                return;
            }
            SubscribeLocalization();
            _data.RefreshIfChanged();
            _data.RefreshLocalization();
            RefreshTexts();
        }

        private void OnDisable()
        {
            UnsubscribeLocalization();
            _inputRepeat.SuppressUntilRelease();
        }

#endif
        private void SubscribeLocalization()
        {
            if (_isLocalizationSubscribed || _data is null || !isActiveAndEnabled)
            {
                return;
            }
            Localization.OnLanguageChanged += OnLangChanged;
            _isLocalizationSubscribed = true;
        }

        private void UnsubscribeLocalization()
        {
            if (!_isLocalizationSubscribed)
            {
                return;
            }
            Localization.OnLanguageChanged -= OnLangChanged;
            _isLocalizationSubscribed = false;
        }
    }
}
