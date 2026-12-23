using System.Collections.Generic;
using Game.Character.Data;
using Game.Character.Sim;
using UnityEditor;
using UnityEngine;

namespace Game.Character.Editor
{
    /// <summary>
    /// Deterministic, idempotent builder for the M3 combat content (task 07a): the Forced reaction actions (stagger, knockback,
    /// launch, knockdown + get-up, death), the reaction set, the player / dummy archetypes, the explosive barrel and every
    /// sword hitbox spec. Ids are assigned through the registry tool, never by hand. <see cref="SwordMovesetBuilder"/> calls
    /// <see cref="Build"/> first because the sword actions reference the hitbox specs by stable id.
    /// </summary>
    public static class CombatContentBuilder
    {
        public const string Root = "Assets/Game/Content/Combat";
        public const string ReactionDir = Root + "/Reactions";
        public const string HitboxDir = Root + "/Hitboxes";
        public const string ArchetypeDir = Root + "/Archetypes";
        public const string PropDir = Root + "/Props";
        public const string ReactionSetPath = Root + "/Reactions/ReactionSet_Default.asset";
        public const string PlayerArchetypePath = ArchetypeDir + "/Archetype_Player.asset";
        public const string DummyArchetypePath = ArchetypeDir + "/Archetype_Dummy.asset";
        public const string BarrelPath = PropDir + "/Prop_ExplosiveBarrel.asset";

        const string Combat = "Combat/";

        /// <summary>Names of every hitbox spec, in build order. The sword actions look specs up by this name.</summary>
        public static readonly string[] SpecNames =
        {
            "Hit_Light_1", "Hit_Light_2", "Hit_Light_3", "Hit_Light_4", "Hit_Heavy_1", "Hit_Heavy_2", "Hit_Charge_Slash",
            "Hit_Dash_Attack", "Hit_Rising_1", "Hit_Rising_2", "Hit_Slam",
        };

        [MenuItem("Tools/Character/Build Combat Content")]
        public static void BuildMenu() => Debug.Log(BuildAndReport());

        public static string BuildAndReport()
        {
            Build();
            return "Combat content built.";
        }

        public static void Build()
        {
            EnsureFolder(Root);
            EnsureFolder(ReactionDir);
            EnsureFolder(HitboxDir);
            EnsureFolder(ArchetypeDir);
            EnsureFolder(PropDir);

            ActionDefinition stagger = Forced("React_Stagger", 36, "Damage03.fbx", 1f);
            ActionDefinition knockback = Forced("React_Knockback", 60, "Damage05.fbx", 1.33f);
            ActionDefinition launch = Forced("React_Launch", 240, "Knockdown01 - Fall.fbx", 1f, ungrounded: true, loop: true);
            ActionDefinition knockdown = Forced("React_Knockdown", 100, "Knockdown01 - StandUp.fbx", 0.7f);
            ActionDefinition death = Forced("React_Death", 150, "Death02.fbx", 1f);

            // Knockdown + get-up in one action (Design/06): invulnerable while rising, then only a dodge may cancel it.
            knockdown.windows.Add(new ActionWindowAuthoring(ActionWindowType.Invulnerable, 0, 30));
            knockdown.windows.Add(new ActionWindowAuthoring(ActionWindowType.Cancel, 31, 99, CancelCategoryMask.Evade));
            death.windows.Add(new ActionWindowAuthoring(ActionWindowType.Invulnerable, 0, 149));
            foreach (ActionDefinition d in new[] { stagger, knockback, launch, knockdown, death }) EditorUtility.SetDirty(d);

            var set = LoadOrCreate<ReactionSetDefinition>(ReactionSetPath);
            set.reactions = new List<ReactionAuthoring>
            {
                new ReactionAuthoring { tier = ReactionTier.Stagger, forcedAction = stagger },
                new ReactionAuthoring
                {
                    tier = ReactionTier.Knockback, forcedAction = knockback,
                    onWall = new ImpactAuthoring { kind = ImpactKind.Reflect, coefficient = 0.6f, minSpeed = 2f },
                },
                new ReactionAuthoring
                {
                    tier = ReactionTier.Launch, forcedAction = launch, gravityScale = 0.6f,
                    onWall = new ImpactAuthoring { kind = ImpactKind.Reflect, coefficient = 0.5f, minSpeed = 2f },
                    onGround = new ImpactAuthoring { kind = ImpactKind.ForcedAction, forcedAction = knockdown, minSpeed = 0f },
                },
                new ReactionAuthoring { tier = ReactionTier.Knockdown, forcedAction = knockdown },
                new ReactionAuthoring { tier = ReactionTier.Death, forcedAction = death },
            };
            EditorUtility.SetDirty(set);

            Archetype(PlayerArchetypePath, set, ArchetypeFlagMask.PlayerControlled, health: 200f, healthRegen: 0f, poise: 40f);
            Archetype(DummyArchetypePath, set, ArchetypeFlagMask.Dummy, health: 1500f, healthRegen: 0.5f, poise: 0f);

            var barrel = LoadOrCreate<PropDefinition>(BarrelPath);
            barrel.maxHealth = 30f;
            barrel.bodyRadius = 0.45f;
            barrel.bodyHeight = 1f;
            barrel.explosionRadius = 4.5f;
            barrel.explosionDamage = 60f;
            barrel.explosionPoise = 80f;
            barrel.falloff = 0.75f;
            barrel.explosionImpulse = new Vector3(14f, 7f, 0f);
            barrel.hitStopTicks = 6;
            barrel.explosionNeedsLineOfSight = true;
            barrel.collisionKind = 1;
            EditorUtility.SetDirty(barrel);

            Specs(knockdown);

            AssetDatabase.SaveAssets();
            DefinitionRegistry reg = IdRegistryTool.FindOrCreateRegistry();
            IdRegistryTool.AssignMissingIds(reg, true);
            AssetDatabase.SaveAssets();
        }

        // ---------------------------------------------------------------- archetypes

        static void Archetype(string path, ReactionSetDefinition set, ArchetypeFlagMask flags, float health, float healthRegen, float poise)
        {
            var a = LoadOrCreate<CharacterArchetypeDefinition>(path);
            a.flags = flags;
            a.mass = 1f;
            a.massClass = 1;
            a.maxHealth = health;
            a.healthRegenPerTick = healthRegen;
            a.maxPoise = poise;
            a.poiseRegenPerTick = 0.5f;
            a.poiseRegenDelayTicks = 90;
            a.staminaMax = 100f;
            a.staminaRegenPerTick = 0.8f; // 48 / s after a 0.5 s delay: NieR-like fast regen
            a.staminaRegenDelayTicks = 30;
            a.energyMax = 100f;
            a.knockbackImpulse = 5f;  // |impulse| / mass (m/s): below = Stagger
            a.launchImpulse = 30f;    // at or above = Launch (any upward impulse launches too), between = Knockback
            a.reactionSet = set;
            EditorUtility.SetDirty(a);
        }

        // ---------------------------------------------------------------- forced actions

        static ActionDefinition Forced(string name, int len, string clipFile, float speed, bool ungrounded = false, bool loop = false)
        {
            string path = $"{ReactionDir}/{name}.asset";
            var d = LoadOrCreate<ActionDefinition>(path);
            d.windows = new List<ActionWindowAuthoring>();
            d.tier = ActionTier.Forced;
            d.lengthTicks = len;
            d.forcedReaction = true;
            d.ungrounded = ungrounded;
            d.uncancellable = false;
            d.stopAtLedge = false;
            d.faceIntentDirection = false;
            d.locomotionWeight = 0f;
            d.motionKind = ActionMotionKind.None;
            d.windows.Add(new ActionWindowAuthoring(ActionWindowType.Active, 0, len - 1));

            AnimationClip clip = M2SceneBuilder.Clip(Combat + "HumanM@" + clipFile);
            var so = new SerializedObject(d);
            so.FindProperty("clip").objectReferenceValue = clip;
            so.FindProperty("clipSpeed").floatValue = speed;
            so.FindProperty("blendInTicks").intValue = 3;
            so.FindProperty("loopClip").boolValue = loop;
            so.ApplyModifiedPropertiesWithoutUndo();
            return d;
        }

        // ---------------------------------------------------------------- hitbox specs

        static HitboxSpecDefinition Spec(string name, float damage, float poiseDamage, Vector3 impulse, int hitStop,
            ReactionTier min = ReactionTier.None, ActionDefinition reactionOverride = null, float energy = 0f)
        {
            var s = LoadOrCreate<HitboxSpecDefinition>($"{HitboxDir}/{name}.asset");
            s.damage = damage;
            s.poiseDamage = poiseDamage;
            s.impulseLocal = impulse;
            s.hitStopTicks = hitStop;
            s.minReaction = min;
            s.reactionOverride = reactionOverride;
            s.energyGain = energy;
            s.multiHitIntervalTicks = 0;
            s.shapes = new List<HitShapeAuthoring>();
            EditorUtility.SetDirty(s);
            return s;
        }

        /// <summary>Horizontal capsule (axis along character X) swept from <paramref name="fromX"/> to <paramref name="toX"/>.</summary>
        static void Sweep(HitboxSpecDefinition s, int ticks, float radius, float halfLen, float reach, float fromX, float toX, float y, float yEnd = float.NaN)
        {
            if (float.IsNaN(yEnd)) yEnd = y;
            for (int i = 0; i < ticks; i++)
            {
                float t = ticks == 1 ? 0f : i / (float)(ticks - 1);
                float x = Mathf.Lerp(fromX, toX, t);
                // Bulge forward in the middle of the arc.
                float z = reach - 0.35f * Mathf.Abs(x) / Mathf.Max(0.01f, Mathf.Max(Mathf.Abs(fromX), Mathf.Abs(toX)));
                s.shapes.Add(new HitShapeAuthoring(i, HitShapeKind.Capsule, new Vector3(x, Mathf.Lerp(y, yEnd, t), z),
                    new Vector3(radius, halfLen, 0f), new Vector3(0f, 0f, 90f)));
            }
        }

        /// <summary>Vertical capsule in front of the character moving from <paramref name="y"/> to <paramref name="yEnd"/>.</summary>
        static void Rise(HitboxSpecDefinition s, int ticks, float radius, float halfLen, float reach, float y, float yEnd)
        {
            for (int i = 0; i < ticks; i++)
            {
                float t = ticks == 1 ? 0f : i / (float)(ticks - 1);
                s.shapes.Add(new HitShapeAuthoring(i, HitShapeKind.Capsule, new Vector3(0f, Mathf.Lerp(y, yEnd, t), reach),
                    new Vector3(radius, halfLen, 0f)));
            }
        }

        static void Specs(ActionDefinition knockdown)
        {
            // Lights: stagger, short hit-stop. Impulse (attacker frame, z forward) / mass < KnockbackImpulse (4).
            HitboxSpecDefinition s = Spec("Hit_Light_1", 8f, 12f, new Vector3(0f, 0f, 2.5f), 3, energy: 2f);
            Sweep(s, 6, 0.5f, 0.6f, 1.45f, 0.7f, -0.7f, 1.1f);
            s = Spec("Hit_Light_2", 8f, 12f, new Vector3(0f, 0f, 2.5f), 3, energy: 2f);
            Sweep(s, 6, 0.5f, 0.6f, 1.45f, -0.7f, 0.7f, 1.1f);
            s = Spec("Hit_Light_3", 9f, 12f, new Vector3(0f, 0f, 2.8f), 3, energy: 2f);
            Sweep(s, 6, 0.5f, 0.6f, 1.45f, 0.7f, -0.7f, 1.0f, 1.2f);
            s = Spec("Hit_Light_4", 14f, 18f, new Vector3(0f, 0f, 3.5f), 5, ReactionTier.Stagger, energy: 3f);
            Sweep(s, 7, 0.55f, 0.7f, 1.55f, -0.8f, 0.8f, 1.1f);

            // Heavies: knockback (4 <= |impulse| < 12), 8 ticks of hit-stop. Heavy_2 is the wall-bounce finisher.
            s = Spec("Hit_Heavy_1", 22f, 30f, new Vector3(0f, 0f, 12f), 8, ReactionTier.Knockback, energy: 5f);
            Sweep(s, 8, 0.6f, 0.8f, 1.6f, 0.9f, -0.9f, 1.2f, 0.9f);
            s = Spec("Hit_Heavy_2", 28f, 40f, new Vector3(0f, 0f, 20f), 8, ReactionTier.Knockback, energy: 6f);
            Sweep(s, 8, 0.65f, 0.8f, 1.7f, -0.9f, 0.9f, 1.2f);

            // Launcher: vertical impulse forces Launch; 10 ticks of hit-stop.
            s = Spec("Hit_Charge_Slash", 30f, 60f, new Vector3(0f, 7f, 3f), 10, ReactionTier.Launch, energy: 8f);
            Rise(s, 8, 0.8f, 0.6f, 1.8f, 1.0f, 1.8f);

            s = Spec("Hit_Dash_Attack", 14f, 20f, new Vector3(0f, 0f, 4.5f), 5, ReactionTier.Stagger, energy: 3f);
            Sweep(s, 6, 0.6f, 0.8f, 1.7f, -0.6f, 0.6f, 1.1f);

            // Juggle slashes: a small upward impulse re-sets the victim's vertical velocity so it stays in the air.
            s = Spec("Hit_Rising_1", 10f, 20f, new Vector3(0f, 6f, 1.2f), 4, ReactionTier.Launch, energy: 3f);
            Rise(s, 6, 0.9f, 0.9f, 1.4f, 1.0f, 2.2f);
            s = Spec("Hit_Rising_2", 10f, 20f, new Vector3(0f, 6f, 1.2f), 4, ReactionTier.Launch, energy: 3f);
            Rise(s, 6, 0.9f, 0.9f, 1.4f, 1.0f, 2.2f);

            // Knockdown finisher: the spec overrides the Forced action with the knockdown (lying then get-up).
            s = Spec("Hit_Slam", 30f, 60f, new Vector3(0f, 0f, 3f), 10, ReactionTier.Knockback, knockdown, energy: 6f);
            Sweep(s, 6, 0.9f, 0.9f, 1.8f, 0f, 0f, 1.4f, 0.4f);
        }

        // ---------------------------------------------------------------- helpers

        public static T LoadOrCreate<T>(string path) where T : ScriptableObject
        {
            var o = AssetDatabase.LoadAssetAtPath<T>(path);
            if (o != null) return o;
            o = ScriptableObject.CreateInstance<T>();
            AssetDatabase.CreateAsset(o, path);
            return o;
        }

        public static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            string parent = System.IO.Path.GetDirectoryName(path).Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, System.IO.Path.GetFileName(path));
        }

        /// <summary>Stable id of a hitbox spec asset by name (0 when missing).</summary>
        public static int SpecId(string name)
        {
            var s = AssetDatabase.LoadAssetAtPath<HitboxSpecDefinition>($"{HitboxDir}/{name}.asset");
            return s != null ? s.StableId : 0;
        }
    }
}
