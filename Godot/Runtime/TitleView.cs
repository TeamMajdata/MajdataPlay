#nullable enable
using Godot;

namespace MajdataPlay.GodotPlayer
{
    /// <summary>Canvas bindings shared by the original setting and collection title controllers.</summary>
    internal sealed class TitleView
    {
        /// <summary>The source category tab.</summary>
        private readonly Control _root;

        /// <summary>The authored label viewport.</summary>
        private readonly Control _viewport;

        /// <summary>Image receiving the source background tint.</summary>
        private readonly Control _background;

        /// <summary>Icon supplied by a collection prefab, absent from setting tabs.</summary>
        private readonly TextureRect? _icon;

        /// <summary>The original size of a neighboring tab.</summary>
        private readonly Vector2 _size;

        /// <summary>The local viewport offset in the presence of an icon.</summary>
        private readonly Vector2 _viewportOffset;

        /// <summary>Unselected and selected icon sizes and positions.</summary>
        private readonly Vector2 _iconSize, _iconOffset, _selectedIconOffset;

        /// <summary>Widths, insets, font sizes and scale factors applied by MenuTitleDisplayer.</summary>
        private readonly float _width, _inset, _selectedInset, _fontSize, _selectedFontSize, _iconScale;

        /// <summary>Colors at both ends of the category's selection motion.</summary>
        private readonly Color _text, _selectedText, _body, _selectedBody;

        /// <summary>The original title, clipped by the exported viewport.</summary>
        internal Label Label { get; }

        /// <summary>Whether this title consumes the current frame's marquee update.</summary>
        internal bool Visible => _root.Visible;

        /// <summary>Reads all poses from one resolved Unity prefab instance.</summary>
        /// <param name="root">Category root in a setting or collection strip.</param>
        internal TitleView(Control root)
        {
            _root = root;
            _viewport = root.GetNode<Control>("TitleViewport");
            _background = root.GetNodeOrNull<Control>("BG") ?? root;
            _icon = root.GetNodeOrNull<TextureRect>("Icon");
            Label = _viewport.GetNode<Label>(_icon == null ? "Title" : "Name");
            _size = root.Size;
            _viewportOffset = _viewport.Position - (_size - _viewport.Size) / 2;
            _width = root.GetMeta("selectedWidth").AsSingle();
            _inset = root.GetMeta("unselectedTitleInset").AsSingle();
            _selectedInset = root.GetMeta("selectedTitleInset").AsSingle();
            _fontSize = Label.GetThemeFontSize("font_size");
            _selectedFontSize = root.GetMeta("selectedFontSize").AsSingle();
            _text = Label.SelfModulate;
            _selectedText = root.GetMeta("selected_text").AsColor();
            _body = _background.SelfModulate;
            _selectedBody = root.GetMeta("selected_background").AsColor();
            if (_icon != null)
            {
                _iconOffset = _icon.Position - (_size - _icon.Size) / 2;
                _iconSize = _icon.Size;
                _iconScale = root.GetMeta("selectedIconScale").AsSingle();
                _selectedIconOffset = root.GetMeta("selectedIconPosition").AsVector2();
            }
        }

        /// <summary>Changes the exported object's activation.</summary>
        /// <param name="visible">Whether the original presenter has bound this tab.</param>
        internal void SetVisible(bool visible)
        {
            _root.SetActive(visible);
        }

        /// <summary>Positions the tab at the horizontal coordinate returned by the shared controller.</summary>
        /// <param name="x">Signed offset from the center of the strip.</param>
        internal void SetPosition(float x)
        {
            _root.Position = (_root.GetParent<Control>().Size - _root.Size) / 2 + Vector2.Right * x;
        }

        /// <summary>Maps the original title and icon interpolations onto the converted controls.</summary>
        /// <param name="amount">Linear selection amount from the source cursor.</param>
        /// <param name="hasIcon">Whether the current collection exposes an icon.</param>
        internal void SetSelection(float amount, bool hasIcon)
        {
            _root.Size = new Vector2(Mathf.Lerp(_size.X, _width, amount), _size.Y);
            _background.SelfModulate = _body.Lerp(_selectedBody, amount);
            Label.SelfModulate = _text.Lerp(_selectedText, amount);
            var font = Mathf.RoundToInt(Mathf.Lerp(_fontSize, _selectedFontSize, amount));
            Label.AddThemeFontSizeOverride("font_size", font);
            SetViewport(amount, hasIcon);
            if (_icon != null)
            {
                _icon.Size = _iconSize * Mathf.Lerp(1f, _iconScale, amount);
                _icon.Position = (_root.Size - _icon.Size) / 2 + _iconOffset.Lerp(_selectedIconOffset, amount);
            }
        }

        /// <summary>Restores the source label's exact clip width after a binding or size change.</summary>
        /// <param name="amount">Current selected amount.</param>
        /// <param name="hasIcon">Whether to retain the authored icon offset.</param>
        internal void SetViewport(float amount, bool hasIcon)
        {
            var inset = Mathf.Lerp(_inset, _selectedInset, amount);
            var width = Mathf.Max(0f, _root.Size.X - 2f * inset);
            _viewport.Size = new Vector2(width, _viewport.Size.Y);
            _viewport.Position = (_root.Size - _viewport.Size) / 2;
            if (hasIcon)
            {
                _viewport.Position += _viewportOffset.Lerp(Vector2.Zero, amount);
            }
        }

        /// <summary>Scrolls the title horizontally and keeps its line centered in the viewport.</summary>
        /// <remarks>The line box of the fallback fonts can be taller than the viewport, which grows the label.</remarks>
        /// <param name="offset">Horizontal offset supplied by the shared controller.</param>
        internal void SetScroll(float offset)
        {
            Label.Position = new Vector2(offset, (_viewport.Size.Y - Label.Size.Y) / 2f);
        }

        /// <summary>Measures the actual translated string and retains the original scroll distance.</summary>
        /// <returns>Text width extending beyond the tab's clip rectangle.</returns>
        internal float GetOverflow()
        {
            var font = Label.GetThemeFont("font");
            var width = font.GetStringSize(Label.Text, fontSize: Label.GetThemeFontSize("font_size")).X;
            var overflow = Mathf.Max(0f, width - _viewport.Size.X);
            Label.Size = new Vector2(_viewport.Size.X + overflow, _viewport.Size.Y);
            Label.HorizontalAlignment = overflow > 0 ? HorizontalAlignment.Left : HorizontalAlignment.Center;
            return overflow;
        }
    }
}
