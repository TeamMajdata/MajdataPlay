#nullable enable
using Godot;
using System;

namespace MajdataPlay.GodotPlayer
{
    /// <summary>Adapts a native text editor to the operations used by the source input controllers.</summary>
    internal sealed class SceneField
    {
        /// <summary>The original text rectangle, converted to a native LineEdit.</summary>
        private readonly LineEdit _field;

        /// <summary>The source hint, which is visible while the field is empty.</summary>
        private readonly Label _placeholder;

        /// <summary>Notifies the controller of programmatic changes without relaying the text.</summary>
        private readonly Action _changed;

        /// <summary>Connects the source placeholder and clear action to the native editor.</summary>
        /// <param name="panel">Unity input panel including its original clear icon.</param>
        /// <param name="changed">Source clear-button visibility callback.</param>
        /// <param name="clearPath">Name of the source clear button.</param>
        /// <param name="clearOnPress">Whether the source dispatches clearing on the initial press.</param>
        internal SceneField(Control panel, Action changed, string clearPath = "Clear_button", bool clearOnPress = false)
        {
            _changed = changed;
            _field = panel.GetNode<LineEdit>("Text Area/Text (Legacy)");
            _placeholder = panel.GetNode<Label>("Placeholder");
            // The field redraws after every change of its text and of an unfinished IME input.
            _field.Draw += UpdatePlaceholder;
            _field.TextChanged += _ => changed();
            SceneControls.Bind(panel.GetNode<Control>(clearPath), () =>
            {
                if (!_field.Editable)
                {
                    return;
                }
                _field.Clear();
                Focus();
                changed();
            }, onPress: clearOnPress);
        }

        /// <summary>Shows the hint under the same condition as TMP_InputField.</summary>
        private void UpdatePlaceholder()
        {
            _placeholder.Visible = _field.Text.Length == 0 && !_field.HasImeText();
        }

        /// <summary>Gets or sets the text held by the native input field.</summary>
        internal string text
        {
            get => _field.Text;
            set
            {
                _field.Text = value;
                _changed();
            }
        }

        /// <summary>Sets whether the controller currently accepts edits.</summary>
        internal bool interactable
        {
            get => _field.Editable;
            set => _field.Editable = value;
        }

        /// <summary>Sets whether the controller is waiting for the server.</summary>
        internal bool readOnly
        {
            set => _field.Editable = !value;
        }

        /// <summary>Starts text entry with the caret at the end.</summary>
        internal void Focus()
        {
            if (_field.Editable && !_field.HasFocus())
            {
                _field.GrabFocus();
                _field.CaretColumn = _field.Text.Length;
            }
        }

        /// <summary>Ends IME and keyboard ownership on a stage change.</summary>
        internal void DeactivateInputField()
        {
            _field.ReleaseFocus();
        }
    }
}
