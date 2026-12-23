using System.Collections.Generic;
using Game.Character.Data;
using UnityEditor;
using UnityEngine;

namespace Game.Character.Editor
{
    internal static class ValidationGUI
    {
        public static void Draw(List<ValidationIssue> issues)
        {
            if (issues.Count == 0)
            {
                EditorGUILayout.HelpBox("No validation issues.", MessageType.None);
                return;
            }
            foreach (ValidationIssue i in issues)
            {
                MessageType t = i.Severity == ValidationSeverity.Error ? MessageType.Error
                    : i.Severity == ValidationSeverity.Warning ? MessageType.Warning : MessageType.Info;
                EditorGUILayout.HelpBox($"{i.Location}: {i.Message}", t);
            }
        }
    }

    [CustomEditor(typeof(MovesetDefinition))]
    public sealed class MovesetDefinitionEditor : IdentifiedDefinitionEditor
    {
        private List<ValidationIssue> _issues;

        public override void OnInspectorGUI()
        {
            base.OnInspectorGUI();
            EditorGUILayout.Space();
            if (GUILayout.Button("Validate") || _issues == null)
                _issues = MovesetValidator.Validate((MovesetDefinition)target);
            ValidationGUI.Draw(_issues);
        }
    }

    [CustomEditor(typeof(ActionDefinition))]
    public sealed class ActionDefinitionEditor : IdentifiedDefinitionEditor
    {
        public override void OnInspectorGUI()
        {
            base.OnInspectorGUI();
            var a = (ActionDefinition)target;
            EditorGUILayout.Space();
            if (GUILayout.Button("Open in Action Timeline")) ActionTimelineWindow.Open(a);
            if (a.motionKind == Game.Character.Sim.ActionMotionKind.BakedRootMotion)
            {
                using (new EditorGUI.DisabledScope(a.Clip == null))
                {
                    if (GUILayout.Button("Bake Root Motion from Clip"))
                    {
                        ActionMotionCurve curve = RootMotionBaker.BakeNextToClip(a.Clip);
                        if (curve != null)
                        {
                            Undo.RecordObject(a, "Assign motion curve");
                            a.motionAsset = curve;
                            EditorUtility.SetDirty(a);
                        }
                    }
                }
            }
            EditorGUILayout.Space();
            ValidationGUI.Draw(ActionValidator.Validate(a));
        }
    }
}
