using System;
using System.Collections.Generic;
using UnityEngine;

namespace OpenCity.Look
{
    /// <summary>
    /// The global shader inputs of the look (see OpenCityLook.hlsl): the texture arrays, the layer tables from textures.json,
    /// the per-tier switches and the light and wet state. One material per kind serves every tier: a tier switch changes
    /// globals only.
    /// </summary>
    public static class LookGlobals
    {
        public const string TextureDir = "OpenCityLook/Textures/";
        public const string TreeDir = "OpenCityLook/Trees/";

        [Serializable] sealed class Table { public Layer[] facade; public Layer[] ground; public Room[] rooms; public int roomCount; }
        [Serializable] sealed class Layer { public string id; public float[] metres; public float tint, normal, metal; public float[] mean; }
        [Serializable] sealed class Room { public int index; public string id, kind; }

        /// <summary>
        /// Per tier (MINIMAL, LOW, MEDIUM, HIGH): parallax rooms, normal-map strength, weathering, paving grime. Grime is 0 on
        /// every tier: the paving is the browser's clean pale paving (the pavement decision of 2026-12-11); the textured,
        /// worn paving comes back as a tier-switchable realism layer once the parity sign-off is done.
        /// </summary>
        public static readonly Vector4[] TierValues =
        {
            new Vector4(0f, 0f, 0.8f, 0f),
            new Vector4(0f, 1f, 1f, 0f),
            new Vector4(1f, 1f, 1f, 0f),
            new Vector4(1f, 1f, 1f, 0f),
        };

        static readonly int FacadeAlbedo = Shader.PropertyToID("_OC_FacadeAlbedo"), FacadeNormal = Shader.PropertyToID("_OC_FacadeNormal");
        static readonly int GroundAlbedo = Shader.PropertyToID("_OC_GroundAlbedo"), GroundNormal = Shader.PropertyToID("_OC_GroundNormal");
        static readonly int Rooms = Shader.PropertyToID("_OC_Rooms");
        static readonly int TreeAlbedo = Shader.PropertyToID("_OC_TreeAlbedo"), TreeNormal = Shader.PropertyToID("_OC_TreeNormal");
        static readonly int SignAtlas = Shader.PropertyToID("_OC_SignAtlas"), PaneAtlas = Shader.PropertyToID("_OC_PaneAtlas");
        static readonly int GroupsId = Shader.PropertyToID("_OC_Groups");
        public const string SignDir = "OpenCityLook/Signs/";
        static readonly int LayerId = Shader.PropertyToID("_OC_Layer"), MeanId = Shader.PropertyToID("_OC_Mean");
        static readonly int GroundLayerId = Shader.PropertyToID("_OC_GroundLayer"), GroundMeanId = Shader.PropertyToID("_OC_GroundMean");
        static readonly int KindId = Shader.PropertyToID("_OC_Kind"), LightId = Shader.PropertyToID("_OC_Light"), TierId = Shader.PropertyToID("_OC_Tier");
        static readonly int WetId = Shader.PropertyToID("_OC_Wet"), OriginId = Shader.PropertyToID("_OC_Origin"), LampsId = Shader.PropertyToID("_OC_Lamps");
        static readonly int LampTintId = Shader.PropertyToID("_OC_LampTint");
        static readonly int TuneId = Shader.PropertyToID("_OC_Tune"), Tune2Id = Shader.PropertyToID("_OC_Tune2"), Tune3Id = Shader.PropertyToID("_OC_Tune3"),
            Tune4Id = Shader.PropertyToID("_OC_Tune4");
        static readonly int SkyZenith = Shader.PropertyToID("_OC_SkyZenith"), SkyHorizon = Shader.PropertyToID("_OC_SkyHorizon"), SkyGround = Shader.PropertyToID("_OC_SkyGround");

        public static string Problem { get; private set; }

        // The textures the globals point at. A global texture is no reference to Unity's asset GC: a single-mode scene load
        // runs Resources.UnloadUnusedAssets, and a texture only the globals use would be unloaded under them (the imported
        // city loads CityBoot that way, and its look then drew white ground, blank signs and untextured trees). A static
        // field is a reference, so the textures stay loaded.
        static readonly List<Texture> held = new List<Texture>();

        /// <summary>True while every global texture is still loaded (false before <see cref="Load"/> or after an unload).</summary>
        public static bool Loaded => held.Count > 0 && held.TrueForAll(t => t != null);

        /// <summary>Loads the arrays and the layer tables. False (and <see cref="Problem"/>) when an asset is missing.</summary>
        public static bool Load(string[] roomKinds)
        {
            Problem = null;
            held.Clear();
            var table = Resources.Load<TextAsset>(TextureDir + "textures");
            if (table == null) { Problem = "textures.json missing"; return false; }
            var t = JsonUtility.FromJson<Table>(table.text);
            foreach (var (id, name) in new[] { (FacadeAlbedo, TextureDir + "facade_albedo"), (FacadeNormal, TextureDir + "facade_nrm"), (GroundAlbedo, TextureDir + "ground_albedo"),
                         (GroundNormal, TextureDir + "ground_nrm"), (Rooms, TextureDir + "rooms"), (TreeAlbedo, TreeDir + "trees_albedo"), (TreeNormal, TreeDir + "trees_nrm") })
            {
                var tex = Resources.Load<Texture2DArray>(name);
                if (tex == null) { Problem = $"{name} is not a Texture2DArray in Resources"; return false; }
                held.Add(tex);
                Shader.SetGlobalTexture(id, tex);
            }
            var signs = Resources.Load<Texture2D>(SignDir + "signs");
            if (signs == null) { Problem = SignDir + "signs is not a Texture2D in Resources"; return false; }
            held.Add(signs);
            Shader.SetGlobalTexture(SignAtlas, signs);
            var panes = Resources.Load<Texture2D>(SignDir + "panes");
            if (panes == null) { Problem = SignDir + "panes is not a Texture2D in Resources"; return false; }
            held.Add(panes);
            Shader.SetGlobalTexture(PaneAtlas, panes);
            // No light groups until a scene sets its own: every group reads level 0 (nothing glows by group).
            if (groups == null) Shader.SetGlobalTexture(GroupsId, Texture2D.blackTexture);
            else Shader.SetGlobalTexture(GroupsId, groups.Texture);
            var layers = new Vector4[8];
            var means = new Vector4[8];
            for (int i = 0; i < t.facade.Length && i < 8; i++)
            {
                var l = t.facade[i];
                layers[i] = new Vector4(1f / l.metres[0], l.tint, l.normal, l.metal);
                means[i] = new Vector4(l.mean[0], l.mean[1], l.mean[2], 0f);
            }
            var groundLayers = new Vector4[4];
            var groundMeans = new Vector4[4];
            for (int i = 0; i < t.ground.Length && i < 4; i++)
            {
                var l = t.ground[i];
                groundLayers[i] = new Vector4(1f / l.metres[0], l.normal, 0f, 0f);
                groundMeans[i] = new Vector4(l.mean[0], l.mean[1], l.mean[2], 0f);
            }
            // Room kind k (ROOM_KINDS order): its first card in the array and how many cards it has.
            var kinds = new Vector4[8];
            for (int k = 0; k < roomKinds.Length && k < 8; k++)
            {
                int first = -1, count = 0;
                foreach (var r in t.rooms) if (r.kind == roomKinds[k]) { if (first < 0) first = r.index; count++; }
                kinds[k] = new Vector4(Mathf.Max(first, 0), Mathf.Max(count, 1), 0f, 0f);
            }
            Shader.SetGlobalVectorArray(LayerId, layers);
            Shader.SetGlobalVectorArray(MeanId, means);
            Shader.SetGlobalVectorArray(GroundLayerId, groundLayers);
            Shader.SetGlobalVectorArray(GroundMeanId, groundMeans);
            Shader.SetGlobalVectorArray(KindId, kinds);
            SetLight(0f);
            SetWet(0f, 0f);
            lampLevel = 0f;
            SetLamps(0f);
            SetTune(Tune);
            SetSky(new Color(0.18f, 0.32f, 0.62f), new Color(0.62f, 0.68f, 0.74f), new Color(0.16f, 0.15f, 0.14f));
            return true;
        }

        static LightGroups groups;

        /// <summary>The light groups the shaders read (<see cref="LightGroups"/>); held here like the textures.</summary>
        public static LightGroups Groups => groups;

        /// <summary>Points the shaders at a scene's light groups (null: none, every group dark).</summary>
        public static void SetGroups(LightGroups value)
        {
            groups = value;
            Shader.SetGlobalTexture(GroupsId, value != null ? value.Texture : Texture2D.blackTexture);
        }

        /// <summary>
        /// Car paint per tier (MINIMAL, LOW, MEDIUM, HIGH), _OC_CarPaint: x the crash marks' detail octaves (vehicle-materials
        /// tiers.js `detail`: 1 on HIGH and MEDIUM, 0 on LOW and MINIMAL, which draw the scuff streaks only).
        /// </summary>
        public static readonly Vector4[] CarPaintValues =
        {
            new Vector4(0f, 0f, 0f, 0f),
            new Vector4(0f, 0f, 0f, 0f),
            new Vector4(1f, 0f, 0f, 0f),
            new Vector4(1f, 0f, 0f, 0f),
        };
        static readonly int CarPaintId = Shader.PropertyToID("_OC_CarPaint");

        /// <summary>Tier switches by tier index (QualityTiers.Names order).</summary>
        public static void SetTier(int tier)
        {
            tier = Mathf.Clamp(tier, 0, TierValues.Length - 1);
            Shader.SetGlobalVector(TierId, TierValues[tier]);
            Shader.SetGlobalVector(CarPaintId, CarPaintValues[tier]);
        }

        /// <summary>Day (0) to night (1): the rooms' daylight level, lamp level and reflection share follow the browser's defaults.</summary>
        public static void SetLight(float night) => Shader.SetGlobalVector(LightId, new Vector4(night, 0.22f, 1.4f, 1f));

        /// <summary>Wet layer: wetness 0..1 (darker, glossier) and puddle share 0..1 (standing water on flat ground).</summary>
        /// <summary>
        /// The floating origin (Unity frame, metres: world = engine position + origin). The shaders add it before hashing
        /// positions, so window rooms, paving and wear stay on the same walls and slabs across a rebase. 0 without one.
        /// </summary>
        public static void SetOrigin(double x, double z)
        {
            Origin = new Vector2((float)x, (float)z);
            Shader.SetGlobalVector(OriginId, new Vector4((float)x, 0f, (float)z, 0f));
        }

        /// <summary>The origin (x, z) last set (<see cref="SetOrigin"/>).</summary>
        public static Vector2 Origin { get; private set; }

        /// <summary>
        /// The day/night clock runs (lane day-cycle; _OC_Lamps.w): street lamps, windows and car lamps each switch at their own moment
        /// of the dusk (OCLampAt, OCSpread). Off, all follow the night level together, as every pinned look, test and smoke has them;
        /// by full day and full night the two are the same.
        /// </summary>
        public static bool Spread { get; private set; }

        public static void SetSpread(bool on)
        {
            if (on == Spread) return;
            Spread = on;
            Shader.SetGlobalVector(LampsId, new Vector4(lampPools.x, lampPools.y, lampLevel, Spread ? 1f : 0f));
        }

        public static void SetWet(float wetness, float puddles) => Shader.SetGlobalVector(WetId, new Vector4(wetness, puddles, 0f, 0f));

        /// <summary>
        /// The street lamp pools' level (game/city/view.js setWeather, R7-7b): dark x (0.25 + rain x 0.22), x 1.7 on the tiers
        /// with dynamic light (MEDIUM, HIGH; the browser's shadow tiers) and x <see cref="UnlitPoolLevel"/> on the others; none
        /// by day (dark 0.01 or less).
        /// </summary>
        public static float StreetPoolLevel(float night, float rain, int tier) =>
            night <= 0.01f ? 0f : night * (0.25f + Mathf.Clamp01(rain) * 0.22f) * (tier >= 2 ? 1.7f : UnlitPoolLevel);

        /// <summary>
        /// The pools' level factor on the tiers that light no lamps (MINIMAL, LOW): the browser's 3. A smoke may override it
        /// (look route --unlit-pool-level).
        /// </summary>
        public const float DefaultUnlitPoolLevel = 3f;
        public static float UnlitPoolLevel = DefaultUnlitPoolLevel;

        /// <summary>
        /// The street pools' colour as the browser's frame shows it (display-encoded 0..1): its #ffce80 pool through its ACES at
        /// the night's exposure 1.0 (three's ACESFilmicToneMapping), 229, 208, 158. The browser adds the pool to the
        /// display-encoded frame after tone mapping; SG_Pool adds the light that lifts the ground by this much on screen
        /// (OpenCityLook.hlsl OCStreetPool). A smoke may override it (look route --pool-tint).
        /// </summary>
        public static readonly Color DefaultStreetPoolColour = new Color(0.897f, 0.817f, 0.621f);
        public static Color StreetPoolColour = DefaultStreetPoolColour;

        /// <summary>
        /// The near street pools on the tiers that light no lamps (MINIMAL, LOW): within <see cref="UnlitPoolRadius"/> of the
        /// camera they take <see cref="UnlitNearPoolShare"/> in place of _OC_Tune2.y. Follow-up 3 lifted them 2.4 times to reach
        /// the browser's bright fixture yard (LOW 184, MINIMAL 198), which also lit bus-stop-2's sidewalk twice as bright as the
        /// browser's. Since follow-up 4 the share scales the browser's alpha (display space) rather than the scene light, and
        /// the clipped sum bends below white (OCStreetPool): at 0.8 the fixture yard reads 186,171,138 and bus-stop-2's
        /// sidewalk 47,46,42 on LOW (browser 184,170,141 and 44,43,41). A smoke may override the share (--unlit-pool-share).
        /// </summary>
        public const float UnlitPoolRadius = 50f;
        public const float DefaultUnlitNearPoolShare = 0.8f;
        public static float UnlitNearPoolShare = DefaultUnlitNearPoolShare;
        static float nearPoolShare = -1f;

        /// <summary>
        /// The street pools' level and the radius round the camera where the near pools take their own share: the lamp spot
        /// lights' radius on MEDIUM and HIGH, <see cref="UnlitPoolRadius"/> on MINIMAL and LOW (0: none). <paramref name="nearShare"/>
        /// is the near pools' share (below 0: _OC_Tune2.y, the share beside the spot lights).
        /// </summary>
        public static void SetLamps(float poolLevel, float spotRadius = 0f, float nearShare = -1f)
        {
            lampPools = new Vector2(poolLevel, spotRadius);
            Shader.SetGlobalVector(LampsId, new Vector4(poolLevel, spotRadius, lampLevel, Spread ? 1f : 0f));
            Shader.SetGlobalVector(LampTintId, StreetPoolColour);
            nearPoolShare = nearShare;
            Shader.SetGlobalVector(Tune2Id, ShownTune2);
        }

        static Vector2 lampPools;
        static float lampLevel;

        /// <summary>
        /// The lamps' level from the weather (lane weather, BACKLOG 39; _OC_Lamps.z, 0..1): street lamp bulbs and car head and tail
        /// lamps glow at the larger of it and the night, so they are on by day under overcast and rain.
        /// </summary>
        public static float LampLevel => lampLevel;

        public static void SetLampLevel(float level)
        {
            level = Mathf.Clamp01(level);
            if (Mathf.Approximately(level, lampLevel)) return;
            lampLevel = level;
            Shader.SetGlobalVector(LampsId, new Vector4(lampPools.x, lampPools.y, lampLevel, Spread ? 1f : 0f));
        }

        /// <summary><see cref="Tune2"/> as the shaders get it: y is the tier's near pool share when it lights no lamps.</summary>
        static Vector4 ShownTune2 => nearPoolShare >= 0f ? new Vector4(Tune2.x, nearPoolShare, Tune2.z, Tune2.w) : Tune2;

        /// <summary>
        /// The look's calibration against the browser's frames (_OC_Tune): x the lit rooms' night level (1 is the browser
        /// shader's own level, and what the downtown towers and the flats on the wide anchor match at hour 0), y how far a lit room's lamp
        /// colour moves to grey at night, z the lit panels' glow (fridges, menu boards, ceiling panels), w the street pools'
        /// gain on the light OCStreetPool works out (1: the browser's display-space pool as it is; 0.85 since follow-up 4,
        /// where bus-stop-2's sidewalk on HIGH reads 38,38,36 against the browser's 35,34,34 and 48,46,41 at 1, and the fixture
        /// yard 163,147,115 against 169,144,112).
        /// </summary>
        public static readonly Vector4 DefaultTune = new Vector4(1f, 0.3f, 0.6f, 0.85f);

        /// <summary>The calibration in use; a smoke may override it (look route --tune) before the look loads.</summary>
        public static Vector4 Tune = DefaultTune;

        public static void SetTune(Vector4 tune)
        {
            Tune = tune;
            Shader.SetGlobalVector(TuneId, tune);
            Shader.SetGlobalVector(Tune2Id, ShownTune2);
            Shader.SetGlobalVector(Tune3Id, Tune3);
            Shader.SetGlobalVector(Tune4Id, Tune4);
        }

        /// <summary>
        /// More calibration (_OC_Tune2): x the site glass's glow after dark (upper-floor windows, shop glass: the browser's
        /// glass glows by its group, blended by its opacity, in its display frame); y the street pools' share inside the
        /// lamp spot lights' radius (the browser draws every lamp's pool and lights the nearest bulbs too); z the light
        /// pools' gain (forecourts, garage decks, porches: the browser's poolMaterial 0.9, added in its display frame); w the
        /// water panels' and house pools' glow (a house pool read through its screen cage: dim grey-blue, not a cyan lamp).
        /// Follow-up 3 (wide, fixture-yard, bus-stop-2 and garage-ledger at night in the rain): y 1.7 brings the fixture
        /// yard's near pool to the browser's cream, z 2.0 lifts the forecourt pools, w 0.15 dims the house pools. Follow-up 4:
        /// y 1, since the near share scales the browser's alpha in display space (OCStreetPool) and the fixture yard's pool
        /// reaches its cream without a lift (HIGH 163,147,115 against the browser's 169,144,112).
        /// </summary>
        public static readonly Vector4 DefaultTune2 = new Vector4(0.6f, 1f, 2f, 0.15f);

        /// <summary>The second calibration in use; a smoke may override it (look route --tune2, --glass-glow) before the look loads.</summary>
        public static Vector4 Tune2 = DefaultTune2;

        /// <summary>
        /// More calibration (_OC_Tune3): x the forecourt canopies' fascia and downlight glow, y the share of the sky's
        /// reflection a site pane keeps by day (a pane sees a building's inside, not the open sky the probe holds), z the
        /// forecourt canopies' light pools (on top of the light pools' gain); w the display level of the ground the street pools
        /// are added to (OCStreetPool: the browser adds them to its frame, the shader cannot read the frame, so it assumes a
        /// ground at this level; 0.2 is the wet night street's). Follow-up 3: the browser's wide frame shows the canopy near
        /// dark (x, z 0.04), and its police station's glass clear by day (y 0).
        /// </summary>
        public static readonly Vector4 DefaultTune3 = new Vector4(0.04f, 0f, 0.04f, 0.2f);

        /// <summary>The third calibration in use; a smoke may override it (look route --tune3) before the look loads.</summary>
        public static Vector4 Tune3 = DefaultTune3;

        /// <summary>
        /// More calibration (_OC_Tune4): x the site glass's glow by day (the share of its group's glow a pane keeps in daylight:
        /// the browser's police station reads clear through its glass at noon, no warm cast); y the display level the street
        /// pools bend to at white (OCStreetPool; the browser clips its sum at white, the inverse tone curve runs away near it,
        /// so the top 0.25 below it bends onto a line that keeps each channel's order); z the
        /// night haze band's height over the horizon in radians (OCClouds: the browser's fog closes the gaps between the
        /// clouds there, URP fogs no skybox); w unused.
        /// </summary>
        public static readonly Vector4 DefaultTune4 = new Vector4(0f, 0.95f, 0.1f, 0f);

        /// <summary>The fourth calibration in use; a smoke may override it (look route --tune4) before the look loads.</summary>
        public static Vector4 Tune4 = DefaultTune4;

        public static void SetSky(Color zenith, Color horizon, Color ground)
        {
            Shader.SetGlobalVector(SkyZenith, zenith);
            Shader.SetGlobalVector(SkyHorizon, horizon);
            Shader.SetGlobalVector(SkyGround, ground);
        }
    }
}
