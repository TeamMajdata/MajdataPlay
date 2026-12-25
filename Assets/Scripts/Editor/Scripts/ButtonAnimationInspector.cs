using MajdataPlay.Behaviours.UI;
using System;
using UnityEditor;
using UnityEditorInternal;
using UnityEngine;

#nullable enable
namespace MajdataPlay.Editor
{
    [CustomEditor(typeof(ButtonAnimation))]
    public sealed class ButtonAnimationInspector : UnityEditor.Editor
    {
        private double _previewRepaintUntil;
        private bool _isPreviewing;
        private Vector3 _originalScale;
        private bool _originalActive;
        private int _originalLayer;

        private void OnEnable()
        {
            EditorApplication.update += RepaintPreview;
        }

        private void OnDisable()
        {
            EditorApplication.update -= RepaintPreview;
            FinishPreview();
        }

        public override void OnInspectorGUI()
        {
            DrawDefaultInspector();
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Animation Preview", EditorStyles.boldLabel);

            if (GUILayout.Button("Play Click Animation"))
            {
                StartPreview(static animation => animation.PlayClickAnimationPreview());
            }
            if (GUILayout.Button("Play Extend Animation"))
            {
                StartPreview(static animation => animation.PlayExtendAnimationPreview());
            }
            if (GUILayout.Button("Play Retract Animation"))
            {
                StartPreview(static animation => animation.PlayRetractAnimationPreview());
            }
            if (GUILayout.Button("Play Enabled/Disabled Animation"))
            {
                StartPreview(static animation => animation.PlayEnabledDisabledAnimationPreview());
            }

            using (new EditorGUI.DisabledScope(!_isPreviewing))
            {
                if (GUILayout.Button("Stop Preview"))
                {
                    FinishPreview();
                }
            }

            EditorGUILayout.HelpBox(
                "Previews one press-and-release cycle with Released Scale, Pressed Scale, Animation Duration, and Ease Type. " +
                "The extend preview runs towards Released Scale and the retract preview towards Collapsed Scale, the same " +
                "way SetActive(true) and SetActive(false) animate the button at runtime. The enabled/disabled preview " +
                "switches the button from enabled to disabled and back to enabled using those transitions.",
                MessageType.Info);
        }

        private void StartPreview(Action<ButtonAnimation> play)
        {
            FinishPreview();

            var animation = (ButtonAnimation)target;
            _originalScale = animation.transform.localScale;
            _originalActive = animation.Active;
            _originalLayer = animation.gameObject.layer;
            play(animation);
            _previewRepaintUntil = EditorApplication.timeSinceStartup
                                 + (Mathf.Max(GetAnimationDuration(), 0f) * 2f)
                                 + 0.1d;
            _isPreviewing = true;
        }

        private float GetAnimationDuration()
        {
            serializedObject.Update();
            return serializedObject.FindProperty("_animationDuration").floatValue;
        }

        private void RepaintPreview()
        {
            if (!_isPreviewing)
            {
                return;
            }
            if (EditorApplication.timeSinceStartup > _previewRepaintUntil)
            {
                FinishPreview();
                return;
            }

            EditorApplication.QueuePlayerLoopUpdate();
            SceneView.RepaintAll();
            InternalEditorUtility.RepaintAllViews();
            Repaint();
        }

        private void FinishPreview()
        {
            if (!_isPreviewing)
            {
                return;
            }

            _isPreviewing = false;
            if (target != null)
            {
                ((ButtonAnimation)target).StopAnimationPreview(_originalScale, _originalActive, _originalLayer);
            }
            EditorApplication.QueuePlayerLoopUpdate();
            InternalEditorUtility.RepaintAllViews();
            Repaint();
        }
    }
}
