using System.Collections.Generic;
using System.IO;
using System.Text;
using Game.Character.Data;
using Game.Character.Sim;
using UnityEditor;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace Game.Character.Editor
{
    /// <summary>
    /// ID registry tool (Design/14): assigns stable integer ids to <see cref="IdentifiedDefinition"/> assets
    /// (asset GUID → int, from the registry's monotonic counter — never from asset/build order), validates the
    /// registry against the project, retires ids of deleted assets (never reused), and bakes the runtime tables to
    /// print the content hash client and server compare on connect.
    /// </summary>
    public static class IdRegistryTool
    {
        public const string DefaultRegistryPath = "Assets/Game/Content/DefinitionRegistry.asset";
        private const string Menu = "Tools/Character/ID Registry/";

        // ---------------- Menu ----------------

        [MenuItem(Menu + "Assign Missing IDs", priority = 0)]
        public static void AssignMissingIdsMenu() => AssignMissingIds(FindOrCreateRegistry(), log: true);

        [MenuItem(Menu + "Validate", priority = 1)]
        public static void ValidateMenu() => Validate(FindOrCreateRegistry(), log: true);

        [MenuItem(Menu + "Retire Orphaned Entries", priority = 2)]
        public static void RetireOrphansMenu()
        {
            DefinitionRegistry registry = FindOrCreateRegistry();
            List<string> orphans = FindOrphanGuids(registry);
            if (orphans.Count == 0)
            {
                Debug.Log("[ID Registry] No orphaned entries.");
                return;
            }

            if (!EditorUtility.DisplayDialog("Retire orphaned entries",
                    $"Retire {orphans.Count} id(s) whose assets were deleted? Retired ids are never reused.", "Retire", "Cancel"))
                return;
            RetireOrphans(registry, log: true);
        }

        [MenuItem(Menu + "Bake Tables + Content Hash", priority = 20)]
        public static void BakeMenu() => Bake(FindOrCreateRegistry(), log: true);

        [MenuItem(Menu + "Select Registry Asset", priority = 40)]
        public static void SelectRegistryMenu() => Selection.activeObject = FindOrCreateRegistry();

        // ---------------- API ----------------

        /// <summary>The project's registry; creates it at <see cref="DefaultRegistryPath"/> if none exists.</summary>
        public static DefinitionRegistry FindOrCreateRegistry()
        {
            string[] guids = AssetDatabase.FindAssets("t:" + nameof(DefinitionRegistry));
            if (guids.Length > 1)
                Debug.LogError("[ID Registry] More than one DefinitionRegistry asset exists; there must be exactly one. Using the first: " +
                               AssetDatabase.GUIDToAssetPath(guids[0]));
            if (guids.Length > 0)
                return AssetDatabase.LoadAssetAtPath<DefinitionRegistry>(AssetDatabase.GUIDToAssetPath(guids[0]));

            Directory.CreateDirectory(Path.GetDirectoryName(DefaultRegistryPath) ?? "Assets");
            var registry = ScriptableObject.CreateInstance<DefinitionRegistry>();
            AssetDatabase.CreateAsset(registry, DefaultRegistryPath);
            AssetDatabase.SaveAssets();
            Debug.Log("[ID Registry] Created " + DefaultRegistryPath);
            return registry;
        }

        /// <summary>Every main-asset <see cref="IdentifiedDefinition"/> in the project, ordered by GUID.</summary>
        public static List<(string guid, IdentifiedDefinition asset)> FindAllDefinitions()
        {
            var result = new List<(string, IdentifiedDefinition)>();
            foreach (string guid in AssetDatabase.FindAssets("t:" + nameof(IdentifiedDefinition)))
            {
                var asset = AssetDatabase.LoadAssetAtPath<IdentifiedDefinition>(AssetDatabase.GUIDToAssetPath(guid));
                if (asset != null) result.Add((guid, asset));
            }

            result.Sort((a, b) => string.CompareOrdinal(a.Item1, b.Item1));
            return result;
        }

        /// <summary>
        /// Register every definition: unregistered assets get a fresh id (or keep an authored id that is free and not
        /// retired); registered assets get the registry's id written back if theirs differs. Returns the number changed.
        /// </summary>
        public static int AssignMissingIds(DefinitionRegistry registry, bool log)
        {
            int changed = 0;
            var sb = new StringBuilder();
            Undo.RecordObject(registry, "Assign stable ids");
            foreach ((string guid, IdentifiedDefinition asset) in FindAllDefinitions())
            {
                RegistryEntry existing = registry.Data.FindByGuid(guid);
                if (existing != null && existing.Kind != asset.Kind)
                {
                    sb.AppendLine($"SKIPPED '{asset.name}': registered as {existing.Kind} but is {asset.Kind}. Fix manually.");
                    continue;
                }

                int id = registry.Data.Register(guid, asset.Kind, asset, asset.StableId);
                if (asset.StableId != id)
                {
                    Undo.RecordObject(asset, "Assign stable id");
                    sb.AppendLine($"'{asset.name}' ({asset.Kind}): {asset.StableId} -> {id}");
                    asset.SetStableId(id);
                    EditorUtility.SetDirty(asset);
                    changed++;
                }
            }

            EditorUtility.SetDirty(registry);
            AssetDatabase.SaveAssets();
            if (log)
                Debug.Log(changed == 0 && sb.Length == 0
                    ? "[ID Registry] All definitions already have stable ids."
                    : $"[ID Registry] Assigned {changed} id(s):\n{sb}");
            return changed;
        }

        public static List<RegistryIssue> Validate(DefinitionRegistry registry, bool log)
        {
            var live = new List<LiveDefinition>();
            foreach ((string guid, IdentifiedDefinition asset) in FindAllDefinitions())
                live.Add(new LiveDefinition(guid, asset.StableId, asset.Kind, asset.name));

            List<RegistryIssue> issues = registry.Data.Validate(live);
            if (log)
            {
                if (issues.Count == 0)
                    Debug.Log($"[ID Registry] OK: {live.Count} definition(s), {registry.Data.RetiredIds.Count} retired id(s), next id {registry.Data.NextId}.");
                else
                {
                    var sb = new StringBuilder($"[ID Registry] {issues.Count} issue(s):\n");
                    foreach (RegistryIssue i in issues) sb.AppendLine(i.ToString());
                    Debug.LogError(sb.ToString());
                }
            }

            return issues;
        }

        public static List<string> FindOrphanGuids(DefinitionRegistry registry)
        {
            var orphans = new List<string>();
            foreach (RegistryEntry e in registry.Data.Entries)
            {
                string path = AssetDatabase.GUIDToAssetPath(e.Guid);
                if (string.IsNullOrEmpty(path) || AssetDatabase.LoadAssetAtPath<IdentifiedDefinition>(path) == null)
                    orphans.Add(e.Guid);
            }

            return orphans;
        }

        public static int RetireOrphans(DefinitionRegistry registry, bool log)
        {
            Undo.RecordObject(registry, "Retire orphaned ids");
            var sb = new StringBuilder();
            List<string> orphans = FindOrphanGuids(registry);
            foreach (string guid in orphans) sb.AppendLine($"retired id {registry.Data.Retire(guid)} ({guid})");
            EditorUtility.SetDirty(registry);
            AssetDatabase.SaveAssets();
            if (log) Debug.Log($"[ID Registry] Retired {orphans.Count} id(s):\n{sb}");
            return orphans.Count;
        }

        /// <summary>Bake the registry's definitions; logs table sizes and the content hash. Returns null on failure.</summary>
        public static SimTables Bake(DefinitionRegistry registry, bool log)
        {
            try
            {
                SimTables tables = SimTablesBaker.Bake(registry);
                if (log)
                {
                    var sb = new StringBuilder(
                        $"[ID Registry] Baked {tables.DefinitionCount} definition(s). Content hash: {SimTablesBaker.FormatHash(tables.ContentHash)}\n");
                    for (int k = 0; k < DefinitionKinds.Count; k++)
                    {
                        IBakedTable t = tables.GetTable((DefinitionKind)k);
                        if (t != null) sb.AppendLine($"  {t.Kind}: {t.Count} row(s) of {t.RowType.Name} ({t.RowSize} B)");
                    }

                    Debug.Log(sb.ToString());
                }

                return tables;
            }
            catch (System.Exception ex)
            {
                Debug.LogError("[ID Registry] Bake failed: " + ex.Message);
                return null;
            }
        }
    }
}
