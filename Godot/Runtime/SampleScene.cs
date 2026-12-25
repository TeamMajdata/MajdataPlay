#nullable enable
using Godot;
using MajdataPlay.Scenes.Other;

namespace MajdataPlay.GodotPlayer
{
    /// <summary>Hosts the source HTTP client comparison on the converted canvas.</summary>
    /// <remarks>Nothing is sent until a button is pressed. UnityWebRequest has no equivalent, so its button stays inactive.</remarks>
    public sealed partial class SampleScene : Node
    {
        /// <summary>Gets or sets the address that receives every request.</summary>
        [Export]
        public string TestUrl { get; set; } = "https://httpbin.org/get";

        /// <summary>Gets or sets the number of simultaneous requests in a batch.</summary>
        [Export(PropertyHint.Range, "1,100,or_greater")]
        public int ConcurrentRequests { get; set; } = 20;

        /// <summary>Gets or sets the HTTP method of each request.</summary>
        [Export]
        public string Method { get; set; } = "GET";

        /// <summary>Gets or sets the optional text content of each request.</summary>
        [Export]
        public string Payload { get; set; } = string.Empty;

        /// <summary>The shared request batches.</summary>
        private MultiHttpTest _tester = null!;

        /// <summary>Applies the source canvas scale and camera color, then binds the two shared batches.</summary>
        public override void _Ready()
        {
            var window = GetWindow();
            window.ContentScaleSize = GetMeta("reference_size").AsVector2I();
            window.ContentScaleAspect = Window.ContentScaleAspectEnum.KeepWidth;
            RenderingServer.SetDefaultClearColor(GetMeta("background").AsColor());
            var canvas = GetNode<Control>("Canvas");
            var log = new SceneText(canvas.GetNode<Label>("Text (Legacy)"));
            _tester = new MultiHttpTest(this, log, AddButton(canvas.GetNode<Control>("Curl")), AddButton(canvas.GetNode<Control>("HttpClient")));
            _tester.Start();
        }

        /// <summary>Releases the shared clients.</summary>
        public override void _ExitTree()
        {
            _tester?.OnDestroy();
        }

        /// <summary>Covers a converted Button component with an engine button of the same size.</summary>
        /// <param name="graphic">The converted button image.</param>
        /// <returns>The invisible input control.</returns>
        private static BaseButton AddButton(Control graphic)
        {
            var button = new TextureButton { Name = "Button", FocusMode = Control.FocusModeEnum.None };
            graphic.AddChild(button);
            button.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
            return button;
        }
    }
}
