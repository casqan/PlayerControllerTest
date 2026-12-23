using System;
using System.Collections.Generic;
using UnityEngine;

namespace Game.Character.Presentation
{
    /// <summary>Cosmetic clip data for one action (Design/13). Presentation never references the Data assembly.</summary>
    public struct ActionClipInfo
    {
        public AnimationClip Clip;
        /// <summary>Playback speed multiplier; clip time = action seconds x Speed.</summary>
        public float Speed;
        /// <summary>Crossfade/fade-in length in 60 Hz ticks.</summary>
        public int BlendInTicks;
        public bool Loop;
    }

    /// <summary>Maps a stable action id to its clip. Implemented by content (ActionDefinition assets) or <see cref="ActionClipTable"/>.</summary>
    public interface IActionClipProvider
    {
        bool TryGetClip(int actionId, out ActionClipInfo info);
    }

    /// <summary>Simple serialized id -> clip table for manual setup and tests.</summary>
    [CreateAssetMenu(menuName = "Game/Character/Action Clip Table", fileName = "ActionClipTable")]
    public sealed class ActionClipTable : ScriptableObject, IActionClipProvider
    {
        [Serializable]
        public struct Entry
        {
            public int ActionId;
            public AnimationClip Clip;
            public float Speed;
            public int BlendInTicks;
            public bool Loop;
        }

        [SerializeField] private List<Entry> entries = new List<Entry>();
        private Dictionary<int, Entry> _lookup;

        public List<Entry> Entries => entries;

        /// <summary>Call after changing <see cref="Entries"/> at runtime.</summary>
        public void Invalidate() => _lookup = null;

        public bool TryGetClip(int actionId, out ActionClipInfo info)
        {
            if (_lookup == null)
            {
                _lookup = new Dictionary<int, Entry>(entries.Count);
                foreach (Entry e in entries) _lookup[e.ActionId] = e;
            }
            if (_lookup.TryGetValue(actionId, out Entry r) && r.Clip != null)
            {
                info = new ActionClipInfo
                {
                    Clip = r.Clip, Speed = r.Speed > 0f ? r.Speed : 1f, BlendInTicks = r.BlendInTicks, Loop = r.Loop
                };
                return true;
            }
            info = default;
            return false;
        }
    }
}
