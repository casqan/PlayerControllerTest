using System;
using UnityEngine;

namespace Game.Character.Presentation
{
    /// <summary>Locomotion loop clips with the planar speed (m/s) at which each plays at 1x (foot sync), plus air clips.</summary>
    [CreateAssetMenu(menuName = "Game/Character/Locomotion Clip Set", fileName = "LocomotionClipSet")]
    public sealed class LocomotionClipSet : ScriptableObject
    {
        [Serializable]
        public struct LoopClip
        {
            public AnimationClip Clip;
            [Tooltip("Planar speed (m/s) at which the clip is authored. Playback rate = speed / reference.")]
            public float ReferenceSpeed;
        }

        public LoopClip idle = new LoopClip { ReferenceSpeed = 1f };
        public LoopClip walk = new LoopClip { ReferenceSpeed = 2f };
        public LoopClip run = new LoopClip { ReferenceSpeed = 5f };
        public LoopClip sprint = new LoopClip { ReferenceSpeed = 8f };
        public AnimationClip jumpRise;
        public AnimationClip fall;
        [Tooltip("Vertical speed (m/s) at which the air blend is fully rise (+) or fully fall (-).")]
        public float airBlendVelocity = 3f;
        [Tooltip("Seconds to fade between grounded and airborne locomotion.")]
        public float airFadeSeconds = 0.1f;
    }
}
