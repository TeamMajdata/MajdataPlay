#nullable enable
using Godot;
using MajdataPlay.IO.Storage;
using System;

namespace MajdataPlay.Tests.GodotValidation
{
    /// <summary>Loads the feedback subtree and the palette of the converted View scene for note fixtures.</summary>
    internal static class ConvertedFeedbackScene
    {
        /// <summary>Instantiates only the nodes required by the original input effect controller.</summary>
        /// <returns>A detached root owned by the calling test.</returns>
        /// <exception cref="InvalidOperationException">The converted scene lost its feedback subtree or texture.</exception>
        /// <param name="field">Optional playfield receiving the exported slide poses for the original controller tests.</param>
        internal static Node Load(Node? field = null)
        {
            var project = (UnityEngine.Application.dataPath + "/../Godot/").SimplifyPath();
            var scene = FileSystem.File.Open(project.PathJoin("Scenes/unused/View.tscn")).ReadAllText();
            const string parent = "[node name=\"NoteEffects\" type=\"Node3D\" parent=\".\"]";
            const string child = "[node name=\"TouchFeedbackEffects\" type=\"Node2D\" parent=\"NoteEffects\"]";
            if (!scene.Contains(parent) || !scene.Contains(child))
            {
                throw new InvalidOperationException("Missing NoteEffects/TouchFeedbackEffects in the converted View scene.");
            }
            var root = new Node();
            var effects = new Node3D { Name = "NoteEffects" };
            var feedback = new Node2D { Name = "TouchFeedbackEffects" };
            root.AddChild(effects);
            effects.AddChild(feedback);
            try
            {
                foreach (var line in scene.Split('\n'))
                {
                    if (!line.StartsWith("metadata/", StringComparison.Ordinal))
                    {
                        continue;
                    }
                    var split = line.IndexOf(" = ", StringComparison.Ordinal);
                    var key = line[9..split];
                    var value = line[(split + 3)..];
                    if (key is "wifi_positions" or "wifi_result" or "wifi_transforms" || key.StartsWith("slide_", StringComparison.Ordinal))
                    {
                        using var data = GD.StrToVar(value);
                        field?.SetMeta(key, data);
                    }
                    else if (key is "buttonGoodColor" or "buttonGreatColor" or "buttonPerfectColor")
                    {
                        using var data = GD.StrToVar(value);
                        root.SetMeta(key, data);
                    }
                    else if (key is "feedback_units" or "feedback_rate" or "feedback_scales" or "feedback_colors")
                    {
                        using var data = GD.StrToVar(value);
                        feedback.SetMeta(key, data);
                    }
                    else if (key == "feedback_texture")
                    {
                        var asset = "Assets/Sprites/Circle.png";
                        var reference = $"path=\"res://{asset}\" id={value[12..^1]}]";
                        if (!scene.Contains(reference))
                        {
                            throw new InvalidOperationException("Unexpected feedback texture in View.");
                        }
                        using var image = new Image();
                        var error = image.LoadPngFromBuffer(FileSystem.File.Open(project.PathJoin(asset)).ReadAllBytes());
                        if (error != Error.Ok)
                        {
                            throw new InvalidOperationException($"Cannot load feedback texture ({error}).");
                        }
                        var texture = ImageTexture.CreateFromImage(image);
                        using var referenceValue = Variant.From(texture);
                        feedback.SetMeta(key, referenceValue);
                    }
                }
                return root;
            }
            catch
            {
                root.Free();
                throw;
            }
        }
    }
}
