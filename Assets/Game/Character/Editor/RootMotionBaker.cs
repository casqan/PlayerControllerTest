using System;
using System.Collections.Generic;
using System.Reflection;
using Game.Character.Data;
using UnityEditor;
using UnityEngine;

namespace Game.Character.Editor
{
    /// <summary>
    /// Samples a clip's root motion at 60 Hz into an <see cref="ActionMotionCurve"/> (cumulative forward / right metres and yaw
    /// degrees, in the clip's start frame, sample k = total since tick 0).
    /// Sources, in order: humanoid root curves (RootT.x/z, RootQ.xyzw), else the generic root transform curves
    /// (m_LocalPosition / m_LocalRotation at path ""). Assumption: humanoid RootT is in avatar-normalised units, so it is
    /// multiplied by the avatar's human scale (read from the model importer's avatar; 1 when unavailable). The result is
    /// clip-local planar motion only; Y is ignored (vertical motion belongs to gravity / the Velocity composer).
    /// </summary>
    public static class RootMotionBaker
    {
        public const int TickRate = 60;

        public static bool TryBake(AnimationClip clip, out float[] forward, out float[] right, out float[] yaw, out string error)
        {
            forward = right = yaw = null;
            error = null;
            if (clip == null) { error = "No clip."; return false; }

            EditorCurveBinding[] bindings = AnimationUtility.GetCurveBindings(clip);
            AnimationCurve tx = Find(clip, bindings, "RootT.x", "m_LocalPosition.x");
            AnimationCurve tz = Find(clip, bindings, "RootT.z", "m_LocalPosition.z");
            AnimationCurve qx = Find(clip, bindings, "RootQ.x", "m_LocalRotation.x");
            AnimationCurve qy = Find(clip, bindings, "RootQ.y", "m_LocalRotation.y");
            AnimationCurve qz = Find(clip, bindings, "RootQ.z", "m_LocalRotation.z");
            AnimationCurve qw = Find(clip, bindings, "RootQ.w", "m_LocalRotation.w");
            bool humanoid = Has(bindings, "RootT.x") || Has(bindings, "RootT.z");
            if (tx == null && tz == null && qy == null)
            {
                error = $"Clip '{clip.name}' has no root motion curves.";
                return false;
            }

            float scale = humanoid ? HumanScale(clip) : 1f;
            int n = Mathf.Max(2, Mathf.RoundToInt(clip.length * TickRate) + 1);
            forward = new float[n];
            right = new float[n];
            yaw = new float[n];

            float x0 = Eval(tx, 0f), z0 = Eval(tz, 0f);
            float yaw0 = YawDeg(qx, qy, qz, qw, 0f);
            float prev = yaw0, cumYaw = 0f;
            for (int k = 0; k < n; k++)
            {
                float t = Mathf.Min(k / (float)TickRate, clip.length);
                float dx = (Eval(tx, t) - x0) * scale;
                float dz = (Eval(tz, t) - z0) * scale;
                // Rotate the world displacement into the start frame (undo start yaw).
                Vector3 local = Quaternion.Euler(0f, -yaw0, 0f) * new Vector3(dx, 0f, dz);
                right[k] = local.x;
                forward[k] = local.z;
                float y = YawDeg(qx, qy, qz, qw, t);
                cumYaw += Mathf.DeltaAngle(prev, y);
                prev = y;
                yaw[k] = cumYaw;
            }
            return true;
        }

        /// <summary>Bake and save an asset (created or overwritten) in <paramref name="folder"/>.</summary>
        public static ActionMotionCurve BakeToAsset(AnimationClip clip, string folder)
        {
            if (!TryBake(clip, out var f, out var r, out var y, out string error))
            {
                Debug.LogWarning($"[RootMotionBaker] {error}");
                return null;
            }
            string existing = $"{folder}/{Sanitize(clip.name)}_Motion.asset";
            ActionMotionCurve asset = AssetDatabase.LoadAssetAtPath<ActionMotionCurve>(existing);
            if (asset == null)
            {
                asset = ScriptableObject.CreateInstance<ActionMotionCurve>();
                asset.SetSamples(clip, f, r, y);
                AssetDatabase.CreateAsset(asset, existing);
            }
            else
            {
                Undo.RecordObject(asset, "Bake Root Motion");
                asset.SetSamples(clip, f, r, y);
                EditorUtility.SetDirty(asset);
            }
            AssetDatabase.SaveAssets();
            return asset;
        }

        public static ActionMotionCurve BakeNextToClip(AnimationClip clip)
        {
            string clipPath = AssetDatabase.GetAssetPath(clip);
            string folder = string.IsNullOrEmpty(clipPath) ? "Assets" : System.IO.Path.GetDirectoryName(clipPath).Replace('\\', '/');
            return BakeToAsset(clip, folder);
        }

        [MenuItem("Tools/Character/Bake Root Motion")]
        private static void BakeSelected()
        {
            var clip = Selection.activeObject as AnimationClip;
            ActionMotionCurve a = BakeNextToClip(clip);
            if (a != null) { Selection.activeObject = a; EditorGUIUtility.PingObject(a); }
        }

        [MenuItem("Tools/Character/Bake Root Motion (Choose Folder)...")]
        private static void BakeSelectedToFolder()
        {
            var clip = Selection.activeObject as AnimationClip;
            string abs = EditorUtility.OpenFolderPanel("Save motion curve in (inside Assets)", Application.dataPath, "");
            if (string.IsNullOrEmpty(abs)) return;
            if (!abs.StartsWith(Application.dataPath)) { Debug.LogWarning("Pick a folder inside Assets."); return; }
            string rel = "Assets" + abs.Substring(Application.dataPath.Length);
            ActionMotionCurve a = BakeToAsset(clip, rel);
            if (a != null) { Selection.activeObject = a; EditorGUIUtility.PingObject(a); }
        }

        [MenuItem("Tools/Character/Bake Root Motion", true)]
        [MenuItem("Tools/Character/Bake Root Motion (Choose Folder)...", true)]
        private static bool BakeSelectedValidate() => Selection.activeObject is AnimationClip;

        // ---- helpers ----

        private static string Sanitize(string s)
        {
            foreach (char c in System.IO.Path.GetInvalidFileNameChars()) s = s.Replace(c, '_');
            return s;
        }

        private static bool Has(EditorCurveBinding[] b, string prop)
        {
            foreach (var x in b) if (x.propertyName == prop) return true;
            return false;
        }

        private static AnimationCurve Find(AnimationClip clip, EditorCurveBinding[] bindings, string humanoidProp, string genericProp)
        {
            foreach (var b in bindings)
                if (b.propertyName == humanoidProp && b.path == "") return AnimationUtility.GetEditorCurve(clip, b);
            foreach (var b in bindings)
                if (b.propertyName == genericProp && b.path == "") return AnimationUtility.GetEditorCurve(clip, b);
            return null;
        }

        private static float Eval(AnimationCurve c, float t) => c == null ? 0f : c.Evaluate(t);

        private static float YawDeg(AnimationCurve qx, AnimationCurve qy, AnimationCurve qz, AnimationCurve qw, float t)
        {
            if (qy == null) return 0f;
            var q = new Quaternion(Eval(qx, t), Eval(qy, t), Eval(qz, t), qw == null ? 1f : Eval(qw, t));
            float m = Mathf.Sqrt(q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w);
            if (m < 1e-6f) return 0f;
            q = new Quaternion(q.x / m, q.y / m, q.z / m, q.w / m);
            return q.eulerAngles.y;
        }

        /// <summary>Avatar human scale of the model that owns the clip (internal Unity property, read by reflection); 1 if unknown.</summary>
        private static float HumanScale(AnimationClip clip)
        {
            string path = AssetDatabase.GetAssetPath(clip);
            if (string.IsNullOrEmpty(path)) return 1f;
            foreach (UnityEngine.Object o in AssetDatabase.LoadAllAssetsAtPath(path))
            {
                if (o is Avatar avatar && avatar.isHuman)
                {
                    PropertyInfo p = typeof(Avatar).GetProperty("humanScale", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                    if (p != null && p.GetValue(avatar) is float s && s > 0f) return s;
                }
            }
            return 1f;
        }
    }
}
