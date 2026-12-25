#if UNITY_EDITOR
#nullable enable
// Editor 目录通过 asmref 并入 Runtime 程序集，保持 MajCameraRenderer 的 partial 是同一类型。
// Player 排除依赖整文件的 UNITY_EDITOR 守卫，而不是仅依赖目录名。
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace MajdataPlay.Rendering
{
    internal sealed partial class MajCameraRenderer
    {
        partial void PrepareForSceneView()
        {
            if (_camera.cameraType == CameraType.SceneView)
            {
                // Scene View 的 World Space UI 需要在剔除之前发射到相机。
                ScriptableRenderContext.EmitWorldGeometryForSceneView(_camera);
            }
        }

        partial void DrawEditorGizmos()
        {
            if (Handles.ShouldRenderGizmos())
            {
                _context.DrawGizmos(_camera, GizmoSubset.PreImageEffects);
                _context.DrawGizmos(_camera, GizmoSubset.PostImageEffects);
            }
        }

        /// <summary>Uses compatible rendering for editor gizmos and manually rendered Metal display cameras.</summary>
        /// <param name="enabled">Whether the renderer may use native screen attachments.</param>
        partial void DisableNativePassForEditorGizmos(ref bool enabled)
        {
            // Gizmos can read scene depth. On Metal, Camera.Render on a disabled display
            // camera can target a different backing buffer from the active Game view.
            if (Handles.ShouldRenderGizmos() || (enabled && !_camera.enabled && UsesMainScreenTarget()
                && SystemInfo.graphicsDeviceType == GraphicsDeviceType.Metal))
            {
                enabled = false;
            }
        }
    }
}
#endif
