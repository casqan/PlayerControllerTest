using UnityEngine;

namespace Game.Character.Motor.KCC
{
    /// <summary>
    /// Physics layer convention for the sim (Design/01 "Physics world under rollback", Design/03).
    /// The layers are defined in ProjectSettings/TagManager.asset; this class resolves them by name so nothing
    /// hard-codes layer indices.
    /// <list type="bullet">
    /// <item><b>StaticWorld</b> (and <c>Default</c>): static level geometry. KCC collides with it.</item>
    /// <item><b>SimProp</b>: sim-owned kinematic props whose poses live in <c>WorldState.Props</c>. KCC collides with it.</item>
    /// <item><b>Character</b>: KCC motor capsules. KCC ignores it (characters never block each other; soft separation).</item>
    /// <item><b>CosmeticProp</b>: dynamic rigidbody props driven by presentation only. The sim never queries it.</item>
    /// </list>
    /// </summary>
    public static class SimPhysicsLayers
    {
        public const string StaticWorldName = "StaticWorld";
        public const string SimPropName = "SimProp";
        public const string CharacterName = "Character";
        public const string CosmeticPropName = "CosmeticProp";

        public static int StaticWorld => LayerMask.NameToLayer(StaticWorldName);
        public static int SimProp => LayerMask.NameToLayer(SimPropName);
        public static int Character => LayerMask.NameToLayer(CharacterName);
        public static int CosmeticProp => LayerMask.NameToLayer(CosmeticPropName);

        /// <summary>Default + StaticWorld.</summary>
        public static LayerMask DefaultStaticGeometryMask => MaskOf(0, StaticWorld);

        public static LayerMask DefaultSimPropMask => MaskOf(SimProp);

        /// <summary>True if every sim layer is defined in the TagManager.</summary>
        public static bool AllDefined => StaticWorld >= 0 && SimProp >= 0 && Character >= 0 && CosmeticProp >= 0;

        private static LayerMask MaskOf(params int[] layers)
        {
            int mask = 0;
            foreach (int l in layers)
                if (l >= 0) mask |= 1 << l;
            return mask;
        }
    }
}
