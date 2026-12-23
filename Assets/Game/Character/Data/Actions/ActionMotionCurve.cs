using System;
using UnityEngine;

namespace Game.Character.Data
{
    /// <summary>
    /// Baked root-motion curve: cumulative forward / right metres and yaw degrees per 60 Hz action tick (sample k = total
    /// since tick 0). Filled by the clip bake tool (M2 task 05); referenced by <see cref="ActionDefinition"/>.
    /// </summary>
    [CreateAssetMenu(menuName = "Game/Character/Action Motion Curve", fileName = "ActionMotionCurve")]
    public sealed class ActionMotionCurve : ScriptableObject
    {
        [SerializeField] private AnimationClip sourceClip;
        [SerializeField] private float[] forward = Array.Empty<float>();
        [SerializeField] private float[] right = Array.Empty<float>();
        [SerializeField] private float[] yaw = Array.Empty<float>();

        public AnimationClip SourceClip => sourceClip;
        public int SampleCount => Mathf.Min(forward.Length, Mathf.Min(right.Length, yaw.Length));

        public void Get(int index, out float f, out float r, out float y)
        {
            f = forward[index];
            r = right[index];
            y = yaw[index];
        }

        /// <summary>Replace the data (tool / tests). Arrays must have equal length.</summary>
        public void SetSamples(AnimationClip clip, float[] forwardM, float[] rightM, float[] yawDeg)
        {
            if (forwardM.Length != rightM.Length || forwardM.Length != yawDeg.Length)
                throw new ArgumentException("Motion curve arrays must have equal length.");
            sourceClip = clip;
            forward = (float[])forwardM.Clone();
            right = (float[])rightM.Clone();
            yaw = (float[])yawDeg.Clone();
        }
    }
}
