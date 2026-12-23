using System;
using System.Collections.Generic;
using Game.Character.Data;
using Game.Character.Sim;
using UnityEngine;

namespace Game.Character.Editor
{
    /// <summary>
    /// Editor-only (M3 task 02, Design/07): samples a weapon bone along an animation clip at 60 Hz and turns its path into
    /// keyed <see cref="HitShapeAuthoring"/> capsules in character space (root-relative, feet origin, z forward), so a
    /// <see cref="HitboxSpecDefinition"/> follows the swing without the sim ever reading bones. The result is plain
    /// authoring data: it is baked into the spec like any hand-authored shape.
    /// </summary>
    public static class WeaponBoneBaker
    {
        public struct Options
        {
            /// <summary>Clip tick (60 Hz) at which the Hitbox window starts; key tick 0.</summary>
            public int StartTick;
            /// <summary>Number of ticks to cover (keys at 0..TickCount-1).</summary>
            public int TickCount;
            /// <summary>Bone-local offset of the blade tip from the bone origin (blade base).</summary>
            public Vector3 LocalTip;
            public float Radius;
            /// <summary>Key every N ticks (the last tick is always keyed); the sim lerps in between.</summary>
            public int KeyEvery;
        }

        /// <summary>
        /// Samples <paramref name="clip"/> on <paramref name="modelRoot"/> (a scene instance whose root is the character's
        /// feet pivot) and returns capsule keys following <paramref name="bone"/>. The model pose is restored.
        /// </summary>
        public static List<HitShapeAuthoring> Bake(GameObject modelRoot, Transform bone, AnimationClip clip, in Options o)
        {
            if (modelRoot == null) throw new ArgumentNullException(nameof(modelRoot));
            if (bone == null || !bone.IsChildOf(modelRoot.transform)) throw new ArgumentException("Bone must be under the model root.", nameof(bone));
            if (clip == null) throw new ArgumentNullException(nameof(clip));
            int count = Mathf.Max(1, o.TickCount);
            int every = Mathf.Max(1, o.KeyEvery);
            float radius = Mathf.Max(0.01f, o.Radius);

            var keys = new List<HitShapeAuthoring>();
            Transform root = modelRoot.transform;
            for (int i = 0; i < count; i++)
            {
                if (i % every != 0 && i != count - 1) continue;
                float time = Mathf.Min((o.StartTick + i) / (float)SimConstants.TicksPerSecond, clip.length);
                Sample(modelRoot, clip, time);

                Vector3 baseP = root.InverseTransformPoint(bone.position);
                Vector3 tipP = root.InverseTransformPoint(bone.TransformPoint(o.LocalTip));
                Vector3 axis = tipP - baseP;
                float len = axis.magnitude;
                Quaternion rot = len > 1e-5f ? Quaternion.FromToRotation(Vector3.up, axis / len) : Quaternion.identity;
                keys.Add(new HitShapeAuthoring(i, HitShapeKind.Capsule, (baseP + tipP) * 0.5f,
                    new Vector3(radius, len * 0.5f, 0f), rot.eulerAngles));
            }

            return keys;
        }

        private static void Sample(GameObject go, AnimationClip clip, float time)
        {
            // AnimationMode samples humanoid / generic clips through the Animator binding and is undone on Stop.
            clip.SampleAnimation(go, time);
        }

        /// <summary>Replace the spec's shapes with baked keys (editor action; marks nothing, the caller saves).</summary>
        public static void Apply(HitboxSpecDefinition spec, List<HitShapeAuthoring> keys)
        {
            if (spec == null) throw new ArgumentNullException(nameof(spec));
            spec.shapes.Clear();
            spec.shapes.AddRange(keys);
        }
    }
}
