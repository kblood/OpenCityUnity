// OpenCity look: the Custom Function bodies of the look Shader Graphs (SG_FacadeWall, SG_FacadeGlass, SG_ClearGlass,
// SG_Ground, SG_Painted, SG_Sign, SG_Pool, SG_RoadMarking, SG_TreeBark, SG_TreeLeaves, SG_Clouds, SG_FarMass, SG_FarLand, SG_Water, SG_FarLights).
// The rain streaks are the GameSystems weather kit's (com.gamesystems.weather: PrecipitationLayer, SG_Precipitation).
// A port of the browser facades shader (GameSystems extensions/facades, the
// scheme 0 walls, the membrane roofs and the scheme 5 panes with their room cards) plus the street surfaces and the wet layer.
//
// Frames: the kit writes its meshes in Unity space, which is the browser's right-handed frame with x negated. Every function
// here mirrors its world inputs back (x * -1) and works in the browser frame, so hashes, cells and room draws match the
// browser. Face tangents are the mirrored face "right" vector with w = -1, so Unity's bitangent is the browser's
// cross(N, R) mirrored and the tangent-space normals below need no flip.
//
// Global inputs (set by OpenCity.Look.LookGlobals, never per material, so one material per kind serves every tier):
//   _OC_FacadeAlbedo / _OC_FacadeNormal   Texture2DArray, one slice per facade layer (stucco .. roof-tile)
//   _OC_GroundAlbedo / _OC_GroundNormal   Texture2DArray, asphalt, sidewalk, grass, soil
//   _OC_Rooms                              Texture2DArray, the 13 room cards
//   _OC_TreeAlbedo / _OC_TreeNormal       Texture2DArray, bark, oak leaves, conifer leaves (tools/look/build_trees.py)
//   _OC_SignAtlas  Texture2D, the sign faces' lettering (tools/look/build_signs.py); alpha = glow mask
//   _OC_PaneAtlas  Texture2D, the bus stop panes' drawings (maps, adverts, flags, timetables; tools/look/build_signs.py)
//   _OC_Groups     Texture2D (R, point), the light groups' levels (OpenCity.Look.LightGroups): group i at (i & 255, i >> 8);
//                  a part names its group as index + 1 in a vertex channel, 0 for none
//   _OC_Layer[i]   1 / metres per tile, tint share, normal strength, metalness       (facade layers)
//   _OC_Mean[i]    mean linear albedo of the layer (tinting divides by it)
//   _OC_GroundLayer[i]  1 / metres per tile, normal strength
//   _OC_Kind[k]    first card, card count of room kind k (ROOM_KINDS order)
//   _OC_Light      night (0 day .. 1 night), daylight room level, lamp level, reflection share
//   _OC_Tier       parallax rooms (0/1), normal-map strength, weathering, paving grime (0: the browser's clean paving; the
//                  textured, worn paving returns as a realism layer later, LookGlobals.TierValues)
//   _OC_Wet        wetness 0..1, puddle share 0..1, unused, unused
//   _OC_Lamps      street lamp pool level (view.js R7-7b: dark x (0.25 + rain x 0.22) x 1.7 or 3), the lamp spot lights'
//                  radius round the camera (0: none; CityLight.LampRadius), unused, unused
//   _OC_LampTint   the street pools' colour as the browser's frame shows it (display-encoded 0..1: #ffce80 through its ACES)
//   _OC_Tune       calibration against the browser's frames: lit room night level, lit room night grey share, lit panel
//                  glow, street pool gain (LookGlobals.DefaultTune)
//   _OC_Tune2      more calibration (LookGlobals.DefaultTune2): x the site glass's night glow, y the street pools' share
//                  inside the spot lights' radius, z the light pools' gain (view.js poolMaterial 0.9), w the water panels' and
//                  house pools' glow
//   _OC_Tune3      more calibration (LookGlobals.DefaultTune3): x the canopy panels' glow, y the site glass's day sky
//                  reflection, z the canopy pools' gain, w the ground's display level the street pools are added to
//   _OC_Tune4      more calibration (LookGlobals.DefaultTune4): x the site glass's glow by day, y the display level the street
//                  pools bend to at white (OCStreetPool), z the night haze band's height over the horizon (rad, OCClouds), w unused
//   _OC_Origin     the floating origin (Unity frame, metres; xyz added to engine positions), 0 without one
//   _OC_SkyZenith / _OC_SkyHorizon / _OC_SkyGround   linear sky colours for the glass skyline band
//   _OC_Clouds     cloud cover 0..1 (the weather's cloudCover), drift time (s), sun visible 0..1, fbm octaves (0: none)
//   _OC_CloudLit / _OC_CloudShade / _OC_CloudHorizon   linear cloud colours (lit side, thick core, the haze at the horizon)
//   _OC_CloudSun   xyz towards the sun (Unity frame), w unused; _OC_CloudSunColour rgb; _OC_CloudWind xy drift (browser uv / s)
//   _OC_Far        the far field (OpenCity.Look.FarField): x dark (0 day .. 1 night), y time (s: the aviation lights' beat),
//                  z sprite pixels (screen height / 2 tan(fov / 2)), w the street lights' reach (m: the tier's aerial x 1.6)
//   _OC_FarTune    calibration against the browser's horizon: far window glow, light sprite gain, sea gain, unused
//   _OC_Sea        x the shelf's share of the shallow colour, y model (0 flat, 1 calm, 2 waves), z sun strength 0..1, w unused
//   _OC_SeaRect    the near sea's rectangle (the bay's bounds, browser frame x0, z0, x1, z1)
//   _OC_SeaDeep / _OC_SeaShallow / _OC_SeaSky / _OC_SeaHorizon   linear sea colours (deep and shallow body, zenith, horizon)
//   _OC_SeaSun     xyz towards the sun (Unity frame); _OC_SeaSunColour rgb (the sun's colour x its strength)
#ifndef OPENCITY_LOOK_INCLUDED
#define OPENCITY_LOOK_INCLUDED

TEXTURE2D_ARRAY(_OC_FacadeAlbedo); SAMPLER(sampler_OC_FacadeAlbedo);
TEXTURE2D_ARRAY(_OC_FacadeNormal); SAMPLER(sampler_OC_FacadeNormal);
TEXTURE2D_ARRAY(_OC_GroundAlbedo); SAMPLER(sampler_OC_GroundAlbedo);
TEXTURE2D_ARRAY(_OC_GroundNormal); SAMPLER(sampler_OC_GroundNormal);
TEXTURE2D_ARRAY(_OC_Rooms); SAMPLER(sampler_OC_Rooms);
TEXTURE2D_ARRAY(_OC_TreeAlbedo); SAMPLER(sampler_OC_TreeAlbedo);
TEXTURE2D_ARRAY(_OC_TreeNormal); SAMPLER(sampler_OC_TreeNormal);
TEXTURE2D(_OC_SignAtlas); SAMPLER(sampler_OC_SignAtlas);
TEXTURE2D(_OC_PaneAtlas); SAMPLER(sampler_OC_PaneAtlas);
TEXTURE2D(_OC_Groups);
float4 _OC_Layer[8];
float4 _OC_Mean[8];
float4 _OC_GroundLayer[4];
float4 _OC_GroundMean[4];
float4 _OC_Kind[8];
float4 _OC_Light;
float4 _OC_Tier;
float4 _OC_Wet;
float4 _OC_Lamps;
float4 _OC_LampTint;
float4 _OC_Tune;
float4 _OC_Tune2;
float4 _OC_Tune3;
float4 _OC_Tune4;
float4 _OC_Origin;
float4 _OC_SkyZenith;
float4 _OC_SkyHorizon;
float4 _OC_SkyGround;
float4 _OC_Clouds;
float4 _OC_CloudLit;
float4 _OC_CloudShade;
float4 _OC_CloudHorizon;
float4 _OC_CloudSun;
float4 _OC_CloudSunColour;
float4 _OC_CloudWind;
float4 _OC_Far;
float4 _OC_FarTune;
float4 _OC_Sea;
float4 _OC_SeaRect;
float4 _OC_SeaDeep;
float4 _OC_SeaShallow;
float4 _OC_SeaSky;
float4 _OC_SeaHorizon;
float4 _OC_SeaSun;
float4 _OC_SeaSunColour;

#define OC_CONCRETE 1
#define OC_BLOCK 3
#define OC_MEMBRANE 6
#define OC_MIRROR float3(-1.0, 1.0, 1.0)
// An engine-space position (the Shader Graph's absolute world position) in the browser's world frame: plus the floating
// origin, x mirrored. Every hash and pattern starts from it, so nothing slides across a rebase.
#define OC_WORLD(p) (((p) + _OC_Origin.xyz) * OC_MIRROR)

// The level of light group g (index + 1, as the kit writes it; 0 = none, level 0): the browser's runtime level for the group's
// kind, darkness and trading state (buildings/runtime.js lightLevel), which a part scales by its own share.
float OCGroup(float g)
{
    int i = (int)(g + 0.5) - 1;
    if (i < 0) return 0.0;
    return LOAD_TEXTURE2D(_OC_Groups, int2(i & 255, i >> 8)).r;
}

float OCHash(float3 p)
{
    p = frac(p * float3(0.1031, 0.1030, 0.0973));
    p += dot(p, p.yzx + 33.33);
    return frac((p.x + p.y) * p.z);
}

float OCNoise(float2 p)
{
    float2 i = floor(p), f = frac(p);
    f = f * f * (3.0 - 2.0 * f);
    float a = OCHash(float3(i, 1.7)), b = OCHash(float3(i + float2(1.0, 0.0), 1.7));
    float c = OCHash(float3(i + float2(0.0, 1.0), 1.7)), d = OCHash(float3(i + float2(1.0, 1.0), 1.7));
    return lerp(lerp(a, b, f.x), lerp(c, d, f.x), f.y);
}

// Anti-aliased box: 1 inside [lo, hi], 0 outside, a one-pixel ramp at the edges.
float OCBox(float2 p, float2 lo, float2 hi, float2 fw)
{
    float2 a = saturate((p - lo) / fw + 0.5);
    float2 b = saturate((hi - p) / fw + 0.5);
    return a.x * a.y * b.x * b.y;
}

float OCBand(float x, float lo, float hi, float w)
{
    return saturate((x - lo) / w + 0.5) * saturate((hi - x) / w + 0.5);
}

float3 OCLayerAlbedo(int i, float2 uv, float3 tint)
{
    float3 tex = SAMPLE_TEXTURE2D_ARRAY(_OC_FacadeAlbedo, sampler_OC_FacadeAlbedo, uv, i).rgb;
    float3 tinted = tex / max(_OC_Mean[i].rgb, 0.02) * tint;
    return lerp(tex, tinted, _OC_Layer[i].y);
}

// Tangent-space normal (x along the face right, y along its up) and roughness of a layer.
float3 OCLayerNormal(int i, float2 uv, out float rough)
{
    float3 t = SAMPLE_TEXTURE2D_ARRAY(_OC_FacadeNormal, sampler_OC_FacadeNormal, uv, i).rgb;
    rough = t.z;
    float2 n = (t.xy * 2.0 - 1.0) * _OC_Layer[i].z * _OC_Tier.y;
    return normalize(float3(n, 1.0));
}

// The browser frame of a face: world position, normal, right and up (bitangent).
void OCFrame(float3 posWS, float3 normalWS, float3 tangentWS, out float3 P, out float3 Nw, out float3 Rw, out float3 Bw)
{
    P = OC_WORLD(posWS);
    Nw = normalize(normalWS * OC_MIRROR);
    float3 r = tangentWS * OC_MIRROR;
    Rw = normalize(r - Nw * dot(r, Nw) + 1e-6);
    Bw = cross(Nw, Rw);
}

// Wet layer for a surface: darker (porous surfaces soak up), smoother, and on flat ground standing water in the dips.
void OCWet(float flat, float porosity, float2 fm, inout float3 alb, inout float rough, inout float3 nT, inout float ao)
{
    float wet = _OC_Wet.x;
    if (wet <= 0.0) return;
    alb *= lerp(1.0, 1.0 - 0.45 * porosity, wet);
    rough = lerp(rough, rough * lerp(0.55, 0.35, flat), wet);
    float pool = flat * _OC_Wet.y * smoothstep(0.58, 0.72, OCNoise(fm * 0.18 + 3.1) * 0.7 + OCNoise(fm * 0.9) * 0.3);
    alb *= 1.0 - 0.35 * pool;
    rough = lerp(rough, 0.03, pool);
    nT = normalize(lerp(nT, float3(0.0, 0.0, 1.0), pool));
}

// ---- walls and roofs (scheme 0 boxes) -----------------------------------------------------------------------------------
//   Face: f.x, f.y (metres across the face from its lower left corner), L, H (face size)
//   Mat:  layer + 1 (0 = plain colour), roof layer + 1, seed, wear
//   Info: face kind (0 side, 1 top, 2 bottom), facade flags, unused, unused
//   Tint: linear instance colour
void OCWall_float(float4 Face, float4 Mat, float4 Info, float4 Tint, float3 PosWS, float3 NormalWS, float3 TangentWS,
    out float3 BaseColor, out float3 NormalTS, out float Metallic, out float Smoothness, out float Occlusion, out float3 Emission)
{
    float3 P, Nw, Rw, Bw;
    OCFrame(PosWS, NormalWS, TangentWS, P, Nw, Rw, Bw);
    float2 f = Face.xy;
    float L = Face.z, H = Face.w;
    int layer = (int)(Mat.x + 0.5) - 1;
    int roof = (int)(Mat.y + 0.5) - 1;
    float seed = Mat.z;
    float wear = Mat.w * _OC_Tier.z;
    int flags = (int)(Info.y + 0.5);
    bool vertical = Info.x < 0.5;
    bool roofTop = Info.x > 0.5 && Info.x < 1.5 && roof >= 0;
    bool world = (flags & 32) != 0 || !vertical;
    float2 fm = world ? float2(dot(P, Rw), dot(P, Bw)) : f;
    float2 fw = max(fwidth(fm), 1e-4);
    float3 tint = Tint.rgb;

    float3 alb = tint;
    float rough = 0.8;
    float3 nT = float3(0.0, 0.0, 1.0);
    float metal = 0.0;
    float ao = 1.0;
    int base = roofTop ? roof : layer;
    float macro = OCNoise(P.xz * 0.09 + float2(P.y * 0.05, seed * 13.0));

    if (base >= 0)
    {
        float3 baseTint = tint;
        if (roofTop && base == OC_MEMBRANE)
        {
            // A city seen from above is a mix: dark bitumen decks, weathered grey gravel and the paler modern membranes.
            float rv = OCHash(float3(seed * 31.7, 4.1, 1.3));
            baseTint = rv < 0.3 ? lerp(float3(0.12, 0.12, 0.125), float3(0.2, 0.2, 0.21), rv / 0.3)
                : rv < 0.6 ? lerp(float3(0.3, 0.3, 0.29), float3(0.42, 0.41, 0.39), (rv - 0.3) / 0.3)
                : lerp(float3(0.5, 0.5, 0.49), float3(0.8, 0.8, 0.78), (rv - 0.6) / 0.4);
        }
        float2 uv = fm * _OC_Layer[base].x + float2(seed * 7.31, seed * 3.17);
        if (base == OC_BLOCK) uv.x *= 1.5;
        alb = OCLayerAlbedo(base, uv, baseTint);
        if (base == OC_BLOCK) alb = lerp(baseTint, alb, 0.38);
        if (_OC_Tier.y > 0.0) nT = OCLayerNormal(base, uv, rough);
        else rough = SAMPLE_TEXTURE2D_ARRAY(_OC_FacadeNormal, sampler_OC_FacadeNormal, uv, base).b;
        metal = _OC_Layer[base].w;

        if (base == OC_CONCRETE && vertical)
        {
            // Board-formed or precast concrete: form-tie holes on a 0.6 m grid (gone before they get finer than a pixel)
            // and a sealed panel joint every few metres.
            float fwm = max(fw.x, fw.y);
            float2 tp = abs(frac(fm / 0.6 + 0.5) - 0.5) * 0.6;
            float tie = (1.0 - smoothstep(0.014, 0.014 + fwm, length(tp))) * (1.0 - smoothstep(0.006, 0.02, fwm));
            float2 pw = float2(3.6 + 2.6 * step(0.5, frac(seed * 5.7)), 3.0);
            float2 pj = abs(frac(fm / pw + 0.5) - 0.5) * pw;
            float2 jl = 1.0 - smoothstep(0.012 - 0.5 * fw, 0.012 + 0.5 * fw, pj);
            float joint = max(jl.x, 0.6 * jl.y) * (1.0 - smoothstep(0.04, 0.12, fwm));
            alb *= 1.0 - 0.32 * joint - 0.3 * tie;
            ao *= 1.0 - 0.2 * joint;
        }

        if (roofTop && base == OC_MEMBRANE)
        {
            if (L > 4.0 && H > 4.0)
            {
                // Membrane seams every 1.8 m and, on some 7 m cells clear of the edges, a rooftop unit (HVAC, a hatch)
                // painted as a lighter block with its shadow.
                float fade = 1.0 - smoothstep(0.05, 0.2, max(fw.x, fw.y));
                float sj = abs(frac(f.x / 1.8 + 0.5) - 0.5) * 1.8;
                alb *= 1.0 - 0.1 * (1.0 - smoothstep(0.01 - 0.5 * fw.x, 0.01 + 0.5 * fw.x, sj)) * fade;
                float2 rc = floor(f / 7.0);
                float hr = OCHash(float3(rc, seed * 41.0 + 3.0));
                if (hr < 0.4 && rc.x * 7.0 > 0.9 && rc.y * 7.0 > 0.9 && rc.x * 7.0 + 7.0 < L - 0.9 && rc.y * 7.0 + 7.0 < H - 0.9)
                {
                    float2 size = float2(1.4, 1.1) + float2(frac(hr * 17.3), frac(hr * 29.1)) * float2(1.6, 1.1);
                    float2 lo = rc * 7.0 + 0.8 + float2(frac(hr * 5.3), frac(hr * 9.7)) * (5.4 - size);
                    float unit = OCBox(f, lo, lo + size, fw);
                    float drop = OCBox(f, lo + float2(0.3, -0.45), lo + size + float2(0.3, -0.45), fw) * (1.0 - unit);
                    float3 unitCol = float3(0.62, 0.63, 0.62) * (0.85 + 0.3 * frac(hr * 3.1));
                    alb = lerp(alb, unitCol, unit);
                    alb *= 1.0 - 0.45 * drop;
                    metal = lerp(metal, 0.4, unit);
                }
            }
            // A smooth sheet (the source texture only as a faint grain) in two-metre rolls with lapped seams and ponding.
            float3 plain = baseTint * (0.93 + 0.14 * macro);
            alb = lerp(plain, alb, 0.3);
            nT = normalize(lerp(float3(0.0, 0.0, 1.0), nT, 0.3));
            float seam = OCBand(frac(fm.x * 0.5), 0.0, 0.02, fw.x * 0.5);
            float pond = smoothstep(0.55, 0.8, OCNoise(fm * 0.35 + seed * 9.0));
            alb *= 1.0 - (0.1 * seam + 0.16 * wear * pond);
        }
    }

    // Weathering: large-scale blotches, rain splash at the foot of a wall, streaks run down from the parapet.
    alb *= 1.0 + (macro - 0.5) * 0.34 * wear;
    if (vertical)
    {
        float above = world ? P.y - 0.1 : f.y;
        float splashH = 0.35 + 0.55 * OCNoise(float2(fm.x * 0.7, 2.5));
        float splash = 1.0 - smoothstep(splashH * 0.55, splashH, above);
        float climb = 1.0 - smoothstep(0.0, 1.8 + 1.4 * OCNoise(float2(fm.x * 0.25, 7.5)), above);
        float dirt = min(1.0, wear * 1.5);
        float grime = dirt * (0.75 * splash * (0.65 + 0.35 * OCNoise(float2(fm.x * 1.3, above * 3.0))) + 0.42 * climb * climb);
        alb *= lerp(float3(1.0, 1.0, 1.0), float3(0.38, 0.36, 0.31), clamp(grime, 0.0, 0.85));
        float run = 1.5 + 8.0 * OCNoise(float2(fm.x * 0.45 + seed * 7.0, 4.0));
        float column = smoothstep(0.42, 0.72, OCNoise(float2(fm.x * 1.7 + seed * 11.0, seed * 5.0)));
        column *= 0.55 + 0.45 * OCNoise(float2(fm.x * 6.1 + seed * 3.0, f.y * 0.35));
        alb *= 1.0 - 0.42 * wear * column * (1.0 - smoothstep(0.0, run, H - f.y));
    }

    OCWet(vertical ? 0.0 : 1.0, vertical ? 0.35 : 0.6, fm, alb, rough, nT, ao);
    BaseColor = saturate(alb);
    NormalTS = nT;
    Metallic = metal;
    Smoothness = 1.0 - rough;
    Occlusion = ao;
    Emission = float3(0.0, 0.0, 0.0);
}

// ---- glass panes with rooms behind (scheme 5) ---------------------------------------------------------------------------
// What a viewer sees through one window: the room card (parallax interior on MEDIUM/HIGH, a flat picture on LOW and MINIMAL),
// blinds or curtains, and the night light. The reflection itself is URP's (specular workflow, the reflection probe); this
// returns the room as emission and the glass F0.
void OCRoom(float2 p, float3 room, float kind, float3 cell, float2 glassUV, float3 Vt, float far, float tinted, float seed,
    float litShare, float farY, float farRun, out float3 interior)
{
    float h1 = OCHash(cell), h2 = OCHash(cell + 3.7), h3 = OCHash(cell + 11.3);
    float night = _OC_Light.x;
    interior = float3(0.0, 0.0, 0.0);
    float fa = smoothstep(0.3, 1.0, far);
    float bh = OCHash(float3(seed * 91.0, 7.7, 2.1));
    float bLit = bh < 0.2 ? 0.12 + bh : 0.35 + 2.0 * (bh - 0.2);
    float floorLit = lerp(0.45 + 1.1 * OCHash(float3(cell.y, seed * 91.0, 4.1)), 1.0, farY * fa);
    float3 section = float3(floor(cell.x / 12.0 + frac(bh * 7.1)), floor(cell.y / 4.0 + frac(bh * 13.3)), cell.z + 5.3);
    float litProb = saturate(litShare * bLit * floorLit * (0.3 + 1.4 * OCHash(section)));
    float3 run = float3(floor(cell.x / 6.0), cell.y, cell.z + 2.9);
    float rh = OCHash(run), rFar = max(farRun, farY);
    float lit = lerp(step(h2, litProb), lerp(step(rh, litProb), litProb, rFar), fa);
    float hc = frac(h3 * 41.7);
    bool office = kind > 1.5 && kind < 2.5, shop = kind > 3.5 && kind < 4.5;
    float3 lamp = hc < 0.38 ? float3(1.0, 0.68, 0.4) : hc < 0.62 ? float3(1.0, 0.8, 0.56) : hc < 0.78 ? float3(1.0, 0.9, 0.76)
        : hc < 0.92 ? float3(0.84, 0.92, 1.0) : float3(0.46, 0.58, 1.0);
    float tv = office || shop ? 0.0 : step(0.92, hc);
    if (office) lamp = hc < 0.55 ? float3(1.0, 0.93, 0.82) : float3(0.86, 0.93, 1.0);
    if (shop) lamp = float3(1.0, 0.9, 0.76);
    float rc = frac(rh * 41.7);
    float3 runLamp = office ? (rc < 0.55 ? float3(1.0, 0.93, 0.82) : float3(0.86, 0.93, 1.0)) : shop ? float3(1.0, 0.9, 0.76)
        : rc < 0.6 ? float3(1.0, 0.72, 0.45) : rc < 0.86 ? float3(1.0, 0.86, 0.68) : float3(0.86, 0.92, 1.0);
    float3 meanLamp = office ? float3(0.94, 0.93, 0.9) : shop ? float3(1.0, 0.9, 0.76) : float3(0.93, 0.77, 0.63);
    lamp = lerp(lamp, lerp(runLamp, meanLamp, rFar), fa);
    tv = lerp(tv, office || shop ? 0.0 : 0.08, fa);
    float lvDay = lerp(frac(h1 * 7.3), 0.5, fa), lvNight = lerp(frac(h1 * 13.1), lerp(frac(rh * 13.1), 0.5, rFar), fa);
    float level = lerp(_OC_Light.y * (0.7 + 0.6 * lvDay),
        lerp(0.045, _OC_Light.z * (0.3 + 0.95 * lvNight) * (1.0 - 0.6 * tv) * (1.0 + 0.6 * fa), lit), night);
    // Calibration (_OC_Tune.xy): a lit room after dark lands on the browser's display value (its ACES fit, not URP's ACES).
    level *= lerp(1.0, _OC_Tune.x, night * lit);
    lamp = lerp(lamp, dot(lamp, float3(0.2126, 0.7152, 0.0722)), _OC_Tune.y * lit);
    float3 tone = lerp(float3(1.0, 1.0, 1.0), lamp, night);
    float lampAt = frac(h1 * 29.3);
    float pool = 0.45 + 0.85 * exp(-5.0 * (glassUV.x - lampAt) * (glassUV.x - lampAt)) * (0.7 + 0.3 * saturate(glassUV.y));
    pool = lerp(1.0, pool, night * lit * (1.0 - far) * (office ? 0.0 : 1.0));
    if (kind > 0.5)
    {
        float4 card = _OC_Kind[(int)(kind - 0.5)];
        float layer = card.x + min(floor(h1 * card.y), card.y - 1.0);
        float3 p0 = float3(clamp(p / room.xy, 0.001, 0.999), 0.0);
        float3 v = Vt;
        if (h3 > 0.5) { p0.x = 1.0 - p0.x; v.x = -v.x; }
        float2 uv;
        float lod = log2(max(max(fwidth(p0.x), fwidth(p0.y)) * 512.0 * 0.6, 1.0));
        if (_OC_Tier.x > 0.5 && far < 0.6)
        {
            float3 d = float3(-v.x / room.x, -v.y / room.y, max(v.z, 0.02) / room.z);
            d = sign(d) * max(abs(d), 1e-5);
            float3 t3 = (step(0.0, d) - p0) / d;
            float t = min(min(t3.x, t3.y), t3.z);
            float3 hit = saturate(p0 + d * t);
            uv = 0.5 + (hit.xy - 0.5) / (1.0 + hit.z);
        }
        else
        {
            // Flat picture (LOW, MINIMAL, far panes): the middle of the card, slid by the view direction and by a per-window
            // offset, so neighbouring windows show different parts of their rooms.
            float2 look = clamp(-v.xy / max(v.z, 0.25), -1.5, 1.5);
            uv = clamp(0.5 + (p0.xy - 0.5) * 0.62 + look * 0.12 + (float2(h2, frac(h1 * 5.3)) - 0.5) * 0.16, 0.02, 0.98);
        }
        interior = SAMPLE_TEXTURE2D_ARRAY_LOD(_OC_Rooms, sampler_OC_Rooms, uv, layer, lod).rgb * level * tone * pool;
        // Blinds (pulled down from the top) or curtains (drawn in from the sides), just behind the glass.
        float slat = lerp(0.78 + 0.22 * smoothstep(0.25, 0.75, frac(p.y / 0.04)), 0.9, saturate(fwidth(p.y) / 0.03));
        float bLim = 0.2 + 0.12 * night, cLim = bLim + 0.14 + 0.08 * night;
        float drop = lerp(0.15 + 0.7 * frac(h3 * 7.31), 0.97, night * step(0.55, frac(h3 * 17.9)));
        float blinds = step(h3, bLim) * step(1.0 - drop, glassUV.y);
        float side = lerp(0.08 + 0.24 * frac(h3 * 13.7), 0.5, night * step(0.6, frac(h3 * 19.3)));
        float curtain = step(bLim, h3) * step(h3, cLim) * max(step(glassUV.x, side), step(1.0 - side * 0.85, glassUV.x));
        float3 fabric = lerp(float3(0.78, 0.72, 0.62), lerp(float3(0.45, 0.5, 0.58), float3(0.55, 0.32, 0.25), step(0.5, frac(h3 * 5.1))),
            step(0.4, frac(h3 * 3.3)));
        float folds = 0.82 + 0.18 * sin(glassUV.x * 60.0 + h3 * 9.0);
        float home = step(kind, 1.5) + step(2.5, kind) * step(kind, 3.5);
        float nets = home * step(cLim, h3) * step(h3, cLim + 0.16) * step(glassUV.y, 0.93);
        float shade = max(blinds, curtain);
        float3 slats = lerp(lerp(float3(0.8, 0.79, 0.76), float3(0.66, 0.62, 0.54), step(0.45, frac(h3 * 23.7))), float3(0.5, 0.52, 0.54),
            step(0.8, frac(h3 * 23.7)));
        float3 cover = blinds > 0.5 ? slats * slat : fabric * folds;
        float coverLight = lerp(_OC_Light.y * 0.95, lerp(0.02, _OC_Light.z * 0.42 * pool * (1.0 - 0.5 * tv), lit), night);
        // A blind lit from behind after dark takes the lit room's calibration too (_OC_Tune.x).
        coverLight *= lerp(1.0, _OC_Tune.x, night * lit);
        interior = lerp(interior, cover * coverLight * tone, shade * (1.0 - 0.5 * far));
        interior = lerp(interior, float3(0.86, 0.85, 0.8) * coverLight * tone, nets * 0.6 * (1.0 - 0.5 * far));
    }
}

//   Face: f.x, f.y, L, H of this face
//   Room: room width (bay), height (storey), sill (the first storey's offset), depth
//   Pane: room kind + 1 (0 = none), seed, facade flags, lit share
//   Tint: rgb unused, a = 1 on the glass faces, 0 on the frame edges
void OCGlass_float(float4 Face, float4 Room, float4 Pane, float4 Tint, float3 PosWS, float3 NormalWS, float3 TangentWS, float3 ViewWS,
    out float3 BaseColor, out float3 NormalTS, out float3 Specular, out float Smoothness, out float Occlusion, out float3 Emission)
{
    float3 P, Nw, Rw, Bw;
    OCFrame(PosWS, NormalWS, TangentWS, P, Nw, Rw, Bw);
    float3 Vw = normalize(ViewWS * OC_MIRROR);
    float3 Vt = float3(dot(Vw, Rw), dot(Vw, Bw), dot(Vw, Nw));
    float2 f = Face.xy;
    float L = Face.z, H = Face.w;
    float kind = Pane.x, seed = Pane.y;
    int flags = (int)(Pane.z + 0.5);
    float tinted = (flags & 1024) != 0 ? 1.0 : 0.0;
    float2 fw = max(fwidth(f), 1e-4);
    bool metalFrame = (flags & 64) != 0;
    float3 frameCol = metalFrame ? float3(0.42, 0.44, 0.45) : float3(0.88, 0.87, 0.84);
    float3 frameSpec = metalFrame ? lerp(float3(0.04, 0.04, 0.04), frameCol, 0.6) : float3(0.04, 0.04, 0.04);
    frameCol *= metalFrame ? 0.4 : 1.0;

    if (Tint.a < 0.5)
    {
        BaseColor = frameCol;
        NormalTS = float3(0.0, 0.0, 1.0);
        Specular = frameSpec;
        Smoothness = 0.55;
        Occlusion = 1.0;
        Emission = float3(0.0, 0.0, 0.0);
        return;
    }

    float3 room = float3(Room.x, Room.y, Room.w);
    float2 p = float2(f.x + 0.5 * (room.x - L), f.y + Room.z);
    float3 paneMid = P - Rw * (f.x - 0.5 * L) - Bw * (f.y - 0.5 * H);
    float2 gUV = f / float2(L, H);
    float3 cell = float3(floor(paneMid.xz * 0.5), seed * 17.0 + floor(paneMid.y / 3.0));
    if ((flags & 512) != 0)
    {
        // Open plan: wide rooms laid out along the wall in world space, shared by every pane in front of them.
        float along = dot(P, Rw) + seed * 37.0;
        float ri = floor(along / room.x);
        p.x = along - ri * room.x;
        cell = float3(ri * 7.0, floor(dot(paneMid, Nw) * 0.5) * 3.0 + floor(paneMid.y / 3.0), seed * 17.0);
    }
    else if (L > room.x * 1.5)
    {
        // A pane wider than one room (a ribbon run) looks into a row of rooms, one per bay.
        float rw = L / floor(L / room.x + 0.5);
        float ri = floor(f.x / rw);
        p.x = f.x - ri * rw;
        room.x = rw;
        gUV.x = p.x / rw;
        cell.xy += ri * 7.0;
    }
    float far = smoothstep(0.15, 0.6, fw.x / max(room.x, 0.1));
    float farY = smoothstep(0.3, 1.0, fw.y / max(room.y, 0.1));
    float farRun = smoothstep(0.3, 1.0, fw.x / max(room.x * 6.0, 0.1));
    float frame = 1.0 - OCBox(f, float2(0.035, 0.035), float2(L, H) - 0.035, fw);

    float3 interior;
    OCRoom(p, room, kind, cell, gUV, Vt, far, tinted, seed, Pane.w, farY, farRun, interior);

    // Each pane sits a hair off true, so neighbouring panes reflect different parts of the sky and the street.
    float h1 = OCHash(cell), h2 = OCHash(cell + 3.7);
    float tilt = lerp(0.05, 0.025, tinted);
    float3 nT = normalize(float3((h1 - 0.5) * tilt, (h2 - 0.5) * tilt, 1.0));
    float3 n = normalize(Nw + (Rw * (h1 - 0.5) + Bw * (h2 - 0.5)) * tilt);
    float3 r = reflect(-Vw, n);
    float cosT = saturate(dot(n, Vw));
    float f0 = lerp(0.06, 0.09, tinted);
    float fres = f0 + (1.0 - f0) * pow(1.0 - cosT, 5.0);
    float3 envTint = lerp(float3(1.0, 1.0, 1.0), float3(0.75, 0.9, 0.95), tinted);
    // Buildings across the street in the reflection: a ragged skyline band above the horizon replaces the sky there.
    float az = atan2(r.z, r.x) * 9.0 + seed * 37.0;
    float skyline = 0.04 + 0.22 * OCHash(float3(floor(az), 2.0, 5.0));
    float band = step(r.y, skyline) * 0.75 * step(0.0, r.y) * (1.0 - far * 0.5);
    float3 skylineCol = _OC_SkyGround.rgb * 1.35 + _OC_SkyHorizon.rgb * 0.12;
    float3 roomTint = lerp(float3(0.42, 0.52, 0.52), float3(0.42, 0.52, 0.52) * (0.85 / 0.52), _OC_Light.x);
    interior *= lerp(float3(1.0, 1.0, 1.0), roomTint, tinted);
    interior *= 1.0 - 0.5 * smoothstep(0.0, 0.6, far) * (1.0 - _OC_Light.x);

    float3 glassEmit = interior * (1.0 - fres) + skylineCol * envTint * fres * band * _OC_Light.w;
    BaseColor = lerp(float3(0.015, 0.017, 0.018), frameCol, frame);
    NormalTS = normalize(lerp(nT, float3(0.0, 0.0, 1.0), frame));
    Specular = lerp(f0 * envTint * _OC_Light.w, frameSpec, frame);
    Smoothness = lerp(0.94, 0.55, frame);
    Occlusion = lerp(1.0 - band, 1.0, frame);
    Emission = glassEmit * (1.0 - frame);
}

// ---- see-through glass (shop windows, doors, bus shelters) ----------------------------------------------------------------
//   Face:  KitMesh face coordinates (u L, v H, L, H)
//   Light: light group + 1 (0 none), the pane's share of it, metalness, shelter (1: the bus shelter's toughened glass)
//   Tint:  linear glass colour, a = opacity
// As the browser's (game/buildings/view.js): the site glass is roughness 0.08, metalness 0.35, opacity 0.42 (doors 0.3 and
// 0.38) and glows in one warm interior colour (#ffd9a8) by its group's level x share x 1.7; doors and unlit panes never
// glow. The browser blends the whole lit colour, reflection and glow included, by the opacity; so does this graph (normal
// alpha blending, not URP's preserve-specular, which would lay the sky's reflection over the pane at full strength). The shelter glass (transit/shelter-view.js) is a pale blue-grey at 0.22 with a
// band of white frit dots (3.5 cm pitch) at 1.16-1.4 m, averaging out with distance instead of shimmering.
void OCClearGlass_float(float4 Face, float4 Light, float4 Tint, out float3 BaseColor, out float Metallic, out float Smoothness, out float Alpha,
    out float3 Emission, out float Occlusion)
{
    if (Light.w > 0.5)
    {
        float2 m = Face.xy;
        float band = step(1.16, m.y) * step(m.y, 1.4);
        float dots = step(length(frac(m / 0.035) - 0.5), 0.32);
        float fade = saturate(fwidth(m.x) / 0.035);
        float frit = band * lerp(dots, 0.32, fade);
        BaseColor = lerp(float3(0.6, 0.7, 0.72), 0.93, frit);
        Metallic = 0.0;
        Smoothness = 0.88;
        Alpha = lerp(0.22, 0.88, frit);
        Emission = 0.0;
        Occlusion = 1.0;
        return;
    }
    BaseColor = Tint.rgb;
    Metallic = Light.z;
    Smoothness = 0.92;
    Alpha = Tint.a;
    // By day the browser's panes read clear (its frames show no warm cast through the police station's glass): the day's
    // glow takes _OC_Tune4.x, the night's _OC_Tune2.x.
    Emission = float3(1.0, 0.6939, 0.3916) * OCGroup(Light.x) * Light.y * 1.7 * lerp(_OC_Tune4.x, _OC_Tune2.x, _OC_Light.x);
    // A site pane sees a building's inside, not the open sky Unity's probe reflects: by day the sky's reflection is cut to
    // the browser's clear view through the glass (_OC_Tune3.y).
    Occlusion = lerp(_OC_Tune3.y, 1.0, _OC_Light.x);
}

// ---- light pools (game/buildings/view.js poolMaterial; game/city/view.js street lamp pools) ---------------------------------
//   Face:  KitMesh face coordinates (u L, v H, L, H)
//   Light: light group + 1, the pool's share of it, street (1: a street lamp's pool), panel class (LookKit.PanelClass)
//   Tint:  linear light colour
// The soft disc a downlight throws on a floor, ceiling or wall: additive, unlit, a wide radial falloff (the browser's
// gradient stops) times the colour, the group's level, the share and the pool gain (_OC_Tune2.z; the browser's 0.9). A street lamp's pool is the browser's 32 x 32
// glow (alpha 1 - r, r 1 at the quad's edge) at the street pool level (_OC_Lamps.x; the browser's alpha, so at most 1). The
// browser adds it after tone mapping, to the display-encoded frame: display + colour x alpha. The look adds light before
// URP's tone mapping, so it adds what lifts a ground at the display level _OC_Tune3.w by colour x alpha on screen
// (OCStreetPool: the inverse of the tone curve), which keeps the browser's linear ramp to its bright centre instead of a
// plateau with wide, bright tails. Where the tier lights its lamps (MEDIUM, HIGH: one spot light per lamp within
// _OC_Lamps.y of the camera, fading over the radius' last fifth) the pool fades in as the spot fades out, so near lamps are
// not lit twice.
// The ACES fit (RRT and ODT, Hill) inverted per channel: the scene value whose display value (linear 0..1) is y.
float3 OCInverseAces(float3 y)
{
    y = clamp(y, 0.0, 0.985);
    float3 a = 1.0 - 0.983729 * y;
    float3 b = 0.0245786 - 0.432951 * y;
    float3 c = 0.000090537 + 0.238081 * y;
    return (-b + sqrt(b * b + 4.0 * a * c)) / (2.0 * a);
}

float3 OCDisplayToLinear(float3 d)
{
    d = saturate(d);
    return lerp(pow((d + 0.055) / 1.055, 2.4), d / 12.92, step(d, 0.04045));
}

// The light that lifts a ground at display level g by colour x alpha on screen (both display-encoded), in scene units
// before the tier's exposure (+0.8 EV: 1 / 1.741). The browser clips each channel of its sum at white; near white the
// inverse runs to scene values of 8 and more (red and green, while blue stays near 1), which URP's tone curve shows as a
// saturated yellow and its upscaler smears over the poles. So the clipped sum bends, from 0.25 below the display level
// _OC_Tune4.y, onto a line that reaches _OC_Tune4.y at white: every channel keeps its order (a cream centre, as the
// browser's clipped centre reads, never the grey ring a hard stop gives once red and green stop and blue catches up) and
// the scene value stays below 2.
float3 OCStreetPool(float alpha, float3 colour, float g)
{
    float cap = _OC_Tune4.y > 0.0 ? _OC_Tune4.y : 0.95;
    float knee = cap - 0.25;
    float3 sum = min(g + colour * alpha, 1.0);
    sum = min(sum, knee + (sum - knee) * (0.25 / (1.0 - knee)));
    float3 lo = OCInverseAces(OCDisplayToLinear(g.xxx));
    float3 hi = OCInverseAces(OCDisplayToLinear(sum));
    return max(hi - lo, 0.0) * 0.5743;
}
void OCPool_float(float4 Face, float4 Light, float4 Tint, float3 PosWS, out float3 BaseColor, out float Smoothness, out float3 Specular,
    out float Alpha, out float3 Emission)
{
    BaseColor = 0.0;
    Smoothness = 0.0;
    Specular = 0.0;
    Alpha = 1.0;
    if (Light.z > 1.5)
    {
        // A car's headlight pool (CityLight.UpdatePools; beams.js): the browser's 32 x 32 wedge, t 0 at the lamps to 1 out
        // ahead, narrow (a quarter of the width) and bright near the bumper, full width and faded out at the far end;
        // Light.y the opacity (0.36), Tint the colour as the browser's frame shows it.
        float u = Face.x / max(Face.z, 1e-4), t = saturate(Face.y / max(Face.w, 1e-4));
        float edge = saturate(1.0 - abs(u * 2.0 - 1.0) / (0.25 + 0.75 * t));
        float a = edge * (1.0 - t) * saturate(t * 9.0) * Light.y;
        Emission = OCStreetPool(min(a, 1.0), Tint.rgb, _OC_Tune3.w) * _OC_Tune.w;
        return;
    }
    if (Light.z > 0.5)
    {
        float glow = saturate(1.0 - length(Face.xy / max(Face.zw, 1e-4) - 0.5) * 2.0);
        float radius = _OC_Lamps.y;
        float far = radius > 0.0 ? saturate((length((PosWS - _WorldSpaceCameraPos).xz) - 0.8 * radius) / (0.2 * radius)) : 1.0;
        // The browser draws every lamp's pool and lights the nearest bulbs as well: inside the spot radius a share stays.
        // The share scales the browser's alpha (display), not the scene light: near white a scene share barely dims.
        Emission = OCStreetPool(min(glow * _OC_Lamps.x, 1.0) * lerp(_OC_Tune2.y, 1.0, far), _OC_LampTint.rgb, _OC_Tune3.w) * _OC_Tune.w;
        return;
    }
    float r = saturate(length(Face.xy / max(Face.zw, 1e-4) - 0.5) * 2.0) * 5.0;
    // stops at r = 0, 0.2, 0.4, 0.6, 0.8, 1: 1, 0.86, 0.6, 0.32, 0.11, 0
    float a = r < 1.0 ? lerp(1.0, 0.86, r) : r < 2.0 ? lerp(0.86, 0.6, r - 1.0) : r < 3.0 ? lerp(0.6, 0.32, r - 2.0)
        : r < 4.0 ? lerp(0.32, 0.11, r - 3.0) : lerp(0.11, 0.0, r - 4.0);
    // Light.w 2: a fuel canopy's pools (the browser's read far dimmer from above than its 0.9 pool gain gives); 1: a house
    // pool's water light, which the browser shows through its screen cage as a dim grey-blue, not a cyan lamp.
    float3 c = Tint.rgb * a * OCGroup(Light.x) * Light.y * _OC_Tune2.z;
    if (Light.w > 1.5) c *= _OC_Tune3.z;
    else if (Light.w > 0.5) c = lerp(dot(c, float3(0.2126, 0.7152, 0.0722)).xxx, c, 0.3) * _OC_Tune2.w;
    Emission = c;
}

// ---- street surfaces -------------------------------------------------------------------------------------------------------
//   Mat:  ground layer (0 asphalt, 1 sidewalk, 2 grass, 3 soil), tint share, seed, flat (1 top, 0 kerb face)
//   Tint: linear colour the tint share pulls toward
void OCGround_float(float4 Mat, float4 Tint, float3 PosWS, float3 NormalWS, float3 TangentWS,
    out float3 BaseColor, out float3 NormalTS, out float Smoothness, out float Occlusion)
{
    float3 P, Nw, Rw, Bw;
    OCFrame(PosWS, NormalWS, TangentWS, P, Nw, Rw, Bw);
    int layer = (int)(Mat.x + 0.5);
    float2 fm = float2(dot(P, Rw), dot(P, Bw));
    bool paved = layer <= 1;
    // The paving (asphalt and sidewalk) is the browser's: the block's plain colour at roughness 0.93 (city view.js 'city'
    // and 'asphalt' materials; the pavement decision of 2026-12-11). Grime (_OC_Tier.w, 0 on every tier for now) blends the
    // textured, worn paving back in, and with it the tint share of the way from the texture's mean to the block's colour.
    float grime = paved ? _OC_Tier.w : 1.0;
    float3 alb = lerp(_OC_GroundMean[layer].rgb, Tint.rgb, lerp(1.0, Mat.y, grime));
    float rough = 0.93;
    float3 nT = float3(0.0, 0.0, 1.0);
    if (grime > 0.0)
    {
        float2 uv = fm * _OC_GroundLayer[layer].x + Mat.z * float2(0.37, 0.61);
        float3 tex = SAMPLE_TEXTURE2D_ARRAY(_OC_GroundAlbedo, sampler_OC_GroundAlbedo, uv, layer).rgb;
        float3 talb = lerp(tex, tex / max(_OC_GroundMean[layer].rgb, 0.02) * Tint.rgb, Mat.y);
        float4 t = SAMPLE_TEXTURE2D_ARRAY(_OC_GroundNormal, sampler_OC_GroundNormal, uv, layer);
        // Dry asphalt is matt (the browser's roughness 0.93): the texture's rougher spots stay, its glossy ones are floored.
        float trough = layer == 0 ? max(t.z, 0.82) : t.z;
        float3 tn = normalize(float3((t.xy * 2.0 - 1.0) * _OC_GroundLayer[layer].y * _OC_Tier.y, 1.0));
        // Large-scale variation so a street never reads as one tiled sheet: worn and patched stretches, stains.
        float macro = OCNoise(fm * 0.05 + Mat.z) * 0.6 + OCNoise(fm * 0.21 + 7.0) * 0.4;
        talb *= 0.86 + 0.28 * macro;
        alb = lerp(alb, talb, grime);
        rough = lerp(rough, trough, grime);
        nT = normalize(lerp(nT, tn, grime));
    }
    float ao = 1.0;
    // The browser's wet layer darkens every surface by the same 0.34 (three-wet.js); porous grass and soil a little less.
    OCWet(Mat.w, paved ? 0.75 : 0.55, fm, alb, rough, nT, ao);
    BaseColor = saturate(alb);
    NormalTS = nT;
    Smoothness = 1.0 - rough;
    Occlusion = ao;
}

// ---- painted and plain parts: details, lit panels, doors, sign panels, street furniture --------------------------------
//   Mat:   roughness, metalness, glow share, glow gain
//   Light: light group + 1 (0 none), indoor fill (the share of the albedo a lit room's group adds after dark), lit panel class
//          (0 plain, 1 water: a pool under its screen cage, 2 canopy: a forecourt canopy's fascia and downlights), unused
//   Tint:  linear colour
// A part with a group glows by its group's level x share x gain (the browser's lit panels: 2.4); one without glows after
// dark only (lamp lenses, signal lamps). A detail inside a lit room takes the browser's indoor fill: albedo x the room's
// level x darkness x 0.42 (view.js indoorMaterial), so a lit shop seen through its glass shows its stock.
void OCPainted_float(float4 Mat, float4 Light, float4 Tint, float3 PosWS, float3 NormalWS,
    out float3 BaseColor, out float Metallic, out float Smoothness, out float3 Emission)
{
    float3 P = OC_WORLD(PosWS);
    float macro = OCNoise(P.xz * 0.37 + P.y * 0.21);
    float3 alb = Tint.rgb * (0.94 + 0.12 * macro);
    float rough = Mat.x;
    float3 nT = float3(0.0, 0.0, 1.0);
    float ao = 1.0;
    float flat = saturate(NormalWS.y * 2.0 - 1.0);
    OCWet(flat, 0.3, P.xz, alb, rough, nT, ao);
    BaseColor = saturate(alb);
    Metallic = Mat.y;
    Smoothness = 1.0 - rough;
    float level = OCGroup(Light.x);
    float glow = Light.x > 0.5 ? level : _OC_Light.x;
    float3 panel = Tint.rgb * Mat.z * Mat.w * glow * (Light.x > 0.5 ? _OC_Tune.z : 1.0);
    // Water reads through the browser's screen cage and its sheen as a pale, dim blue-grey, not a cyan lamp; a canopy's
    // fascia and downlights at the browser's level as its wide frame shows them.
    if (Light.z > 0.5 && Light.z < 1.5) panel = lerp(dot(panel, float3(0.2126, 0.7152, 0.0722)).xxx, panel, 0.3) * _OC_Tune2.w;
    else if (Light.z > 1.5) panel *= _OC_Tune3.x;
    Emission = panel + Tint.rgb * level * _OC_Light.x * Light.y;
}

// ---- sign faces (the browser's sign atlas, buildings/signs.js; painted by tools/look/build_signs.py) --------------------
//   Face: KitMesh face coordinates (u L, v H, L, H)
//   Rect: the face's atlas rectangle u0, v0, u1, v1 (v up)
//   Glow: light group + 1 (0: never glows), glow gain, atlas (0 the sign atlas, 1 the bus stop pane atlas), unused
// As the browser's sign material (view.js levelMaterial fromMap): roughness 0.55; a sign glows by its group's level in the
// map's colour, fully in the lettering (alpha 1) and at 0.45 in the panel (alpha 0.5), scaled by the colour's brightness
// (smoothstep 0.04-0.35 of its largest channel) so dark lettering stays dark. A bus stop pane (shelter-view.js) is its
// drawing at 0.92, lit by its group (the map and adverts back-lit, the timetable by the pole's lamp; flags never).
void OCSign_float(float4 Face, float4 Rect, float4 Glow, float3 PosWS, float3 NormalWS,
    out float3 BaseColor, out float Metallic, out float Smoothness, out float3 Emission)
{
    float2 f = saturate(Face.xy / max(Face.zw, 1e-4));
    float2 uv = lerp(Rect.xy, Rect.zw, f);
    bool pane = Glow.z > 0.5;
    float4 a = pane ? float4(SAMPLE_TEXTURE2D(_OC_PaneAtlas, sampler_OC_PaneAtlas, uv).rgb, 1.0) : SAMPLE_TEXTURE2D(_OC_SignAtlas, sampler_OC_SignAtlas, uv);
    float3 alb = pane ? a.rgb * 0.92 : a.rgb;
    float rough = 0.55;
    float3 nT = float3(0.0, 0.0, 1.0);
    float ao = 1.0;
    float3 P = OC_WORLD(PosWS);
    OCWet(saturate(NormalWS.y * 2.0 - 1.0), 0.2, P.xz, alb, rough, nT, ao);
    BaseColor = saturate(alb);
    Metallic = 0.0;
    Smoothness = 1.0 - rough;
    float3 glow = pane ? a.rgb : a.rgb * lerp(0.45, 1.0, saturate(a.a * 2.0 - 1.0)) * smoothstep(0.04, 0.35, max(max(a.r, a.g), a.b));
    Emission = glow * OCGroup(Glow.x) * Glow.y;
}

// ---- street trees (the browser's EZ-Tree oak and conifer, street-trees.js) -------------------------------------------------
//   Face: u, v (Unity orientation), texture slice (0 bark, 1 oak leaves, 2 conifer leaves), unused
//   Shade (leaves): red = crown occlusion (the inside of the crown is darker)
//   Tint (leaves): the tree's leaf tint, linear (the browser's per-instance colour)
float3 OCTreeNormal(float2 uv, float slice, float strength)
{
    float2 t = SAMPLE_TEXTURE2D_ARRAY(_OC_TreeNormal, sampler_OC_TreeNormal, uv, slice).xy * 2.0 - 1.0;
    return normalize(float3(t * strength * _OC_Tier.y, 1.0));
}

void OCTreeBark_float(float4 Face, out float3 BaseColor, out float3 NormalTS, out float Smoothness, out float Occlusion)
{
    BaseColor = SAMPLE_TEXTURE2D_ARRAY(_OC_TreeAlbedo, sampler_OC_TreeAlbedo, Face.xy, Face.z).rgb;
    NormalTS = OCTreeNormal(Face.xy, Face.z, 0.8);
    Smoothness = 0.09;
    Occlusion = 1.0;
}

void OCTreeLeaves_float(float4 Face, float4 Shade, float4 Tint, out float3 BaseColor, out float3 NormalTS, out float Smoothness,
    out float Occlusion, out float3 Emission, out float Alpha, out float AlphaClipThreshold)
{
    float4 a = SAMPLE_TEXTURE2D_ARRAY(_OC_TreeAlbedo, sampler_OC_TreeAlbedo, Face.xy, Face.z);
    float3 alb = a.rgb * Tint.rgb;
    BaseColor = alb;
    NormalTS = OCTreeNormal(Face.xy, Face.z, 0.55);
    Smoothness = 0.16;
    Occlusion = Shade.r;
    // Night: a small lift so a crown reads dark green, not a black cut-out (the browser's NIGHT_LIFT 0.16).
    Emission = alb * _OC_Light.x * 0.16;
    Alpha = a.a;
    AlphaClipThreshold = 0.5;
}

// ---- road markings (URP decal on LOW and up) -------------------------------------------------------------------------
//   Paint is never fresh: worn through in patches along the wheel paths, dirtier at the edges.
void OCMarking_float(float3 PosWS, float4 Tint, out float3 BaseColor, out float Alpha)
{
    float3 P = OC_WORLD(PosWS);
    float wear = smoothstep(0.5, 0.85, OCNoise(P.xz * 1.9) * 0.65 + OCNoise(P.xz * 7.3) * 0.35);
    BaseColor = Tint.rgb * (0.85 + 0.15 * OCNoise(P.xz * 3.1));
    Alpha = Tint.a * (1.0 - 0.55 * wear);
}

// ---- clouds (the sky kit's one cloud layer, GameSystems extensions/sky/three-dome.js) ------------------------------------
//   A dome round the camera (OpenCity.Look.CloudLayer) under the skybox's colours: the layer's density and colour by view
//   direction, as the browser's dome draws it over its gradient. Emission only, alpha blended. The fog Unity mixes into a
//   transparent surface is taken back out, so the far dome shows the browser's cloud colour (its own haze at the horizon).
float OCSkyHash2(float2 p)
{
    p = frac(p * float2(0.1031, 0.1030));
    p += dot(p, p.yx + 33.33);
    return frac((p.x + p.y) * p.x);
}

float OCSkyNoise(float2 p)
{
    float2 i = floor(p), f = frac(p);
    f = f * f * (3.0 - 2.0 * f);
    return lerp(lerp(OCSkyHash2(i), OCSkyHash2(i + float2(1, 0)), f.x), lerp(OCSkyHash2(i + float2(0, 1)), OCSkyHash2(i + float2(1, 1)), f.x), f.y);
}

float OCSkyFbm(float2 p, float octaves)
{
    float s = 0.0, a = 0.5;
    [unroll] for (int i = 0; i < 4; i++)
    {
        if (i < octaves) s += a * OCSkyNoise(p);
        p = p * 2.03 + float2(17.1, 9.7);
        a *= 0.5;
    }
    return s / (1.0 - pow(0.5, max(octaves, 1.0)));
}

void OCClouds_float(float3 PosWS, out float3 BaseColor, out float Smoothness, out float3 Specular, out float Alpha, out float3 Emission)
{
    BaseColor = 0.0; Smoothness = 0.0; Specular = 0.0; Emission = 0.0; Alpha = 0.0;
    float octaves = _OC_Clouds.w;
    // The view direction in the browser frame (x mirrored), so the layer drifts the browser's way.
    float3 d = normalize(PosWS - _WorldSpaceCameraPos) * OC_MIRROR;
    float e = asin(clamp(d.y, -1.0, 1.0));
    if (octaves < 0.5)
    {
        // MINIMAL draws no cloud noise: after dark the dome is only the browser's haze, a band in the haze colour at the
        // horizon fading out by _OC_CloudShade.w (rad) above it, so the night sky overhead is the skybox's own dark blue (the
        // browser's MINIMAL sky), not the fog colour a dark deck clamps to. CloudLayer draws nothing by day.
        float3 deck = _OC_CloudHorizon.rgb;
        float band = 1.0 - smoothstep(0.0, max(_OC_CloudShade.w, 1e-3), e);
#if !defined(SHADERGRAPH_PREVIEW) && (defined(FOG_LINEAR) || defined(FOG_EXP) || defined(FOG_EXP2))
        float fogFlat = ComputeFogIntensity(ComputeFogFactor(TransformWorldToHClip(PosWS).z));
        deck = max((deck - unity_FogColor.rgb * (1.0 - fogFlat)) / max(fogFlat, 0.02), 0.0);
#endif
        Emission = deck;
        Alpha = saturate(_OC_Clouds.x) * band;
        return;
    }
    float cover = _OC_Clouds.x, sunVisible = _OC_Clouds.z;
    float above = smoothstep(-0.02, 0.06, e);
    float3 sunDir = _OC_CloudSun.xyz * OC_MIRROR;
    float cosSun = dot(d, sunDir);
    // One layer at a fixed height: the ray meets it at d.xz / d.y (flattened towards the horizon so it never runs away).
    float2 uv = d.xz / (max(d.y, -0.1) + 0.12) * 3.0 + _OC_CloudWind.xy * _OC_Clouds.y;
    float n = OCSkyFbm(uv, octaves);
    // Cover 0: a few wisps; 1: a closed deck. The density ramps over a band so the edges stay soft.
    float threshold = lerp(0.70, 0.22, cover);
    float density = smoothstep(threshold, threshold + 0.22, n) * above;
    density *= 1.0 - smoothstep(0.0, 0.06, -e);
    // Lit from the sun's side, a silver edge towards it, darker cores where it is thick; haze takes it at the horizon.
    float lit = 0.55 + 0.45 * saturate(0.5 + 0.5 * cosSun);
    float thick = smoothstep(threshold, threshold + 0.5, n);
    float3 cloud = lerp(_OC_CloudLit.rgb * lit, _OC_CloudShade.rgb, thick * (0.4 + 0.5 * cover));
    cloud += _OC_CloudSunColour.rgb * sunVisible * pow(max(cosSun, 0.0), 12.0) * 0.6 * (1.0 - thick);
    cloud = lerp(cloud, _OC_CloudHorizon.rgb, 1.0 - smoothstep(0.0, 0.25, e));
#if !defined(SHADERGRAPH_PREVIEW) && (defined(FOG_LINEAR) || defined(FOG_EXP) || defined(FOG_EXP2))
    // URP mixes the fog colour in after this (MixFog): undo it, so the result on screen is the cloud colour.
    float fog = ComputeFogIntensity(ComputeFogFactor(TransformWorldToHClip(PosWS).z));
    cloud = max((cloud - unity_FogColor.rgb * (1.0 - fog)) / max(fog, 0.02), 0.0);
#endif
    Emission = cloud;
    // After dark the browser's fog closes the gaps between the clouds at the horizon (its dome sits in the fog; URP fogs no
    // skybox): the gaps take the haze up to _OC_Tune4.z rad, so no bright blue band of night sky shows over the far field.
    float hazeBand = _OC_Tune4.z > 0.0 ? (1.0 - smoothstep(0.0, _OC_Tune4.z, e)) * _OC_Light.x : 0.0;
    Alpha = max(density, hazeBand * (1.0 - smoothstep(0.0, 0.06, -e)));
}

// ---- far field (GameSystems extensions/far-field runtime.js: the browser's horizon past the imported tiles) ------------------
//   OpenCity.Look.FarField builds the meshes from far-field.stub (tools/look/far-field.mjs): merged masses (SG_FarMass), the
//   land ring (SG_FarLand), the sea and the bay (SG_Water) and the night street lights (SG_FarLights). Unity's exponential fog
//   at 1 / the tier's aerial length is the haze, as for the near city.

// A far mass (a box, a pitched roof or a tree clump): the browser's facade shader without parallax rooms (the wall and roof
// layers, the window grid, lit rooms after dark); a mass without facade numbers (tree clumps, ground slabs) is its colour.
//   Face: u, v (metres along the face from its left edge, and up from the mass's foot), kind (0 wall, 1 flat top, 2 tree
//         clump, 3 pitched roof slope), the mass's height
//   Grid: bay, storey, ground floor height, scheme (facades SCHEMES: 1 punched, 2 ribbon, 3 curtain, 4 industrial, 5 pane;
//         others none)
//   Win:  window width, sill, head, lit share
//   Info: facade layer of the face (-1 none: Tint is the colour as it is), seed, unused, unused
//   Tint: linear colour (the mass's)
void OCFarMass_float(float4 Face, float4 Grid, float4 Win, float4 Info, float4 Tint,
    out float3 BaseColor, out float Smoothness, out float3 Emission)
{
    float kind = Face.z;
    int layer = (int)floor(Info.x + 0.5);
    float3 alb = Tint.rgb;
    if (layer >= 0 && layer < 8) alb = lerp(_OC_Mean[layer].rgb, Tint.rgb, _OC_Layer[layer].y);
    Smoothness = 0.1;
    Emission = 0.0;
    float scheme = Grid.w;
    if (kind < 0.5 && scheme > 0.5 && scheme < 5.5 && Grid.x > 0.1 && Grid.y > 0.1)
    {
        float bay = Grid.x, storey = Grid.y, ground = Grid.z;
        float up = Face.y - ground;
        float floors = floor((Face.w - ground - 0.4) / storey);
        float2 cell = float2(Face.x / bay, up / storey);
        float2 fw = max(fwidth(cell), 1e-4);
        float2 lo, hi;
        if ((scheme > 2.5 && scheme < 3.5) || scheme > 4.5) { lo = float2(0.04, 0.05); hi = float2(0.96, 0.95); }
        else if (scheme > 1.5 && scheme < 2.5) { lo = float2(0.0, Win.y / storey); hi = float2(1.0, Win.z / storey); }
        else { float halfWidth = saturate(Win.x / bay) * 0.5; lo = float2(0.5 - halfWidth, Win.y / storey); hi = float2(0.5 + halfWidth, Win.z / storey); }
        float within = step(0.0, up) * step(cell.y, floors);
        float window = OCBox(frac(cell), lo, hi, fw * 1.5);
        float mean = saturate(hi.x - lo.x) * saturate(hi.y - lo.y);
        // Under about a pixel a window cell is its mean coverage (no shimmering grid a kilometre out).
        float fine = 1.0 - smoothstep(0.35, 0.9, max(fw.x, fw.y));
        window = lerp(mean, window, fine) * within;
        float seed = Info.y;
        float on = step(OCHash(float3(floor(cell), seed * 97.0 + 3.1)), Win.w);
        float litShare = lerp(Win.w, on, fine);
        alb = lerp(alb, float3(0.045, 0.055, 0.066), window);
        Smoothness = lerp(Smoothness, 0.82, window);
        float3 lamp = lerp(float3(1.0, 0.74, 0.44), float3(0.95, 0.9, 0.8), step(0.7, frac(seed * 13.7)));
        Emission = lamp * window * litShare * _OC_Light.x * _OC_FarTune.x;
    }
    BaseColor = alb;
}

// The land ring and the ground between the imported tiles and the ring (runtime.js landMaterial): vertex colours with a
// patchwork of fields and lots (~150 m) and a speckle of trees and roofs (~12 m), each fading to its mean once it is under
// a pixel. Info.x 1: the sea painted into the land (MINIMAL draws no sea mesh): a flat shaded plane of the shelf's colour.
void OCFarLand_float(float4 Info, float4 Tint, float3 PosWS, out float3 BaseColor, out float Smoothness)
{
    Smoothness = 0.0;
    if (Info.x > 0.5)
    {
        BaseColor = float3(0.03, 0.085, 0.11);
        Smoothness = 0.55;
        return;
    }
    float2 p = OC_WORLD(PosWS).xz;
    float px = length(fwidth(p));
    float patchwork = OCSkyNoise(floor(p / 140.0) * 1.7 + 0.5);
    float speckle = OCSkyNoise(p / 11.0) * 0.6 + OCSkyNoise(p / 4.3) * 0.4;
    float fade1 = 1.0 - smoothstep(40.0, 160.0, px);
    float fade2 = 1.0 - smoothstep(2.0, 9.0, px);
    BaseColor = Tint.rgb * (1.0 + (patchwork - 0.5) * 0.32 * fade1 + (speckle - 0.5) * 0.5 * fade2);
}

// The sea and the bay (the water kit's open sea, runtime.js farSeaColour): the body's scattered light (shallow over the shelf
// and the bay's bed, deep 1.5 km out), the sky mirrored by Schlick Fresnel at the waves' tilt, the sun's glint. Emission
// only (the specular workflow, black base, no specular); Unity's fog hazes it like the land.
//   Info: x depth (m) under the bay's surface, < 0 on the open sea; yzw unused
// Model (_OC_Sea.y): 2 waves (a swell texture varies the tilt), 1 calm (an even tilt), 0 flat (MINIMAL: a lit flat colour).
void OCWater_float(float4 Info, float3 PosWS, out float3 BaseColor, out float Smoothness, out float3 Specular, out float3 Emission)
{
    float3 W = OC_WORLD(PosWS);
    float2 past2 = max(_OC_SeaRect.xy - W.xz, W.xz - _OC_SeaRect.zw);
    float past = max(past2.x, past2.y);
    float share = _OC_Sea.x * (1.0 - smoothstep(0.0, 1500.0, past));
    // The bay: the water kit's shallows over its bed (exp(-depth x 0.28)), never under the shelf's own share.
    if (Info.x >= 0.0) share = max(share, exp(-Info.x * 0.28));
    float3 body = lerp(_OC_SeaDeep.rgb, _OC_SeaShallow.rgb, share);
    BaseColor = 0.0;
    Smoothness = 0.0;
    Specular = 0.0;
    Emission = 0.0;
    if (_OC_Sea.y < 0.5)
    {
        BaseColor = lerp(float3(0.03, 0.085, 0.11), body, 0.5);
        Smoothness = 0.6;
        Specular = 0.02;
        return;
    }
    float3 C = OC_WORLD(_WorldSpaceCameraPos);
    float d = length(C.xz - W.xz);
    float slope = 0.1 * smoothstep(80.0, 400.0, d);
    if (_OC_Sea.y > 1.5)
    {
        // Swells and calm patches in cells that grow with the distance (two octaves blended by log2 of it).
        float lod = log2(max(d, 50.0) / 50.0);
        float2 p = W.xz / (6.0 * exp2(floor(lod)));
        slope *= 0.55 + 0.9 * lerp(OCSkyNoise(p), OCSkyNoise(p * 0.5), frac(lod));
    }
    float3 V = normalize(C - W);
    float cosV = saturate(V.y + slope);
    float F = 0.02 + 0.98 * pow(1.0 - cosV, 5.0);
    float3 R = normalize(float3(-V.x, abs(V.y) + 2.0 * slope, -V.z));
    float3 sky = lerp(_OC_SeaHorizon.rgb, _OC_SeaSky.rgb, smoothstep(0.0, 0.55, R.y));
    float3 sunDir = _OC_SeaSun.xyz * OC_MIRROR;
    float s = max(dot(R, sunDir), 0.0);
    float light = (0.55 + 0.45 * max(sunDir.y, 0.0))
        * lerp(max(dot(_OC_SeaSky.rgb, float3(0.2126, 0.7152, 0.0722)) * 1.4, 0.06), 1.0, saturate(_OC_Sea.z));
    float3 glint = _OC_SeaSunColour.rgb * (pow(s, 900.0) * 9.0 + pow(s, 90.0) * 0.18);
    // The browser mixes the two after its tone mapping, in the output colour space: mixed linearly, the bright sky swamps
    // the dark body at grazing angles and the sea turns grey. Mixing in a gamma space keeps the body's share as it reads.
    float3 a = pow(max(body * 0.8 * light, 0.0), 1.0 / 2.2), b = pow(max(sky + glint, 0.0), 1.0 / 2.2);
    Emission = pow(lerp(a, b, F), 2.2) * _OC_FarTune.z;
}

// The night street lights (runtime.js lightMaterial): camera-facing quads a few pixels across, a quad's four corners all on
// its light; the vertex stage spreads them by the sprite's size in pixels (1.25 .. 4, aviation lights 2.2 .. 4.5).
//   PosWS: the light (every corner carries it); Corner: xy the corner (-1 .. 1), z tone (0 sodium, 1 warm LED, 2 neutral
//   LED, 3 aviation), w unused
float OCFarLightPixels(float depth, float beacon)
{
    float size = _OC_Far.z * 1.8 / depth;
    return clamp(size * lerp(1.0, 1.6, beacon), lerp(1.25, 2.2, beacon), lerp(4.0, 4.5, beacon));
}

void OCFarLightVertex_float(float3 PosWS, float4 Corner, out float3 Position)
{
    float3 v = TransformWorldToView(PosWS);
    float depth = max(-v.z, 1.0);
    float beacon = step(2.5, Corner.z);
    float metresPerPixel = 2.0 * depth / max(_ScreenParams.y * abs(UNITY_MATRIX_P[1][1]), 1.0);
    // By day the quads collapse to their light (nothing rasterised).
    float size = _OC_Far.x > 0.02 ? OCFarLightPixels(depth, beacon) : 0.0;
    v.xy += Corner.xy * 0.5 * size * metresPerPixel;
    Position = TransformWorldToObject(mul(UNITY_MATRIX_I_V, float4(v, 1.0)).xyz);
}

// The glow: dark x flash x exp(-depth / reach) x a small sprite's share, saturating softly (1 - exp) so a dense street
// reads as a warm line; added (additive blending) after taking back the fog Unity mixes in (the browser's lights take none).
//   Corner: as above; Centre: xyz the light (object space, the same on all four corners), w unused
void OCFarLight_float(float4 Corner, float4 Centre, out float3 BaseColor, out float Smoothness, out float3 Specular, out float Alpha,
    out float3 Emission)
{
    BaseColor = 0.0; Smoothness = 0.0; Specular = 0.0; Alpha = 1.0;
    float3 c = TransformObjectToWorld(Centre.xyz);
    float depth = max(-TransformWorldToView(c).z, 1.0);
    float tone = Corner.z;
    float beacon = step(2.5, tone);
    float size = _OC_Far.z * 1.8 / depth;
    float reach = _OC_Far.w * lerp(1.0, 2.0, beacon);
    float3 b = OC_WORLD(c);
    // Aviation lights: about 20 a minute (on 0.9 s, dark 2.1 s), in step across a 2 km district, each on its own beat.
    float phase = frac(sin(dot(floor(b.xz / 2000.0), float2(12.9898, 78.233))) * 43758.5453);
    float beat = frac(_OC_Far.y / 3.0 + phase);
    float flash = lerp(1.0, smoothstep(0.0, 0.05, beat) * (1.0 - smoothstep(0.25, 0.32, beat)), beacon);
    float glow = _OC_Far.x * flash * exp(-depth / reach) * min(1.0, size * size / 2.25 + beacon);
    float3 lamp = tone < 0.5 ? float3(1.0, 0.52, 0.16) : tone < 1.5 ? float3(1.0, 0.78, 0.5) : tone < 2.5 ? float3(0.95, 0.88, 0.74)
        : float3(1.0, 0.06, 0.03);
    float a = exp(-dot(Corner.xy, Corner.xy) * 3.2);
    float3 add = lamp * (1.0 - exp(-a * glow * 2.4)) * _OC_FarTune.y;
#if !defined(SHADERGRAPH_PREVIEW) && (defined(FOG_LINEAR) || defined(FOG_EXP) || defined(FOG_EXP2))
    float fog = ComputeFogIntensity(ComputeFogFactor(TransformWorldToHClip(c).z));
    add = (add - unity_FogColor.rgb * (1.0 - fog)) / max(fog, 0.02);
#endif
    Emission = add;
}

// ---- traffic cars and signal faces (lane U6; OpenCity.Traffic) ----------------------------------------------------------------------
//   Part: vertex colour red = part id x 25 / 255 (0 paint, 1 trim and wheels, 2 glass, 3 head lamp, 4 tail lamp, 5 red / 6 amber / 7 green
//         signal lamp, 8 signal housing)
// One material for every car and every signal face, so the GPU Resident Drawer batches them whatever their paint. What differs per
// renderer is the Renderer Shader User Value (Renderer.SetShaderUserValue, Unity 6.3), a uint:
//   bits 0-2  paint, one of the browser catalogue's 8 (src/game/vehicles/catalog.js PAINT)       (cars)
//   bits 3-6  shade, 0..15: the paint's lightness varies +-4% round its catalogue colour          (cars)
//   bit 7     brake lamps lit                                                                    (cars)
//   bits 0-2  red, amber, green lamp lit                                                         (signal faces)
// Lamps: head and tail lamps glow after dark (_OC_Light.x), tail lamps harder when braking; a lit signal lamp glows day and night.
static const float3 OC_CAR_PAINT[8] = { float3(57.0, 108.0, 107.0), float3(161.0, 73.0, 61.0), float3(45.0, 70.0, 100.0), float3(176.0, 139.0, 69.0),
    float3(210.0, 206.0, 192.0), float3(64.0, 86.0, 67.0), float3(81.0, 72.0, 88.0), float3(53.0, 58.0, 64.0) };

// Glass and lamp lenses are near-mirror (the browser's reflection of the sun there is a few pixels). GGX at roughness 0.06 puts
// a sun specular peak of tens of thousands on a few pixels, and the bloom pass (worst with Dual on LOW) spreads it into a white blob over
// the junction by day. A roughness floor of 0.3 caps the peak (about 100x lower) and keeps a visible glint.
static const float OC_CAR_GLINT_SMOOTHNESS = 0.7;

void OCCar_float(float4 Part, out float3 BaseColor, out float Metallic, out float Smoothness, out float3 Emission)
{
    uint data = unity_RendererUserValue;
    int part = (int)round(Part.r * 255.0 / 25.0);
    float night = saturate((_OC_Light.x - 0.3) * 3.0);
    BaseColor = float3(0.5, 0.5, 0.5);
    Metallic = 0.0;
    Smoothness = 0.5;
    Emission = float3(0.0, 0.0, 0.0);
    if (part == 0)
    {
        float shade = 0.96 + 0.0053 * (float)((data >> 3) & 15u);
        BaseColor = saturate(pow(OC_CAR_PAINT[data & 7u] / 255.0, 2.2) * shade);
        Metallic = 0.4;
        Smoothness = 0.8;
    }
    else if (part == 1) { BaseColor = float3(0.012, 0.013, 0.015); Smoothness = 0.35; }
    else if (part == 2) { BaseColor = float3(0.018, 0.026, 0.034); Metallic = 0.1; Smoothness = OC_CAR_GLINT_SMOOTHNESS; }
    else if (part == 3) { BaseColor = float3(0.5, 0.5, 0.48); Smoothness = OC_CAR_GLINT_SMOOTHNESS; Emission = float3(1.0, 0.9, 0.7) * 2.6 * night; }
    else if (part == 4)
    {
        BaseColor = float3(0.3, 0.015, 0.015);
        Smoothness = OC_CAR_GLINT_SMOOTHNESS;
        Emission = float3(1.0, 0.04, 0.03) * (0.7 * night + (((data >> 7) & 1u) != 0u ? 3.0 : 0.0));
    }
    else if (part == 8) { BaseColor = float3(0.012, 0.014, 0.014); Smoothness = 0.45; }
    else
    {
        // signal lamps: 5 red, 6 amber, 7 green; bit (part - 5) says it is lit
        bool lit = ((data >> (uint)(part - 5)) & 1u) != 0u;
        float3 hue = part == 5 ? float3(1.0, 0.05, 0.04) : part == 6 ? float3(1.0, 0.55, 0.04) : float3(0.04, 1.0, 0.3);
        BaseColor = hue * (lit ? 0.1 : 0.035);
        Smoothness = 0.9;
        Emission = lit ? hue * 4.0 : float3(0.0, 0.0, 0.0);
    }
}

#endif
