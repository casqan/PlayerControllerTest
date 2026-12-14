using Game.Character.Data;
using UnityEditor;
using UnityEngine;

namespace Game.Character.Editor
{
    /// <summary>Registry inspector: read-only entry / retired lists plus the tool buttons.</summary>
    [CustomEditor(typeof(DefinitionRegistry))]
    public sealed class DefinitionRegistryEditor : UnityEditor.Editor
    {
        private string _lastHash;

        public override void OnInspectorGUI()
        {
            var registry = (DefinitionRegistry)target;
            IdRegistryData data = registry.Data;

            EditorGUILayout.HelpBox(
                "Stable ids are assigned and retired only through these buttons (or Tools/Character/ID Registry). " +
                "Never edit ids by hand; retired ids are never reused.", MessageType.Info);

            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Assign Missing IDs")) IdRegistryTool.AssignMissingIds(registry, log: true);
                if (GUILayout.Button("Validate")) IdRegistryTool.Validate(registry, log: true);
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Retire Orphaned Entries")) IdRegistryTool.RetireOrphansMenu();
                if (GUILayout.Button("Bake + Content Hash"))
                {
                    var tables = IdRegistryTool.Bake(registry, log: true);
                    _lastHash = tables == null ? "bake failed (see console)" : SimTablesBaker.FormatHash(tables.ContentHash);
                }
            }

            if (!string.IsNullOrEmpty(_lastHash)) EditorGUILayout.LabelField("Content hash", _lastHash);

            EditorGUILayout.Space();
            EditorGUILayout.LabelField($"Next id: {data.NextId}    Entries: {data.Entries.Count}    Retired: {data.RetiredIds.Count}");

            using (new EditorGUI.DisabledScope(true))
            {
                foreach (RegistryEntry e in data.Entries)
                    EditorGUILayout.ObjectField($"{e.Id}  {e.Kind}", e.Asset, typeof(IdentifiedDefinition), false);
            }

            if (data.RetiredIds.Count > 0)
                EditorGUILayout.LabelField("Retired ids", string.Join(", ", data.RetiredIds));
        }
    }

    /// <summary>Shows the stable id read-only on every definition, with a button to register it.</summary>
    [CustomEditor(typeof(IdentifiedDefinition), true)]
    public class IdentifiedDefinitionEditor : UnityEditor.Editor
    {
        private static readonly string[] Excluded = { "m_Script", "_stableId" };

        public override void OnInspectorGUI()
        {
            var def = (IdentifiedDefinition)target;
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField("Stable ID", def.StableId > 0 ? $"{def.StableId}  ({def.Kind})" : "unassigned");
                if (GUILayout.Button(def.StableId > 0 ? "Re-check" : "Assign", GUILayout.Width(80)))
                    IdRegistryTool.AssignMissingIds(IdRegistryTool.FindOrCreateRegistry(), log: true);
            }

            serializedObject.Update();
            DrawPropertiesExcluding(serializedObject, Excluded);
            serializedObject.ApplyModifiedProperties();
        }
    }
}
