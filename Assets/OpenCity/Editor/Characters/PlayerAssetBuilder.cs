using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using OpenCity.Player;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using UnityEngine.Animations.Rigging;

namespace OpenCity.EditorTools.Characters
{
    /// <summary>
    /// Builds the player's Unity assets from the imported FBX files and the two JSON records (lane U7a), all deterministic:
    ///  - Materials/*.mat: URP Lit from player-materials.json (glTF base colour, maps, alpha mask or blend, double-sided),
    ///    remapped onto Player.fbx's imported materials by name;
    ///  - PlayerLocomotion.controller: Idle, Locomotion (1D blend tree on Speed over walk_slow, walk, jog, sprint at the ground
    ///    speeds they were made for, playback rate from the LocoRate parameter) and Fall (AnyState when not Grounded); IK pass on;
    ///  - Resources/OpenCityPlayer.prefab: the CharacterController + PlayerMotor root (gait table from player-locomotion.json)
    ///    with the model, its Animator and FootIK under it.
    /// Lane U5e (car entry and exit) adds the vehicle takes of every Player@Vehicle_*.fbx (tools/character/bake-vehicle-clips.mjs,
    /// metadata in Resources/player-vehicles.json): one controller state per take on layer 0, and an Animation Rigging hand rig
    /// on the model (RigBuilder, child VehicleRig with a Rig at weight 0, HandL/HandR TwoBoneIKConstraints with Target and Hint
    /// children) that the runtime (OpenCity.Vehicles CarEntry) finds by name. Without the vehicle files or the sidecar the build
    /// logs it and goes on without those states (PlayerAssetsTests and VehicleClipTests then fail).
    /// Run by Ci.BuildPlayerAssets, which also copies Assets/OpenCity/Characters/ (with .meta files) to
    /// test-results/player-assets/ so a lane can commit what the editor made.
    /// </summary>
    public static class PlayerAssetBuilder
    {
        public const string Folder = PlayerImport.Folder;
        public const string MaterialsJson = Folder + "/player-materials.json";
        public const string ControllerPath = Folder + "/PlayerLocomotion.controller";
        public const string PrefabPath = Folder + "/Resources/" + PlayerRoute.PrefabResource + ".prefab";
        public static readonly string[] BlendClips = { "walk_slow", "walk", "jog", "sprint" };

        /// <summary>Lane U5e: the vehicle takes, veh_&lt;car&gt;_&lt;kind&gt; per car short name (mote_hatch, vireo_coupe,
        /// halden_suv) and kind, each a layer-0 state of that name.</summary>
        public static readonly string[] VehicleCars = { "mote", "vireo", "halden" };
        public static readonly string[] VehicleKinds = { "enter_d", "enter_p", "idle", "exit_d", "exit_p" };
        public static readonly string[] VehicleTakes = VehicleCars.SelectMany(c => VehicleKinds.Select(k => $"veh_{c}_{k}")).ToArray();

        /// <summary>The hand rig's object names under the Animator's GameObject ("Model"); the runtime finds them by name.</summary>
        public const string VehicleRigName = "VehicleRig", HandLName = "HandL", HandRName = "HandR", TargetName = "Target", HintName = "Hint";

        /// <summary>The locomotion clip files (lane U7a).</summary>
        public static readonly string[] LocomotionClipFiles = { Folder + "/Player@Locomotion.fbx", Folder + "/Player@Idle.fbx" };

        /// <summary>Every Player@Vehicle_*.fbx on disk (imported or not), in ordinal order.</summary>
        public static string[] VehicleClipFiles()
        {
            string dir = Path.GetFullPath(Folder);
            if (!Directory.Exists(dir)) return Array.Empty<string>();
            return Directory.GetFiles(dir, PlayerImport.VehicleClipPrefix + "*.fbx")
                .Select(f => Folder + "/" + Path.GetFileName(f))
                .Where(PlayerImport.IsVehicleClipFile)
                .OrderBy(f => f, StringComparer.Ordinal).ToArray();
        }

        /// <summary>All Player@ clip files: locomotion first, then the vehicle files.</summary>
        public static string[] ClipFiles() => LocomotionClipFiles.Concat(VehicleClipFiles()).ToArray();

        public static string Build(bool export)
        {
            var log = new StringBuilder();
            // The vehicle clip files import after the sidecar exists (PlayerImport reads it for their loop flags and contacts).
            foreach (var fbx in new[] { PlayerImport.ModelPath }.Concat(ClipFiles()))
                AssetDatabase.ImportAsset(fbx, ImportAssetOptions.ForceUpdate);
            var meta = PlayerLocomotionMeta.Load() ?? throw new Exception($"{PlayerImport.LocomotionJson} missing or wrong schema");
            var vehicles = PlayerVehiclesMeta.Load();
            BuildMaterials(MaterialsJson, PlayerImport.ModelPath, Folder + "/Materials", Folder + "/Textures", log);
            var clips = LoadClips();
            log.AppendLine($"clips: {string.Join(", ", clips.Values.Select(c => $"{c.name} {c.length:0.000}s loop={c.isLooping} human={c.humanMotion}"))}");
            var controller = BuildController(meta, clips, vehicles, log);
            BuildPrefab(meta, controller, log);
            AssetDatabase.SaveAssets();
            CheckAvatar(log);
            if (export) Export(log);
            return log.ToString();
        }

        // ---- materials ------------------------------------------------------------------------------------------------
        [Serializable] sealed class MaterialsRecord { public string schema; public MaterialDef[] materials; }

        [Serializable]
        sealed class MaterialDef
        {
            public string name, baseColorTexture, normalTexture, alphaMode;
            public float[] baseColorFactor;
            public float normalScale = 1f, metallic, roughness = 1f, alphaCutoff;
            public bool doubleSided;
        }

        /// <summary>URP Lit materials in <paramref name="materialsFolder"/> from a player-materials record, remapped onto the
        /// model's imported materials by name (the player, and each crowd cast with its own record and folder).</summary>
        public static void BuildMaterials(string materialsJson, string modelPath, string materialsFolder, string texturesFolder, StringBuilder log)
        {
            var rec = JsonUtility.FromJson<MaterialsRecord>(File.ReadAllText(materialsJson));
            if (rec?.schema != "opencity-unity.player-materials.v1") throw new Exception($"{materialsJson}: wrong schema");
            Directory.CreateDirectory(materialsFolder);
            var shader = Shader.Find("Universal Render Pipeline/Lit") ?? throw new Exception("URP Lit shader not found");
            var importer = (ModelImporter)AssetImporter.GetAtPath(modelPath);
            Texture Tex(string file) => string.IsNullOrEmpty(file) ? null : AssetDatabase.LoadAssetAtPath<Texture2D>($"{texturesFolder}/{file}");
            foreach (var d in rec.materials)
            {
                string path = $"{materialsFolder}/{d.name}.mat";
                var m = AssetDatabase.LoadAssetAtPath<Material>(path);
                bool created = m == null;
                if (created) m = new Material(shader) { name = d.name };
                m.shader = shader;
                var f = d.baseColorFactor != null && d.baseColorFactor.Length == 4 ? d.baseColorFactor : new[] { 1f, 1f, 1f, 1f };
                // glTF factors are linear; Material.SetColor takes sRGB values in a linear-space project.
                var linear = new Color(f[0], f[1], f[2], f[3]);
                var srgb = linear.gamma;
                srgb.a = f[3];
                m.SetColor("_BaseColor", srgb);
                m.SetTexture("_BaseMap", Tex(d.baseColorTexture));
                m.SetTexture("_BumpMap", Tex(d.normalTexture));
                m.SetFloat("_BumpScale", d.normalScale);
                m.SetFloat("_Metallic", d.metallic);
                m.SetFloat("_Smoothness", 1f - d.roughness);
                m.SetFloat("_Cull", d.doubleSided ? 0f : 2f);
                bool blend = d.alphaMode == "BLEND", mask = d.alphaMode == "MASK";
                m.SetFloat("_Surface", blend ? 1f : 0f);
                m.SetFloat("_Blend", 0f);
                m.SetFloat("_AlphaClip", mask ? 1f : 0f);
                m.SetFloat("_Cutoff", mask ? d.alphaCutoff : 0.5f);
                m.SetFloat("_ReceiveShadows", 1f);
                BaseShaderGUI.SetMaterialKeywords(m);
                if (created) AssetDatabase.CreateAsset(m, path);
                else EditorUtility.SetDirty(m);
                importer.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), d.name), m);
            }
            importer.SaveAndReimport();
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(modelPath);
            foreach (var r in model.GetComponentsInChildren<Renderer>())
                log.AppendLine($"renderer {r.name}: {string.Join(", ", r.sharedMaterials.Select(x => x == null ? "(none)" : AssetDatabase.GetAssetPath(x)))}");
        }

        // ---- animator ---------------------------------------------------------------------------------------------------
        public static Dictionary<string, AnimationClip> LoadClips()
        {
            var clips = new Dictionary<string, AnimationClip>();
            foreach (var path in ClipFiles())
                foreach (var c in AssetDatabase.LoadAllAssetsAtPath(path).OfType<AnimationClip>())
                    if (!c.name.StartsWith("__preview__", StringComparison.Ordinal)) clips[c.name] = c;
            return clips;
        }

        static AnimatorController BuildController(PlayerLocomotionMeta meta, Dictionary<string, AnimationClip> clips, PlayerVehiclesMeta vehicles, StringBuilder log)
        {
            AnimationClip Clip(string n) => clips.TryGetValue(n, out var c) ? c : throw new Exception($"clip {n} not imported (have {string.Join(", ", clips.Keys)})");
            var ac = EmptyController();
            ac.AddParameter(new AnimatorControllerParameter { name = "Speed", type = AnimatorControllerParameterType.Float, defaultFloat = 0f });
            ac.AddParameter(new AnimatorControllerParameter { name = "LocoRate", type = AnimatorControllerParameterType.Float, defaultFloat = 1f });
            ac.AddParameter(new AnimatorControllerParameter { name = "Grounded", type = AnimatorControllerParameterType.Bool, defaultBool = true });
            ac.AddParameter(new AnimatorControllerParameter { name = PlayerImport.ContactLeft, type = AnimatorControllerParameterType.Float, defaultFloat = 1f });
            ac.AddParameter(new AnimatorControllerParameter { name = PlayerImport.ContactRight, type = AnimatorControllerParameterType.Float, defaultFloat = 1f });
            var layers = ac.layers;
            layers[0].iKPass = true;
            ac.layers = layers;
            var sm = ac.layers[0].stateMachine;

            var idle = sm.AddState("Idle", new Vector3(300, 0, 0));
            idle.motion = Clip("idle");
            idle.iKOnFeet = true;
            sm.defaultState = idle;

            var tree = new BlendTree { name = "Locomotion", blendType = BlendTreeType.Simple1D, blendParameter = "Speed", useAutomaticThresholds = false, hideFlags = HideFlags.HideInHierarchy };
            AssetDatabase.AddObjectToAsset(tree, ac);
            foreach (var n in BlendClips)
            {
                var info = meta.Find(n) ?? throw new Exception($"player-locomotion.json has no clip {n}");
                tree.AddChild(Clip(n), info.speed);
            }
            var loco = sm.AddState("Locomotion", new Vector3(300, 120, 0));
            loco.motion = tree;
            loco.speedParameter = "LocoRate";
            loco.speedParameterActive = true;
            loco.iKOnFeet = true;

            var fall = sm.AddState("Fall", new Vector3(560, 60, 0));
            fall.motion = Clip("fall");
            fall.iKOnFeet = false;

            AnimatorStateTransition T(AnimatorState from, AnimatorState to, float seconds)
            {
                var t = from.AddTransition(to);
                t.hasExitTime = false;
                t.hasFixedDuration = true;
                t.duration = seconds;
                t.interruptionSource = TransitionInterruptionSource.Destination;
                return t;
            }
            const float idleFade = 0.18f; // OpenCity player.js IDLE_FADE
            T(idle, loco, idleFade).AddCondition(AnimatorConditionMode.Greater, PlayerMotor.IdleBelow, "Speed");
            T(loco, idle, idleFade).AddCondition(AnimatorConditionMode.Less, PlayerMotor.IdleBelow, "Speed");
            var toFall = sm.AddAnyStateTransition(fall);
            toFall.hasExitTime = false;
            toFall.hasFixedDuration = true;
            toFall.duration = 0.15f;
            toFall.canTransitionToSelf = false;
            toFall.AddCondition(AnimatorConditionMode.IfNot, 0f, "Grounded");
            var land = T(fall, idle, 0.12f);
            land.AddCondition(AnimatorConditionMode.If, 0f, "Grounded");
            land.AddCondition(AnimatorConditionMode.Less, PlayerMotor.IdleBelow, "Speed");
            var landMoving = T(fall, loco, 0.12f);
            landMoving.AddCondition(AnimatorConditionMode.If, 0f, "Grounded");
            landMoving.AddCondition(AnimatorConditionMode.Greater, PlayerMotor.IdleBelow, "Speed");
            AddVehicleStates(sm, clips, vehicles, log);
            EditorUtility.SetDirty(ac);
            return ac;
        }

        /// <summary>
        /// The controller asset, emptied: rebuilt in place when it exists so it keeps its GUID (the crowd casts' prefabs,
        /// CrowdCastBuilder, reference it too), else created. Same shape as a new one: no parameters, one empty "Base Layer".
        /// </summary>
        static AnimatorController EmptyController()
        {
            var ac = AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath);
            if (ac == null)
            {
                AssetDatabase.DeleteAsset(ControllerPath);
                return AnimatorController.CreateAnimatorControllerAtPath(ControllerPath);
            }
            ac.layers = Array.Empty<AnimatorControllerLayer>();
            ac.parameters = Array.Empty<AnimatorControllerParameter>();
            foreach (var sub in AssetDatabase.LoadAllAssetsAtPath(ControllerPath))
                if (sub != null && sub != ac && !(sub is AnimatorController)) UnityEngine.Object.DestroyImmediate(sub, true);
            ac.AddLayer("Base Layer");
            return ac;
        }

        /// <summary>
        /// Lane U5e: one layer-0 state per vehicle take in player-vehicles.json (sidecar order), named as the take, playback
        /// speed from the sidecar, foot IK on, write defaults on, no transitions: CarEntry cross-fades into and out of them from
        /// code (CrossFadeInFixedTime). AnyState -> Fall stays as it is (condition: !Grounded); the runtime keeps Grounded true
        /// while a vehicle take plays (motor disabled, Animator Grounded = true at clip start), so Fall cannot interrupt one.
        /// A take the sidecar lists that no Player@Vehicle_*.fbx carries, or a missing sidecar, is logged and skipped.
        /// </summary>
        static void AddVehicleStates(AnimatorStateMachine sm, Dictionary<string, AnimationClip> clips, PlayerVehiclesMeta vehicles, StringBuilder log)
        {
            if (vehicles?.clips == null || vehicles.clips.Length == 0)
            {
                string msg = $"vehicle takes: {PlayerImport.VehiclesJson} missing or wrong schema, no vehicle states ({VehicleClipFiles().Length} Player@Vehicle_*.fbx)";
                Debug.LogWarning("[player] " + msg);
                log.AppendLine(msg);
                return;
            }
            var added = new List<string>();
            int i = 0;
            foreach (var info in vehicles.clips)
            {
                if (string.IsNullOrEmpty(info.name)) continue;
                if (!clips.TryGetValue(info.name, out var clip))
                {
                    string msg = $"vehicle take {info.name} ({info.fbx}) not imported, no state";
                    Debug.LogWarning("[player] " + msg);
                    log.AppendLine(msg);
                    continue;
                }
                var state = sm.AddState(info.name, new Vector3(820 + (i % 5) * 240, (i / 5) * 70, 0));
                state.motion = clip;
                state.speed = info.speed > 0f ? info.speed : 1f;
                state.iKOnFeet = true;
                state.writeDefaultValues = true;
                added.Add($"{info.name}@{state.speed:0.###}");
                i++;
            }
            var missing = VehicleTakes.Where(t => vehicles.Find(t) == null).ToList();
            if (missing.Count > 0) log.AppendLine($"vehicle takes missing from the sidecar: {string.Join(", ", missing)}");
            log.AppendLine($"vehicle states ({added.Count}): {string.Join(", ", added)}");
        }

        // ---- prefab -----------------------------------------------------------------------------------------------------
        static void BuildPrefab(PlayerLocomotionMeta meta, AnimatorController controller, StringBuilder log)
        {
            var modelAsset = AssetDatabase.LoadAssetAtPath<GameObject>(PlayerImport.ModelPath);
            var avatar = AssetDatabase.LoadAllAssetsAtPath(PlayerImport.ModelPath).OfType<Avatar>().FirstOrDefault()
                ?? throw new Exception("Player.fbx has no avatar");
            var root = new GameObject("Player");
            try
            {
                root.AddComponent<CharacterController>();
                var motor = root.AddComponent<PlayerMotor>();
                motor.gaits = new GaitTable
                {
                    gaits = BlendClips.Select(n => meta.Find(n)).Select(c => new GaitTable.Gait { clip = c.name, speed = c.speed, duration = c.duration, stride = c.stride }).ToArray(),
                };
                var model = (GameObject)PrefabUtility.InstantiatePrefab(modelAsset);
                model.name = "Model";
                model.transform.SetParent(root.transform, false);
                var anim = model.GetComponent<Animator>() ?? model.AddComponent<Animator>();
                anim.runtimeAnimatorController = controller;
                anim.avatar = avatar;
                anim.applyRootMotion = false;
                anim.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                anim.updateMode = AnimatorUpdateMode.Normal;
                model.AddComponent<FootIK>();
                AddVehicleRig(model, log);
                Directory.CreateDirectory(Path.GetDirectoryName(PrefabPath));
                PrefabUtility.SaveAsPrefabAsset(root, PrefabPath, out bool ok);
                if (!ok) throw new Exception($"could not save {PrefabPath}");
                log.AppendLine($"prefab {PrefabPath}: gaits {string.Join(", ", motor.gaits.gaits.Select(g => $"{g.clip}@{g.speed:0.000}"))}");
            }
            finally { UnityEngine.Object.DestroyImmediate(root); }
        }

        /// <summary>
        /// Lane U5e hand IK for the car entry (Animation Rigging): a RigBuilder on the Animator's GameObject whose one layer is
        /// the child VehicleRig (Rig, weight 0), with children HandL and HandR, each a TwoBoneIKConstraint from the upper arm
        /// over the lower arm to the hand (humanoid bones of Player.fbx), target its child Target (position weight 1, rotation
        /// weight 0), hint its child Hint (weight 1), constraint weight 0. CarEntry moves the targets and hints and raises the
        /// weights during the vehicle takes; at weight 0 the rig changes no bone.
        /// </summary>
        static void AddVehicleRig(GameObject model, StringBuilder log)
        {
            var human = ((ModelImporter)AssetImporter.GetAtPath(PlayerImport.ModelPath)).humanDescription.human ?? Array.Empty<HumanBone>();
            var all = model.GetComponentsInChildren<Transform>(true);
            Transform Bone(HumanBodyBones b)
            {
                string humanName = HumanTrait.BoneName[(int)b];
                string boneName = human.FirstOrDefault(h => h.humanName == humanName).boneName;
                var t = string.IsNullOrEmpty(boneName) ? null : all.FirstOrDefault(x => x.name == boneName);
                return t != null ? t : throw new Exception($"Player.fbx: no {humanName} bone for the vehicle hand rig");
            }
            var builder = model.AddComponent<RigBuilder>();
            var rigGo = new GameObject(VehicleRigName);
            rigGo.transform.SetParent(model.transform, false);
            var rig = rigGo.AddComponent<Rig>();
            rig.weight = 0f;
            builder.layers = new List<RigLayer> { new RigLayer(rig, true) };
            var arms = new[]
            {
                (name: HandLName, upper: HumanBodyBones.LeftUpperArm, lower: HumanBodyBones.LeftLowerArm, hand: HumanBodyBones.LeftHand),
                (name: HandRName, upper: HumanBodyBones.RightUpperArm, lower: HumanBodyBones.RightLowerArm, hand: HumanBodyBones.RightHand),
            };
            foreach (var arm in arms)
            {
                Transform upper = Bone(arm.upper), lower = Bone(arm.lower), hand = Bone(arm.hand);
                var go = new GameObject(arm.name);
                go.transform.SetParent(rigGo.transform, false);
                var target = new GameObject(TargetName).transform;
                target.SetParent(go.transform, false);
                target.SetPositionAndRotation(hand.position, hand.rotation);
                var hint = new GameObject(HintName).transform;
                hint.SetParent(go.transform, false);
                hint.position = lower.position - model.transform.forward * 0.3f; // behind the elbow; CarEntry moves it each frame
                var c = go.AddComponent<TwoBoneIKConstraint>();
                c.data.root = upper;
                c.data.mid = lower;
                c.data.tip = hand;
                c.data.target = target;
                c.data.hint = hint;
                c.data.targetPositionWeight = 1f;
                c.data.targetRotationWeight = 0f;
                c.data.hintWeight = 1f;
                c.data.maintainTargetPositionOffset = false;
                c.data.maintainTargetRotationOffset = false;
                c.weight = 0f;
                log.AppendLine($"hand rig {VehicleRigName}/{arm.name}: {upper.name} > {lower.name} > {hand.name}");
            }
        }

        static void CheckAvatar(StringBuilder log)
        {
            foreach (var path in new[] { PlayerImport.ModelPath }.Concat(ClipFiles()))
            {
                var avatar = AssetDatabase.LoadAllAssetsAtPath(path).OfType<Avatar>().FirstOrDefault();
                var importer = (ModelImporter)AssetImporter.GetAtPath(path);
                var human = importer.humanDescription.human ?? Array.Empty<HumanBone>();
                log.AppendLine($"avatar {path}: valid={avatar != null && avatar.isValid} human={avatar != null && avatar.isHuman} bones={human.Length}");
                if (path == PlayerImport.ModelPath)
                    log.AppendLine("  map: " + string.Join(", ", human.OrderBy(h => h.humanName).Select(h => $"{h.humanName}={h.boneName}")));
                if (avatar == null || !avatar.isValid || !avatar.isHuman) throw new Exception($"{path}: no valid humanoid avatar");
            }
        }

        static void Export(StringBuilder log)
        {
            string dest = Path.GetFullPath("test-results/player-assets");
            if (Directory.Exists(dest)) Directory.Delete(dest, true);
            string src = Path.GetFullPath("Assets/OpenCity/Characters");
            int n = 0;
            foreach (var file in Directory.GetFiles(src, "*", SearchOption.AllDirectories))
            {
                string rel = "Assets/OpenCity/Characters" + file.Substring(src.Length).Replace('\\', '/');
                string to = Path.Combine(dest, rel);
                Directory.CreateDirectory(Path.GetDirectoryName(to));
                File.Copy(file, to, true);
                n++;
            }
            if (File.Exists("Assets/OpenCity/Characters.meta"))
            {
                Directory.CreateDirectory(Path.Combine(dest, "Assets/OpenCity"));
                File.Copy("Assets/OpenCity/Characters.meta", Path.Combine(dest, "Assets/OpenCity/Characters.meta"), true);
            }
            File.WriteAllText(Path.Combine(dest, "build-log.txt"), log.ToString());
            log.AppendLine($"exported {n} files to {dest}");
        }
    }
}
