using System.Collections.Generic;
using Game.Character.Data;
using Game.Character.Presentation;

namespace Game.Character.Runtime
{
    /// <summary>
    /// <see cref="IActionClipProvider"/> backed by the registry's <see cref="ActionDefinition"/> assets (Clip, ClipSpeed,
    /// BlendInTicks, LoopClip). Built once at startup; cosmetic only, the sim never reads it.
    /// </summary>
    public sealed class ActionClipProvider : IActionClipProvider
    {
        private readonly Dictionary<int, ActionDefinition> _actions = new Dictionary<int, ActionDefinition>();
        private readonly Dictionary<int, string> _names = new Dictionary<int, string>();

        public ActionClipProvider(DefinitionRegistry registry)
        {
            if (registry == null) return;
            foreach (RegistryEntry e in registry.Data.Entries)
            {
                if (e.Asset == null) continue;
                _names[e.Id] = e.Asset.name;
                if (e.Asset is ActionDefinition a) _actions[e.Id] = a;
            }
        }

        public bool TryGetClip(int actionId, out ActionClipInfo info)
        {
            if (_actions.TryGetValue(actionId, out ActionDefinition a) && a.Clip != null)
            {
                info = new ActionClipInfo
                {
                    Clip = a.Clip,
                    Speed = a.ClipSpeed > 0f ? a.ClipSpeed : 1f,
                    BlendInTicks = a.BlendInTicks,
                    Loop = a.LoopClip,
                };
                return true;
            }

            info = default;
            return false;
        }

        /// <summary>Asset name of any registered definition (debug overlay), or null.</summary>
        public string NameOf(int stableId) => _names.TryGetValue(stableId, out string n) ? n : null;
    }
}
