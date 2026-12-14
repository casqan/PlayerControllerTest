using System.IO;
using UnityEditor;
using UnityEngine;

namespace Game.Character.Editor
{
    /// <summary>
    /// Recreates the assembly definitions for Kinematic Character Controller (KCC). KCC ships without an asmdef and lives
    /// in a gitignored folder (Asset Store EULA), so the asmdefs cannot be committed in place. The tracked templates in
    /// <c>Assets/ThirdParty/KCC-Setup~/</c> (the trailing ~ hides them from Unity) are copied into the KCC folder:
    /// <c>Core/KinematicCharacterController.asmdef</c> and <c>Core/Editor/KinematicCharacterController.Editor.asmdef</c>.
    /// See Assets/ThirdParty/README.md. Note: on a fresh clone the project has compile errors until the asmdefs exist,
    /// so this tool cannot run yet; copy the two files by hand (README) the first time.
    /// </summary>
    [InitializeOnLoad]
    public static class KccAssemblySetup
    {
        public const string KccRoot = "Assets/ThirdParty/KinematicCharacterController";
        public const string TemplateDir = "Assets/ThirdParty/KCC-Setup~";
        private const string RuntimeAsmdef = "KinematicCharacterController.asmdef";
        private const string EditorAsmdef = "KinematicCharacterController.Editor.asmdef";

        static KccAssemblySetup()
        {
            EditorApplication.delayCall += () =>
            {
                if (Directory.Exists(KccRoot + "/Core") && IsMissing())
                {
                    Debug.LogWarning("[KCC] Assembly definitions are missing; creating them from " + TemplateDir + ".");
                    Install();
                }
            };
        }

        [MenuItem("Tools/Character/Setup KCC Assembly")]
        public static void InstallMenu()
        {
            if (!Directory.Exists(KccRoot + "/Core"))
            {
                Debug.LogError("[KCC] " + KccRoot + "/Core not found. Import Kinematic Character Controller from the Asset Store into Assets/ThirdParty first.");
                return;
            }
            Install();
            Debug.Log("[KCC] Assembly definitions are in place.");
        }

        public static bool IsMissing() =>
            !File.Exists(Path.Combine(KccRoot, "Core", RuntimeAsmdef)) ||
            (Directory.Exists(Path.Combine(KccRoot, "Core", "Editor")) && !File.Exists(Path.Combine(KccRoot, "Core", "Editor", EditorAsmdef)));

        public static void Install()
        {
            bool changed = Copy(RuntimeAsmdef, Path.Combine(KccRoot, "Core"));
            if (Directory.Exists(Path.Combine(KccRoot, "Core", "Editor")))
                changed |= Copy(EditorAsmdef, Path.Combine(KccRoot, "Core", "Editor"));
            if (changed) AssetDatabase.Refresh();
        }

        private static bool Copy(string file, string targetDir)
        {
            string src = Path.Combine(TemplateDir, file);
            string dst = Path.Combine(targetDir, file);
            if (!File.Exists(src))
            {
                Debug.LogError("[KCC] Template missing: " + src);
                return false;
            }
            if (File.Exists(dst) && File.ReadAllText(dst) == File.ReadAllText(src)) return false;
            File.Copy(src, dst, overwrite: true);
            return true;
        }
    }
}
