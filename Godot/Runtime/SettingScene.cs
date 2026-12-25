#nullable enable
using Godot;
using MajdataPlay.IO;
using MajdataPlay.Scenes.Setting;

namespace MajdataPlay.GodotPlayer
{
    /// <summary>Displays the shared settings controller in the original menu, title and option prefabs.</summary>
    public sealed partial class SettingScene : Node
    {
        /// <summary>The source panel containing the menu and description.</summary>
        private const string Panel = "CanvasTemplate/Main_Display/";

        /// <summary>Source controller responsible for navigation, option changes and conditional visibility.</summary>
        private SettingManager _manager = null!;

        /// <summary>Last model revision rendered by the view.</summary>
        private int _revision = -1;

        /// <summary>Loads the same prefab set and current song used by the setting scene.</summary>
        public override void _Ready()
        {
            var session = PlayerSession.Instance;
            session.Enter(this);
            _ = session.RevealAsync(this, 3);
            var description = GetNode<Label>(Panel + "Description");
            description.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            var menuList = GetNode<Control>(Panel + "MenuList");
            var menu = GD.Load<PackedScene>("res://Prefabs/Setting/Menu.tscn").Instantiate<Control>();
            menuList.GetNode("Menus").AddChild(menu);
            var song = session.Songs.IsEmpty ? null : session.Song;
            _manager = new SettingManager(song, menu.GetNode<Control>("Options"), description);
            _manager.BindTitles(menuList.GetNode<Control>("TitleDisplayers"));
            UiInputRouter.Register(_manager, this);
        }

        /// <summary>Redraws the controls if the shared settings controller changed an option.</summary>
        /// <param name="delta">Time since the preceding frame.</param>
        public override void _Process(double delta)
        {
            if (!IsInsideTree())
            {
                return;
            }
            var changed = _revision != _manager.Revision;
            _manager.UpdateTitles((float)delta, changed);
            _revision = _manager.Revision;
            _manager.Current.LateUpdate();
        }

        /// <summary>Disposes the scene-bound option enumerators.</summary>
        public override void _ExitTree()
        {
            if (_manager != null)
            {
                UiInputRouter.Unregister(_manager);
                _manager.Dispose();
            }
            if (!PlayerSession.Instance.IsQuitting)
            {
                Recording.Recorder.OnSettingsChanged();
            }
        }
    }
}
