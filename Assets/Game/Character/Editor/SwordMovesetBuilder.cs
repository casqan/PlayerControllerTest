using System.Collections.Generic;
using System.Text;
using Game.Character.Data;
using Game.Character.Sim;
using UnityEditor;
using UnityEngine;

namespace Game.Character.Editor
{
    /// <summary>
    /// Deterministic, idempotent builder for the sword content (M2): creates or updates the action assets and the
    /// Sword_Moveset, assigns stable ids through the registry, validates and bakes. Never hand-edit ids.
    /// </summary>
    public static class SwordMovesetBuilder
    {
        const string ActionsDir = "Assets/Game/Content/Actions";
        const string SwordDir = ActionsDir + "/Sword";
        const string MovesetPath = ActionsDir + "/Sword_Moveset.asset";
        const string Anim = "Assets/Kevin Iglesias/Human Animations/Animations/Male/";
        const string Atk = Anim + "Combat/1H/HumanM@Attack1H";

        const CancelCategoryMask Loco = CancelCategoryMask.Locomotion;
        const CancelCategoryMask Basic = CancelCategoryMask.Basic;
        const CancelCategoryMask Evade = CancelCategoryMask.Evade;

        [MenuItem("Tools/Character/Build Sword Moveset")]
        public static void BuildMenu() => Debug.Log(BuildAndReport());

        public static string BuildAndReport()
        {
            var sb = new StringBuilder();
            EnsureFolder(ActionsDir);
            EnsureFolder(SwordDir);

            var a = new Dictionary<string, ActionDefinition>();

            // Lights: name, length, startup end, active end, lunge, clip.
            // M3: reaction / hitbox content first, the sword windows reference the specs by stable id.
            CombatContentBuilder.Build();

            Light(a, "Sword_Light_1", 30, 8, 14, 0.5f, Atk + "01_R.fbx");
            Light(a, "Sword_Light_2", 32, 9, 15, 0.6f, Atk + "02_L.fbx");
            Light(a, "Sword_Light_3", 34, 10, 16, 0.5f, Atk + "03_R.fbx");
            Light(a, "Sword_Light_4", 40, 13, 20, 0.8f, Atk + "04_L.fbx");
            Light(a, "Sword_Heavy_1", 48, 18, 26, 0.7f, Atk + "05_R.fbx", 0.45f);
            Light(a, "Sword_Heavy_2", 54, 20, 30, 0.8f, Atk + "05_L.fbx", 0.5f);
            Light(a, "Sword_Charge_Slash", 60, 22, 34, 1.5f, Atk + "02_R.fbx", 0.55f);
            Light(a, "Sword_Dash_Attack", 38, 10, 20, 3.0f, Atk + "03_L.fbx", 0.45f);
            // Juggle slashes (chain from the launcher) and the knockdown finisher.
            Light(a, "Sword_Rising_1", 30, 7, 13, 0.3f, Atk + "04_R.fbx", 0.4f);
            Light(a, "Sword_Rising_2", 30, 7, 13, 0.3f, Atk + "01_L.fbx", 0.4f);
            Light(a, "Sword_Slam", 56, 20, 28, 0.6f, Atk + "05_R.fbx", 0.5f);

            // Cheap, NieR-like stamina costs (Design/10); sprint drain lives in ResourceTuning.
            Dodge(a, "Ground_Dodge", 21, 6f, new Vector2(0, 1), true, 12, Anim + "Combat/HumanM@Dodge01.fbx");
            Dodge(a, "Backstep", 21, 2.5f, new Vector2(0, -1), false, 10, Anim + "Combat/HumanM@Dodge01.fbx");
            Cost(a["Ground_Dodge"], 12f);
            Cost(a["Backstep"], 8f);
            Jump(a);

            var moveset = BuildMoveset(a);

            AssetDatabase.SaveAssets();
            DefinitionRegistry reg = IdRegistryTool.FindOrCreateRegistry();
            IdRegistryTool.AssignMissingIds(reg, true);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            foreach (var kv in a)
            {
                sb.AppendLine($"{kv.Key} id={kv.Value.StableId} len={kv.Value.lengthTicks} clip={(kv.Value.Clip ? kv.Value.Clip.name : "none")} x{kv.Value.ClipSpeed:0.00}");
                foreach (ValidationIssue i in ActionValidator.Validate(kv.Value)) sb.AppendLine("  " + i);
            }
            sb.AppendLine($"Sword_Moveset id={moveset.StableId}");
            foreach (ValidationIssue i in MovesetValidator.Validate(moveset)) sb.AppendLine("  " + i);
            try
            {
                SimTables t = SimTablesBaker.Bake(reg, null);
                sb.AppendLine("Bake OK: " + (t != null));
            }
            catch (System.Exception e) { sb.AppendLine("Bake FAILED: " + e.Message); }
            return sb.ToString();
        }

        // ---------------------------------------------------------------- actions

        static ActionDefinition GetOrCreate(string name)
        {
            string path = $"{SwordDir}/{name}.asset";
            var def = AssetDatabase.LoadAssetAtPath<ActionDefinition>(path);
            if (def == null)
            {
                def = ScriptableObject.CreateInstance<ActionDefinition>();
                AssetDatabase.CreateAsset(def, path);
            }
            def.windows = new List<ActionWindowAuthoring>();
            return def;
        }

        static AnimationCurve EaseOut() => new AnimationCurve(
            new Keyframe(0f, 0f, 0f, 3f), new Keyframe(1f, 1f, 0f, 0f));

        static void Light(Dictionary<string, ActionDefinition> a, string name, int len, int startupEnd, int activeEnd,
            float lunge, string clipPath, float cancelFrac = 0.4f)
        {
            ActionDefinition d = GetOrCreate(name);
            d.tier = ActionTier.Basic;
            d.lengthTicks = len;
            d.faceIntentDirection = true;
            d.locomotionWeight = 0f;
            d.motionKind = ActionMotionKind.CodeCurve;
            d.motionDistance = lunge;
            d.motionCurve = EaseOut();
            d.motionDirection = new Vector2(0, 1);
            int cancelStart = Mathf.Max(Mathf.RoundToInt(len * cancelFrac), 2);
            int bufStart = Mathf.Min(startupEnd + 1, cancelStart);
            var w = d.windows;
            w.Add(new ActionWindowAuthoring(ActionWindowType.Startup, 0, startupEnd));
            w.Add(new ActionWindowAuthoring(ActionWindowType.Active, startupEnd + 1, activeEnd));
            w.Add(new ActionWindowAuthoring(ActionWindowType.Recovery, activeEnd + 1, len - 1));
            w.Add(new ActionWindowAuthoring(ActionWindowType.Hitbox, startupEnd + 1, activeEnd, param: CombatContentBuilder.SpecId("Hit_" + name.Substring("Sword_".Length))));
            w.Add(new ActionWindowAuthoring(ActionWindowType.InputBuffer, bufStart, len - 1));
            w.Add(new ActionWindowAuthoring(ActionWindowType.Cancel, Mathf.Min(cancelStart, bufStart), len - 1, Basic));
            w.Add(new ActionWindowAuthoring(ActionWindowType.Cancel, 4, len - 1, Evade));
            w.Add(new ActionWindowAuthoring(ActionWindowType.Cancel, Mathf.RoundToInt(len * 0.75f), len - 1, Loco));
            w.Add(new ActionWindowAuthoring(ActionWindowType.Tracking, 0, 4, value: 12f));
            SetClip(d, clipPath);
            Save(d, a, name);
        }

        static void Dodge(Dictionary<string, ActionDefinition> a, string name, int len, float dist, Vector2 dir,
            bool face, int invulnEnd, string clipPath)
        {
            ActionDefinition d = GetOrCreate(name);
            d.tier = ActionTier.Evade;
            d.lengthTicks = len;
            d.faceIntentDirection = face;
            d.armsSprint = face;
            d.locomotionWeight = 0f;
            d.motionKind = ActionMotionKind.CodeCurve;
            d.motionDistance = dist;
            d.motionCurve = EaseOut();
            d.motionDirection = dir;
            var w = d.windows;
            w.Add(new ActionWindowAuthoring(ActionWindowType.Startup, 0, 1));
            w.Add(new ActionWindowAuthoring(ActionWindowType.Active, 2, invulnEnd));
            w.Add(new ActionWindowAuthoring(ActionWindowType.Recovery, invulnEnd + 1, len - 1));
            w.Add(new ActionWindowAuthoring(ActionWindowType.Invulnerable, 2, invulnEnd));
            w.Add(new ActionWindowAuthoring(ActionWindowType.InputBuffer, 0, 8));
            w.Add(new ActionWindowAuthoring(ActionWindowType.Cancel, 12, len - 1, Basic | Evade));
            w.Add(new ActionWindowAuthoring(ActionWindowType.Cancel, 12, len - 1, Loco));
            SetClip(d, clipPath);
            Save(d, a, name);
        }

        static void Cost(ActionDefinition d, float stamina)
        {
            d.startCostResource = ResourceKind.Stamina;
            d.startCostAmount = stamina;
            EditorUtility.SetDirty(d);
        }

        static void Jump(Dictionary<string, ActionDefinition> a)
        {
            ActionDefinition d = GetOrCreate("Jump");
            d.tier = ActionTier.Locomotion;
            d.lengthTicks = 2;
            d.startsJump = true;
            d.locomotionWeight = 1f;
            d.stopAtLedge = false;
            d.motionKind = ActionMotionKind.None;
            d.windows.Add(new ActionWindowAuthoring(ActionWindowType.Cancel, 0, 1, CancelCategoryMask.Locomotion |
                CancelCategoryMask.Jump | Basic | CancelCategoryMask.Skill | Evade | CancelCategoryMask.Ultimate));
            // No clip: the locomotion layer's jumpRise/fall already covers the pose.
            SetClip(d, null);
            Save(d, a, "Jump");
        }

        static void SetClip(ActionDefinition d, string fbxPath)
        {
            AnimationClip clip = null;
            if (fbxPath != null)
            foreach (Object o in AssetDatabase.LoadAllAssetsAtPath(fbxPath))
                if (o is AnimationClip c && !c.name.StartsWith("__preview__")) { clip = c; break; }
            var so = new SerializedObject(d);
            so.FindProperty("clip").objectReferenceValue = clip;
            float speed = 1f;
            if (clip != null) speed = Mathf.Clamp(clip.length / (d.lengthTicks / 60f), 0.7f, 1.6f);
            so.FindProperty("clipSpeed").floatValue = speed;
            so.FindProperty("blendInTicks").intValue = 4;
            so.FindProperty("loopClip").boolValue = false;
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        static void Save(ActionDefinition d, Dictionary<string, ActionDefinition> a, string name)
        {
            EditorUtility.SetDirty(d);
            a[name] = d;
        }

        // ---------------------------------------------------------------- moveset

        static TransitionAuthoring T(ActionDefinition target, AuthoringButton b, IntentType intent = IntentType.Press,
            int hold = 0, TransitionDirection dir = TransitionDirection.Any, CharacterFlagMask req = CharacterFlagMask.None, GroundCondition ground = GroundCondition.Any) =>
            new TransitionAuthoring { target = target, button = b, intent = intent, holdTicks = hold, direction = dir, requiredFlags = req, ground = ground };

        static MovesetDefinition BuildMoveset(Dictionary<string, ActionDefinition> a)
        {
            var m = AssetDatabase.LoadAssetAtPath<MovesetDefinition>(MovesetPath);
            if (m == null)
            {
                m = ScriptableObject.CreateInstance<MovesetDefinition>();
                AssetDatabase.CreateAsset(m, MovesetPath);
            }

            string[] order = { "Sword_Light_1", "Sword_Light_2", "Sword_Light_3", "Sword_Light_4", "Sword_Heavy_1", "Sword_Heavy_2",
                "Sword_Charge_Slash", "Sword_Dash_Attack", "Sword_Rising_1", "Sword_Rising_2", "Sword_Slam",
                "Ground_Dodge", "Backstep", "Jump" };
            m.actions = new List<ActionDefinition>();
            foreach (string n in order) m.actions.Add(a[n]);

            const AuthoringButton L = AuthoringButton.LightAttack, H = AuthoringButton.HeavyAttack;
            const GroundCondition G = GroundCondition.Grounded;
            m.entryTransitions = new List<TransitionAuthoring>
            {
                T(a["Sword_Dash_Attack"], L, req: CharacterFlagMask.Sprinting, ground: G),
                T(a["Sword_Light_1"], L, ground: G),
                T(a["Sword_Charge_Slash"], H, IntentType.Hold, 20, ground: G),
                T(a["Sword_Heavy_1"], H, ground: G),
                T(a["Backstep"], AuthoringButton.Dodge, dir: TransitionDirection.Neutral, ground: G),
                T(a["Ground_Dodge"], AuthoringButton.Dodge, ground: G),
                T(a["Jump"], AuthoringButton.Jump, ground: G),
            };

            m.actionTransitions = new List<ActionTransitions>();
            void Add(string from, params TransitionAuthoring[] ts)
            {
                m.actionTransitions.Add(new ActionTransitions { from = a[from], transitions = new List<TransitionAuthoring>(ts) });
            }

            TransitionAuthoring Charge() => T(a["Sword_Charge_Slash"], H, IntentType.Hold, 20);
            Add("Sword_Light_1", Charge(), T(a["Sword_Light_2"], L), T(a["Sword_Heavy_1"], H));
            Add("Sword_Light_2", Charge(), T(a["Sword_Light_3"], L), T(a["Sword_Heavy_2"], H));
            Add("Sword_Light_3", Charge(), T(a["Sword_Light_4"], L), T(a["Sword_Heavy_1"], H));
            Add("Sword_Light_4", Charge(), T(a["Sword_Slam"], H));
            Add("Sword_Heavy_1", Charge(), T(a["Sword_Heavy_2"], H), T(a["Sword_Rising_1"], L));
            Add("Sword_Heavy_2", Charge(), T(a["Sword_Slam"], H), T(a["Sword_Rising_1"], L));
            // Launcher -> juggle loop: Charge Slash launches, Light keeps the target in the air, Heavy finishes.
            Add("Sword_Charge_Slash", T(a["Sword_Rising_1"], L), T(a["Sword_Heavy_2"], H));
            Add("Sword_Rising_1", T(a["Sword_Rising_2"], L), T(a["Sword_Heavy_2"], H));
            Add("Sword_Rising_2", T(a["Sword_Rising_1"], L), T(a["Sword_Heavy_2"], H));

            EditorUtility.SetDirty(m);
            return m;
        }

        static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            string parent = System.IO.Path.GetDirectoryName(path).Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, System.IO.Path.GetFileName(path));
        }
    }
}
