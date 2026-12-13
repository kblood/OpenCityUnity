using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace OpenCity.EditorTools.Characters
{
    /// <summary>
    /// Import settings of the player character (lane U7a), applied on every import so the committed .meta files need no
    /// hand-made settings: Assets/OpenCity/Characters/Player/Player.fbx (skinned meshes) and Player@*.fbx (clips) import as
    /// Humanoid, each with an avatar of its own (one skeleton, one rest pose, so they retarget 1:1). The clip settings come from
    /// player-locomotion.json (tools/character/bake-clips.mjs): loop flags, in-place root (rotation, height and XZ baked into
    /// the pose at their original values) and the float curves FootL / FootR, 1 while that foot is planted (the clip generator's
    /// own contact windows), which the Animator exposes as parameters for FootIK. Textures: *_normal as normal maps.
    /// </summary>
    public sealed class PlayerImport : AssetPostprocessor
    {
        public const string Folder = "Assets/OpenCity/Characters/Player";
        public const string ModelPath = Folder + "/Player.fbx";
        public const string LocomotionJson = Folder + "/player-locomotion.json";
        public const string ContactLeft = "FootL", ContactRight = "FootR";
        /// <summary>Contact ramps: the curve goes 0 -> 1 over this many frames at each window edge (centred on the edge).</summary>
        const float RampFrames = 2f;

        /// <summary>The crowd's cast rigs (lane U7b, CrowdCastBuilder): mesh-only FBX files imported like Player.fbx.</summary>
        public const string CrowdFolder = "Assets/OpenCity/Characters/Crowd";
        static bool Ours(string path) => path.StartsWith(Folder + "/", StringComparison.Ordinal) || path.StartsWith(CrowdFolder + "/", StringComparison.Ordinal);
        static bool IsClipFile(string path) => Path.GetFileName(path).StartsWith("Player@", StringComparison.Ordinal);

        void OnPreprocessModel()
        {
            if (!Ours(assetPath)) return;
            var importer = (ModelImporter)assetImporter;
            importer.globalScale = 1f;
            importer.useFileScale = true;
            importer.bakeAxisConversion = false;
            importer.importBlendShapes = false;
            importer.importCameras = false;
            importer.importLights = false;
            importer.importVisibility = false;
            importer.animationType = ModelImporterAnimationType.Human;
            importer.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
            importer.optimizeGameObjects = false;
            importer.isReadable = false;
            importer.meshCompression = ModelImporterMeshCompression.Off;
            importer.importNormals = ModelImporterNormals.Import;
            importer.importTangents = ModelImporterTangents.CalculateMikk;
            importer.skinWeights = ModelImporterSkinWeights.Standard;
            if (IsClipFile(assetPath))
            {
                importer.importAnimation = true;
                importer.materialImportMode = ModelImporterMaterialImportMode.None;
                importer.resampleCurves = false; // keep the 60 fps keys exactly (the foot-drift metric reads them)
                importer.animationCompression = ModelImporterAnimationCompression.Off;
            }
            else
            {
                importer.importAnimation = false;
                importer.materialImportMode = ModelImporterMaterialImportMode.ImportViaMaterialDescription;
                importer.materialLocation = ModelImporterMaterialLocation.InPrefab;
            }
        }

        void OnPreprocessAnimation()
        {
            if (!Ours(assetPath) || !IsClipFile(assetPath)) return;
            var importer = (ModelImporter)assetImporter;
            var meta = PlayerLocomotionMeta.Load();
            var defaults = importer.defaultClipAnimations;
            if (defaults == null || defaults.Length == 0) return;
            var clips = new List<ModelImporterClipAnimation>();
            foreach (var take in defaults)
            {
                string name = CleanTakeName(take.takeName);
                var info = meta?.Find(name);
                var c = take;
                c.name = name;
                c.loopTime = info?.loop ?? true;
                c.loopPose = false;            // the bake closes every loop on its own keys
                c.lockRootRotation = true;     // in place: the CharacterController moves and turns the player
                c.keepOriginalOrientation = true;
                c.lockRootHeightY = true;
                c.keepOriginalPositionY = true;
                c.heightFromFeet = false;
                c.lockRootPositionXZ = true;
                c.keepOriginalPositionXZ = true;
                c.mirror = false;
                c.curves = info == null ? Array.Empty<ClipAnimationInfoCurve>() : new[]
                {
                    new ClipAnimationInfoCurve { name = ContactLeft, curve = ContactCurve(info.contactsLeft, info.frames) },
                    new ClipAnimationInfoCurve { name = ContactRight, curve = ContactCurve(info.contactsRight, info.frames) },
                };
                clips.Add(c);
            }
            importer.clipAnimations = clips.ToArray();
        }

        /// <summary>FBX takes come out of Blender as "Armature|walk" or "walk"; the clip is the part after the last '|'.</summary>
        public static string CleanTakeName(string take)
        {
            if (string.IsNullOrEmpty(take)) return take;
            int bar = take.LastIndexOf('|');
            return bar >= 0 ? take.Substring(bar + 1) : take;
        }

        /// <summary>
        /// A 0/1 curve over normalized time (Unity clip curves run 0..1) from flat [start, end, ...] phase windows; a start below 0
        /// wraps to the end of the loop. Edges ramp over <see cref="RampFrames"/> so blends between clips stay continuous.
        /// </summary>
        public static AnimationCurve ContactCurve(float[] windows, int frames)
        {
            var curve = new AnimationCurve();
            if (windows == null || windows.Length < 2) { curve.AddKey(0f, 0f); curve.AddKey(1f, 0f); return Linear(curve); }
            var spans = new List<(float a, float b)>();
            for (int i = 0; i + 1 < windows.Length; i += 2) spans.Add((windows[i], windows[i + 1]));
            if (spans.Exists(s => s.b - s.a >= 1f)) { curve.AddKey(0f, 1f); curve.AddKey(1f, 1f); return Linear(curve); }
            float ramp = RampFrames / Mathf.Max(2, frames) * 0.5f;
            // Periodic: a window is evaluated one loop early and late too, so an edge at phase 0 ramps across the loop seam.
            float Value(float t)
            {
                float v = 0f;
                foreach (var (a, b) in spans)
                    for (int k = -1; k <= 1; k++)
                    {
                        float u = t + k;
                        float up = Mathf.Clamp01((u - (a - ramp)) / (2 * ramp));
                        float down = Mathf.Clamp01(((b + ramp) - u) / (2 * ramp));
                        v = Mathf.Max(v, Mathf.Min(up, down));
                    }
                return v;
            }
            var times = new SortedSet<float> { 0f, 1f };
            foreach (var (a, b) in spans)
                foreach (float edge in new[] { a, b })
                    for (int k = -1; k <= 1; k++)
                        foreach (float e in new[] { edge - ramp + k, edge + ramp + k })
                            if (e > 0f && e < 1f) times.Add((float)Math.Round(e, 5));
            foreach (float t in times) curve.AddKey(t, Value(t));
            return Linear(curve);
        }

        static AnimationCurve Linear(AnimationCurve c)
        {
            for (int i = 0; i < c.length; i++)
            {
                AnimationUtility.SetKeyLeftTangentMode(c, i, AnimationUtility.TangentMode.Linear);
                AnimationUtility.SetKeyRightTangentMode(c, i, AnimationUtility.TangentMode.Linear);
            }
            return c;
        }

        void OnPreprocessTexture()
        {
            if (!Ours(assetPath)) return;
            var importer = (TextureImporter)assetImporter;
            string name = Path.GetFileNameWithoutExtension(assetPath);
            bool normal = name.EndsWith("_normal", StringComparison.Ordinal);
            importer.textureType = normal ? TextureImporterType.NormalMap : TextureImporterType.Default;
            importer.sRGBTexture = !normal;
            importer.alphaSource = assetPath.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ? TextureImporterAlphaSource.FromInput : TextureImporterAlphaSource.None;
            importer.alphaIsTransparency = importer.alphaSource == TextureImporterAlphaSource.FromInput;
            importer.mipmapEnabled = true;
            importer.maxTextureSize = 1024;
            importer.textureCompression = TextureImporterCompression.CompressedHQ;
            importer.wrapMode = TextureWrapMode.Repeat;
            importer.anisoLevel = 4;
        }
    }

    /// <summary>player-locomotion.json (tools/character/bake-clips.mjs), the fields the importer and builder read.</summary>
    [Serializable]
    public sealed class PlayerLocomotionMeta
    {
        public string schema;
        public int fps;
        public Clip[] clips;

        [Serializable]
        public sealed class Clip
        {
            public string name, source;
            public bool loop;
            public float duration, speed, stride;
            public int frames;
            public float[] contactsLeft, contactsRight;
        }

        public Clip Find(string name) => clips?.FirstOrDefault(c => c.name == name);

        public static PlayerLocomotionMeta Load()
        {
            string path = Path.GetFullPath(PlayerImport.LocomotionJson);
            if (!File.Exists(path)) return null;
            var meta = JsonUtility.FromJson<PlayerLocomotionMeta>(File.ReadAllText(path));
            return meta?.schema == "opencity-unity.player-locomotion.v1" ? meta : null;
        }
    }
}
