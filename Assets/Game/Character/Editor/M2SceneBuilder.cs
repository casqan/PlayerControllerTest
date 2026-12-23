using System.IO;
using System.Linq;
using Game.Character.Data;
using Game.Character.Presentation;
using Game.Character.Runtime;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Game.Character.Editor
{
    /// <summary>
    /// Idempotent builder for the M2 wiring (task 06): the player's <see cref="LocomotionClipSet"/> asset, its assignment
    /// on the Player prefab's presenter, and the <c>M2_Actions</c> scene (a copy of M1_Movement whose LocalTickRunner uses
    /// the sword moveset), added to the build settings.
    /// </summary>
    public static class M2SceneBuilder
    {
        private const string Root = "Assets/Kevin Iglesias/Human Animations/Animations/Male/";
        public const string ClipSetPath = "Assets/Game/Content/Characters/PlayerLocomotionClips.asset";
        public const string PrefabPath = "Assets/Game/Content/Characters/Player.prefab";
        public const string MovesetPath = "Assets/Game/Content/Actions/Sword_Moveset.asset";
        public const string M1ScenePath = "Assets/Scenes/M1_Movement.unity";
        public const string M2ScenePath = "Assets/Scenes/M2_Actions.unity";

        [MenuItem("Tools/Character/Build M2 Scene")]
        public static void BuildAll()
        {
            BuildClipSet();
            AssignToPrefab();
            BuildScene();
            AssetDatabase.SaveAssets();
        }

        public static AnimationClip Clip(string relativeFbx)
        {
            string path = Root + relativeFbx;
            foreach (Object o in AssetDatabase.LoadAllAssetsAtPath(path))
                if (o is AnimationClip c && !c.name.StartsWith("__preview__")) return c;
            Debug.LogError("M2SceneBuilder: no clip in " + path);
            return null;
        }

        public static LocomotionClipSet BuildClipSet()
        {
            var set = AssetDatabase.LoadAssetAtPath<LocomotionClipSet>(ClipSetPath);
            if (set == null)
            {
                set = ScriptableObject.CreateInstance<LocomotionClipSet>();
                AssetDatabase.CreateAsset(set, ClipSetPath);
            }

            set.idle = new LocomotionClipSet.LoopClip { Clip = Clip("Idles/HumanM@Idle01.fbx"), ReferenceSpeed = 0f };
            set.walk = new LocomotionClipSet.LoopClip { Clip = Clip("Movement/Walk/HumanM@Walk01_Forward.fbx"), ReferenceSpeed = 2f };
            set.run = new LocomotionClipSet.LoopClip { Clip = Clip("Movement/Run/HumanM@Run01_Forward.fbx"), ReferenceSpeed = 6f };
            set.sprint = new LocomotionClipSet.LoopClip { Clip = Clip("Movement/Sprint/HumanM@Sprint01_Forward.fbx"), ReferenceSpeed = 9f };
            set.jumpRise = Clip("Movement/Jump/HumanM@Jump01 - Begin.fbx");
            set.fall = Clip("Movement/Jump/HumanM@Fall01.fbx");
            EditorUtility.SetDirty(set);
            AssetDatabase.SaveAssets();
            return set;
        }

        public static void AssignToPrefab()
        {
            var set = AssetDatabase.LoadAssetAtPath<LocomotionClipSet>(ClipSetPath);
            GameObject root = PrefabUtility.LoadPrefabContents(PrefabPath);
            try
            {
                var presenter = root.GetComponentInChildren<CharacterPresenter>(true);
                var so = new SerializedObject(presenter);
                so.FindProperty("locomotionClips").objectReferenceValue = set;
                so.ApplyModifiedPropertiesWithoutUndo();
                PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        public static void BuildScene()
        {
            if (!File.Exists(M2ScenePath)) AssetDatabase.CopyAsset(M1ScenePath, M2ScenePath);
            var scene = EditorSceneManager.OpenScene(M2ScenePath, OpenSceneMode.Single);
            var runner = Object.FindFirstObjectByType<LocalTickRunner>();
            var moveset = AssetDatabase.LoadAssetAtPath<MovesetDefinition>(MovesetPath);
            if (moveset == null) Debug.LogError("M2SceneBuilder: moveset missing at " + MovesetPath);
            var so = new SerializedObject(runner);
            so.FindProperty("playerMoveset").objectReferenceValue = moveset;
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);

            var list = EditorBuildSettings.scenes.ToList();
            if (list.All(s => s.path != M2ScenePath)) list.Add(new EditorBuildSettingsScene(M2ScenePath, true));
            EditorBuildSettings.scenes = list.ToArray();
        }
    }
}
