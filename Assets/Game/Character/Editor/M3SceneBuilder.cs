using System.Collections.Generic;
using System.IO;
using System.Linq;
using Game.Character.Data;
using Game.Character.Motor.KCC;
using Game.Character.Presentation;
using Game.Character.Runtime;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Game.Character.Editor
{
    /// <summary>
    /// Idempotent builder for the M3 wiring (task 07a): ragdoll + combat presentation on the Player prefab, the Dummy prefab
    /// variant, the explosive barrel / spark / explosion prefabs, the physics layer matrix and the <c>M3_Combat</c> scene (a copy
    /// of the M2 scene with the obstacle course replaced by a combat gym), added to the build settings.
    /// </summary>
    public static class M3SceneBuilder
    {
        public const string PrefabDir = "Assets/Game/Content/Characters";
        public const string PlayerPrefabPath = PrefabDir + "/Player.prefab";
        public const string DummyPrefabPath = PrefabDir + "/Dummy.prefab";
        public const string PropPrefabDir = "Assets/Game/Content/Props";
        public const string BarrelPrefabPath = PropPrefabDir + "/ExplosiveBarrel.prefab";
        public const string ExplosionPrefabPath = PropPrefabDir + "/BarrelExplosion.prefab";
        public const string SparkPrefabPath = PropPrefabDir + "/HitSpark.prefab";
        public const string MaterialDir = "Assets/Game/Content/Scenes";
        public const string M2ScenePath = "Assets/Scenes/M2_Actions.unity";
        public const string M3ScenePath = "Assets/Scenes/M3_Combat.unity";

        [MenuItem("Tools/Character/Build M3 Scene")]
        public static void BuildAll()
        {
            M2SceneBuilder.BuildAll();
            SwordMovesetBuilder.BuildAndReport();
            SetLayerMatrix();
            BuildPlayerPrefab();
            BuildDummyPrefab();
            BuildPropPrefabs();
            BuildScene();
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
        }

        // ---------------------------------------------------------------- physics layers

        /// <summary>Character collides with CosmeticProp (the shove proxy and ragdolls); everything else keeps its setting.</summary>
        public static void SetLayerMatrix()
        {
            int character = LayerMask.NameToLayer(SimPhysicsLayers.CharacterName);
            int cosmetic = LayerMask.NameToLayer(SimPhysicsLayers.CosmeticPropName);
            if (character < 0 || cosmetic < 0) { Debug.LogError("M3SceneBuilder: Character / CosmeticProp layers missing."); return; }
            Object dyn = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/DynamicsManager.asset")[0];
            var so = new SerializedObject(dyn);
            SerializedProperty m = so.FindProperty("m_LayerCollisionMatrix");
            m.GetArrayElementAtIndex(character).intValue |= 1 << cosmetic;
            m.GetArrayElementAtIndex(cosmetic).intValue |= 1 << character;
            so.ApplyModifiedPropertiesWithoutUndo();
            AssetDatabase.SaveAssets();
        }

        // ---------------------------------------------------------------- player / dummy prefabs

        public static void BuildPlayerPrefab()
        {
            GameObject root = PrefabUtility.LoadPrefabContents(PlayerPrefabPath);
            try
            {
                foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
                    GameObjectUtility.RemoveMonoBehavioursWithMissingScript(t.gameObject);
                Animator anim = root.GetComponentInChildren<Animator>(true);
                AddCombatPresentation(root, anim);
                PrefabUtility.SaveAsPrefabAsset(root, PlayerPrefabPath);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        static void AddCombatPresentation(GameObject root, Animator anim)
        {
            if (root.GetComponent<CosmeticHitStop>() == null) root.AddComponent<CosmeticHitStop>();
            if (root.GetComponent<CosmeticShoveProxy>() == null) root.AddComponent<CosmeticShoveProxy>();
            FlinchLayer flinch = Ensure<FlinchLayer>(root);
            RagdollSwap rag = Ensure<RagdollSwap>(root);

            Transform spine = anim.GetBoneTransform(HumanBodyBones.Chest) ?? anim.GetBoneTransform(HumanBodyBones.Spine);
            SetRef(flinch, "animator", anim);
            SetRef(flinch, "bone", spine);
            SetRef(root.GetComponent<CosmeticHitStop>(), "animator", anim);
            SetRef(rag, "animator", anim);
            SetRef(rag, "modelRoot", anim.transform);
            if (anim.GetComponentInChildren<Rigidbody>(true) == null) BuildRagdoll(anim);
        }

        static T Ensure<T>(Component c) where T : Component => c.GetComponent<T>() != null ? c.GetComponent<T>() : c.gameObject.AddComponent<T>();
        static T Ensure<T>(GameObject g) where T : Component => g.GetComponent<T>() != null ? g.GetComponent<T>() : g.AddComponent<T>();

        static void SetRef(Object target, string field, Object value)
        {
            var so = new SerializedObject(target);
            so.FindProperty(field).objectReferenceValue = value;
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        public static void BuildDummyPrefab()
        {
            GameObject src = AssetDatabase.LoadAssetAtPath<GameObject>(PlayerPrefabPath);
            // A preview scene keeps the user's open scene untouched.
            UnityEngine.SceneManagement.Scene preview = EditorSceneManager.NewPreviewScene();
            var instance = (GameObject)PrefabUtility.InstantiatePrefab(src, preview);
            try
            {
                instance.name = "Dummy";
                Material red = DummyMaterial(instance);
                if (red != null)
                    foreach (SkinnedMeshRenderer r in instance.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                        r.sharedMaterials = r.sharedMaterials.Select(_ => red).ToArray();
                // The dummy has no camera target child use; keep it (harmless).
                PrefabUtility.SaveAsPrefabAsset(instance, DummyPrefabPath);
            }
            finally
            {
                Object.DestroyImmediate(instance);
                EditorSceneManager.ClosePreviewScene(preview);
            }
        }

        static Material DummyMaterial(GameObject instance)
        {
            var smr = instance.GetComponentInChildren<SkinnedMeshRenderer>(true);
            if (smr == null || smr.sharedMaterial == null) return null;
            const string path = MaterialDir + "/M3_Dummy.mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null)
            {
                m = new Material(smr.sharedMaterial);
                AssetDatabase.CreateAsset(m, path);
            }
            Color c = new Color(0.85f, 0.25f, 0.2f);
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
            if (m.HasProperty("_Color")) m.SetColor("_Color", c);
            EditorUtility.SetDirty(m);
            return m;
        }

        // ---------------------------------------------------------------- ragdoll

        struct RagBone
        {
            public HumanBodyBones Bone, Parent, End;
            public float Radius, Mass;
        }

        /// <summary>
        /// Authors a simple humanoid ragdoll by code (the Ragdoll wizard has no public API): kinematic rigidbodies, capsule / sphere
        /// colliders and character joints on the hips, spine, head, arms and legs, on the Character layer (KCC ignores it).
        /// <see cref="RagdollSwap"/> disables the colliders until the character dies.
        /// </summary>
        public static void BuildRagdoll(Animator anim)
        {
            int layer = Mathf.Max(0, LayerMask.NameToLayer(SimPhysicsLayers.CharacterName));
            var bones = new[]
            {
                new RagBone { Bone = HumanBodyBones.Hips, Parent = HumanBodyBones.LastBone, End = HumanBodyBones.Spine, Radius = 0.14f, Mass = 10f },
                new RagBone { Bone = HumanBodyBones.Spine, Parent = HumanBodyBones.Hips, End = HumanBodyBones.Chest, Radius = 0.13f, Mass = 6f },
                new RagBone { Bone = HumanBodyBones.Chest, Parent = HumanBodyBones.Spine, End = HumanBodyBones.Head, Radius = 0.15f, Mass = 8f },
                new RagBone { Bone = HumanBodyBones.Head, Parent = HumanBodyBones.Chest, End = HumanBodyBones.LastBone, Radius = 0.11f, Mass = 3f },
                new RagBone { Bone = HumanBodyBones.LeftUpperArm, Parent = HumanBodyBones.Chest, End = HumanBodyBones.LeftLowerArm, Radius = 0.05f, Mass = 2f },
                new RagBone { Bone = HumanBodyBones.LeftLowerArm, Parent = HumanBodyBones.LeftUpperArm, End = HumanBodyBones.LeftHand, Radius = 0.045f, Mass = 1.5f },
                new RagBone { Bone = HumanBodyBones.RightUpperArm, Parent = HumanBodyBones.Chest, End = HumanBodyBones.RightLowerArm, Radius = 0.05f, Mass = 2f },
                new RagBone { Bone = HumanBodyBones.RightLowerArm, Parent = HumanBodyBones.RightUpperArm, End = HumanBodyBones.RightHand, Radius = 0.045f, Mass = 1.5f },
                new RagBone { Bone = HumanBodyBones.LeftUpperLeg, Parent = HumanBodyBones.Hips, End = HumanBodyBones.LeftLowerLeg, Radius = 0.08f, Mass = 4f },
                new RagBone { Bone = HumanBodyBones.LeftLowerLeg, Parent = HumanBodyBones.LeftUpperLeg, End = HumanBodyBones.LeftFoot, Radius = 0.06f, Mass = 3f },
                new RagBone { Bone = HumanBodyBones.RightUpperLeg, Parent = HumanBodyBones.Hips, End = HumanBodyBones.RightLowerLeg, Radius = 0.08f, Mass = 4f },
                new RagBone { Bone = HumanBodyBones.RightLowerLeg, Parent = HumanBodyBones.RightUpperLeg, End = HumanBodyBones.RightFoot, Radius = 0.06f, Mass = 3f },
            };

            var bodies = new Dictionary<HumanBodyBones, Rigidbody>();
            foreach (RagBone rb in bones)
            {
                Transform t = anim.GetBoneTransform(rb.Bone);
                if (t == null) continue;
                t.gameObject.layer = layer;
                Rigidbody body = Ensure<Rigidbody>(t);
                body.mass = rb.Mass;
                body.isKinematic = true;
                body.interpolation = RigidbodyInterpolation.None;
                bodies[rb.Bone] = body;

                float scale = Mathf.Max(0.0001f, t.lossyScale.x);
                Transform end = rb.End == HumanBodyBones.LastBone ? null : anim.GetBoneTransform(rb.End);
                if (end != null)
                {
                    Vector3 local = t.InverseTransformPoint(end.position);
                    var cap = Ensure<CapsuleCollider>(t);
                    int axis = 0;
                    if (Mathf.Abs(local.y) > Mathf.Abs(local[axis])) axis = 1;
                    if (Mathf.Abs(local.z) > Mathf.Abs(local[axis])) axis = 2;
                    cap.direction = axis;
                    cap.center = local * 0.5f;
                    cap.radius = rb.Radius / scale;
                    cap.height = Mathf.Max(local.magnitude, 2f * cap.radius);
                }
                else
                {
                    var sph = Ensure<SphereCollider>(t);
                    sph.radius = rb.Radius / scale;
                    sph.center = t.InverseTransformPoint(t.position + Vector3.up * rb.Radius);
                }
            }

            foreach (RagBone rb in bones)
            {
                if (!bodies.TryGetValue(rb.Bone, out Rigidbody body) || !bodies.TryGetValue(rb.Parent, out Rigidbody parent)) continue;
                var joint = Ensure<CharacterJoint>(body);
                joint.connectedBody = parent;
                joint.enablePreprocessing = false;
                joint.enableProjection = true;
                joint.lowTwistLimit = new SoftJointLimit { limit = -30f };
                joint.highTwistLimit = new SoftJointLimit { limit = 30f };
                joint.swing1Limit = new SoftJointLimit { limit = 45f };
                joint.swing2Limit = new SoftJointLimit { limit = 45f };
            }
        }

        // ---------------------------------------------------------------- props

        static Material Mat(string name, Color color)
        {
            string path = $"{MaterialDir}/{name}.mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null)
            {
                Shader sh = Shader.Find("Universal Render Pipeline/Lit");
                m = new Material(sh);
                AssetDatabase.CreateAsset(m, path);
            }
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", color);
            EditorUtility.SetDirty(m);
            return m;
        }

        static Material ParticleMat(string name, Color color)
        {
            string path = $"{MaterialDir}/{name}.mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null)
            {
                Shader sh = Shader.Find("Universal Render Pipeline/Particles/Unlit") ?? Shader.Find("Sprites/Default");
                m = new Material(sh);
                AssetDatabase.CreateAsset(m, path);
            }
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", color);
            EditorUtility.SetDirty(m);
            return m;
        }

        static GameObject SaveParticle(string path, string name, Color color, int count, float speed, float size, float life,
            float gravity, bool light)
        {
            var go = new GameObject(name);
            var ps = go.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.duration = 0.5f;
            main.loop = false;
            main.playOnAwake = true;
            main.startLifetime = life;
            main.startSpeed = new ParticleSystem.MinMaxCurve(speed * 0.5f, speed);
            main.startSize = new ParticleSystem.MinMaxCurve(size * 0.5f, size);
            main.startColor = color;
            main.gravityModifier = gravity;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.stopAction = ParticleSystemStopAction.None;
            var emission = ps.emission;
            emission.rateOverTime = 0f;
            emission.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)count) });
            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = 0.1f;
            var col = ps.colorOverLifetime;
            col.enabled = true;
            var grad = new Gradient();
            grad.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(color, 1f) },
                new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0f, 1f) });
            col.color = grad;
            var rend = go.GetComponent<ParticleSystemRenderer>();
            rend.sharedMaterial = ParticleMat(name + "_Mat", color);
            if (light)
            {
                var l = go.AddComponent<Light>();
                l.type = LightType.Point;
                l.color = new Color(1f, 0.6f, 0.2f);
                l.range = 8f;
                l.intensity = 6f;
            }
            GameObject prefab = PrefabUtility.SaveAsPrefabAsset(go, path);
            Object.DestroyImmediate(go);
            return prefab;
        }

        public static void BuildPropPrefabs()
        {
            CombatContentBuilder.EnsureFolder(PropPrefabDir);
            SaveParticle(SparkPrefabPath, "HitSpark", new Color(1f, 0.85f, 0.4f), 14, 5f, 0.12f, 0.35f, 0.5f, false);
            SaveParticle(ExplosionPrefabPath, "BarrelExplosion", new Color(1f, 0.45f, 0.1f), 60, 9f, 0.7f, 0.9f, 0f, true);

            var root = new GameObject("ExplosiveBarrel");
            var visual = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            visual.name = "Visual";
            Object.DestroyImmediate(visual.GetComponent<Collider>());
            visual.transform.SetParent(root.transform, false);
            visual.transform.localPosition = new Vector3(0f, 0.5f, 0f);
            visual.transform.localScale = new Vector3(0.9f, 0.5f, 0.9f);
            visual.GetComponent<Renderer>().sharedMaterial = Mat("M3_Barrel", new Color(0.8f, 0.12f, 0.1f));
            var cap = root.AddComponent<CapsuleCollider>();
            cap.radius = 0.45f;
            cap.height = 1f;
            cap.center = new Vector3(0f, 0.5f, 0f);
            root.layer = LayerMask.NameToLayer(SimPhysicsLayers.SimPropName);
            var binder = root.AddComponent<SimPropColliderBinder>();
            SetRef(binder, "solidCollider", cap);
            SetRef(binder, "visual", visual);
            SetRef(binder, "explosionPrefab", AssetDatabase.LoadAssetAtPath<GameObject>(ExplosionPrefabPath));
            PrefabUtility.SaveAsPrefabAsset(root, BarrelPrefabPath);
            Object.DestroyImmediate(root);
        }

        // ---------------------------------------------------------------- scene

        static readonly string[] KeepLevel = { "Ground", "Boundary_0", "Boundary_1", "Boundary_2", "Boundary_3", "Wall_North", "Wall_West" };

        static GameObject Box(string name, Transform parent, Vector3 pos, Vector3 scale, Material mat, string layer, bool isStatic)
        {
            var g = GameObject.CreatePrimitive(PrimitiveType.Cube);
            g.name = name;
            g.transform.SetParent(parent, false);
            g.transform.position = pos;
            g.transform.localScale = scale;
            g.GetComponent<Renderer>().sharedMaterial = mat;
            g.layer = LayerMask.NameToLayer(layer);
            g.isStatic = isStatic;
            return g;
        }

        static Transform Marker(string name, Transform parent, Vector3 pos, float yaw)
        {
            var g = new GameObject(name);
            g.transform.SetParent(parent, false);
            g.transform.SetPositionAndRotation(pos, Quaternion.Euler(0f, yaw, 0f));
            return g.transform;
        }

        public static void BuildScene()
        {
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(M3ScenePath) == null) AssetDatabase.CopyAsset(M2ScenePath, M3ScenePath);
            var scene = EditorSceneManager.OpenScene(M3ScenePath, OpenSceneMode.Single);

            // Drop the movement obstacle course, keep ground, boundaries and the two far walls.
            GameObject level = scene.GetRootGameObjects().First(g => g.name == "Level");
            foreach (Transform child in level.transform.Cast<Transform>().ToList())
                if (!KeepLevel.Contains(child.name)) Object.DestroyImmediate(child.gameObject);

            GameObject old = scene.GetRootGameObjects().FirstOrDefault(g => g.name == "CombatGym");
            if (old != null) Object.DestroyImmediate(old);
            old = scene.GetRootGameObjects().FirstOrDefault(g => g.name == "Combat Setup");
            if (old != null) Object.DestroyImmediate(old);
            old = scene.GetRootGameObjects().FirstOrDefault(g => g.name == "Combat Presentation");
            if (old != null) Object.DestroyImmediate(old);

            Transform spawn = scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<Transform>(true))
                .First(t => t.name == "PlayerSpawn");
            Vector3 o = spawn.position;
            o.y = 0f;
            Vector3 fwd = Vector3.ProjectOnPlane(spawn.forward, Vector3.up).normalized;
            Vector3 right = Vector3.Cross(Vector3.up, fwd);
            float yaw = Quaternion.LookRotation(fwd).eulerAngles.y;
            Vector3 P(float r, float f) => o + right * r + fwd * f;

            Material wallMat = AssetDatabase.LoadAssetAtPath<Material>(MaterialDir + "/M1_Wall.mat");
            Material crateMat = Mat("M3_Crate", new Color(0.55f, 0.4f, 0.22f));
            var gym = new GameObject("CombatGym");

            // Walls to bounce the dummy off: one straight ahead behind the dummy, a corner pair to the right.
            Box("Wall_Bounce", gym.transform, P(0f, 9.5f) + Vector3.up * 2f, new Vector3(14f, 4f, 0.5f), wallMat, SimPhysicsLayers.StaticWorldName, true).transform.rotation = Quaternion.Euler(0f, yaw, 0f);
            Box("Wall_Right", gym.transform, P(7.25f, 5f) + Vector3.up * 2f, new Vector3(0.5f, 4f, 10f), wallMat, SimPhysicsLayers.StaticWorldName, true).transform.rotation = Quaternion.Euler(0f, yaw, 0f);
            Box("Wall_Left", gym.transform, P(-7.25f, 5f) + Vector3.up * 2f, new Vector3(0.5f, 4f, 10f), wallMat, SimPhysicsLayers.StaticWorldName, true).transform.rotation = Quaternion.Euler(0f, yaw, 0f);
            Box("Stage", gym.transform, P(0f, -4f) + Vector3.up * 0.1f, new Vector3(3f, 0.2f, 3f), wallMat, SimPhysicsLayers.StaticWorldName, true).transform.rotation = Quaternion.Euler(0f, yaw, 0f);

            // Cosmetic dynamic crates (CosmeticProp layer): never part of the sim.
            for (int i = 0; i < 6; i++)
            {
                int row = i / 3, col = i % 3;
                GameObject crate = Box($"Crate_{i}", gym.transform, P(-4.5f + col * 0.62f, 6.5f) + Vector3.up * (0.3f + row * 0.62f),
                    Vector3.one * 0.6f, crateMat, SimPhysicsLayers.CosmeticPropName, false);
                var rb = crate.AddComponent<Rigidbody>();
                rb.mass = 4f;
                crate.transform.rotation = Quaternion.Euler(0f, yaw, 0f);
            }

            Transform dummySpawn = Marker("DummySpawn_Main", gym.transform, P(0f, 5f), yaw + 180f);
            Transform dummySpawn2 = Marker("DummySpawn_Barrels", gym.transform, P(5f, 5f), yaw + 180f);
            Transform[] barrelSpawns =
            {
                Marker("BarrelSpawn_NearDummy", gym.transform, P(5f, 6.4f), yaw),
                Marker("BarrelSpawn_NearWall", gym.transform, P(-2.5f, 8.5f), yaw),
                Marker("BarrelSpawn_NearPlayer", gym.transform, P(-2.6f, 1.2f), yaw),
                Marker("BarrelSpawn_Chain", gym.transform, P(6f, 4.6f), yaw),
            };

            // Combat presentation (scene-wide).
            var pres = new GameObject("Combat Presentation");
            var shake = Ensure<CameraShake>(Camera.main.gameObject);
            SetRef(shake, "target", Camera.main.transform);
            var fx = pres.AddComponent<HitEffectsPresenter>();
            SetRef(fx, "sparkPrefab", AssetDatabase.LoadAssetAtPath<GameObject>(SparkPrefabPath));
            SetRef(fx, "cameraShake", shake);
            pres.AddComponent<CosmeticPhysicsStepper>();
            var resp = pres.AddComponent<CosmeticExplosionResponder>();
            var respSo = new SerializedObject(resp);
            respSo.FindProperty("cosmeticMask").intValue = 1 << LayerMask.NameToLayer(SimPhysicsLayers.CosmeticPropName);
            respSo.ApplyModifiedPropertiesWithoutUndo();

            // Runner: player archetype.
            var runner = Object.FindFirstObjectByType<LocalTickRunner>();
            var archetype = AssetDatabase.LoadAssetAtPath<CharacterArchetypeDefinition>(CombatContentBuilder.PlayerArchetypePath);
            var runnerSo = new SerializedObject(runner);
            runnerSo.FindProperty("playerArchetype").objectReferenceValue = archetype;
            runnerSo.FindProperty("playerTeam").intValue = 1;
            runnerSo.ApplyModifiedPropertiesWithoutUndo();

            // Composition root.
            var setupGo = new GameObject("Combat Setup");
            var setup = setupGo.AddComponent<CombatSceneSetup>();
            var so = new SerializedObject(setup);
            so.FindProperty("runner").objectReferenceValue = runner;
            so.FindProperty("playerPresenter").objectReferenceValue = Object.FindFirstObjectByType<CharacterPresenter>();
            var dummyPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(DummyPrefabPath);
            var dummyArch = AssetDatabase.LoadAssetAtPath<CharacterArchetypeDefinition>(CombatContentBuilder.DummyArchetypePath);
            SerializedProperty dummies = so.FindProperty("dummies");
            dummies.arraySize = 2;
            Transform[] ds = { dummySpawn, dummySpawn2 };
            for (int i = 0; i < 2; i++)
            {
                SerializedProperty e = dummies.GetArrayElementAtIndex(i);
                e.FindPropertyRelative("prefab").objectReferenceValue = dummyPrefab;
                e.FindPropertyRelative("spawn").objectReferenceValue = ds[i];
                e.FindPropertyRelative("archetype").objectReferenceValue = dummyArch;
                e.FindPropertyRelative("team").intValue = 2;
            }

            var barrelPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(BarrelPrefabPath);
            var barrelDef = AssetDatabase.LoadAssetAtPath<PropDefinition>(CombatContentBuilder.BarrelPath);
            SerializedProperty barrels = so.FindProperty("barrels");
            barrels.arraySize = barrelSpawns.Length;
            for (int i = 0; i < barrelSpawns.Length; i++)
            {
                SerializedProperty e = barrels.GetArrayElementAtIndex(i);
                e.FindPropertyRelative("prefab").objectReferenceValue = barrelPrefab;
                e.FindPropertyRelative("spawn").objectReferenceValue = barrelSpawns[i];
                e.FindPropertyRelative("definition").objectReferenceValue = barrelDef;
            }

            SerializedProperty listeners = so.FindProperty("sceneListeners");
            listeners.arraySize = 2;
            listeners.GetArrayElementAtIndex(0).objectReferenceValue = fx;
            listeners.GetArrayElementAtIndex(1).objectReferenceValue = resp;
            so.ApplyModifiedPropertiesWithoutUndo();

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);

            var list = EditorBuildSettings.scenes.ToList();
            if (list.All(s => s.path != M3ScenePath)) list.Add(new EditorBuildSettingsScene(M3ScenePath, true));
            EditorBuildSettings.scenes = list.ToArray();
        }
    }
}
