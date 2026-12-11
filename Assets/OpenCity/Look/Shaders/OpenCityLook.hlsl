// OpenCity look: the Custom Function bodies of the look Shader Graphs (SG_FacadeWall, SG_FacadeGlass, SG_ClearGlass,
// SG_Ground, SG_Painted, SG_Sign, SG_Pool, SG_RoadMarking, SG_TreeBark, SG_TreeLeaves). A port of the browser facades shader (GameSystems extensions/facades, the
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
//   _OC_Tier       parallax rooms (0/1), normal-map strength, weathering, unused
//   _OC_Wet        wetness 0..1, puddle share 0..1, unused, unused
//   _OC_Origin     the floating origin (Unity frame, metres; xyz added to engine positions), 0 without one
//   _OC_SkyZenith / _OC_SkyHorizon / _OC_SkyGround   linear sky colours for the glass skyline band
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
float4 _OC_Origin;
float4 _OC_SkyZenith;
float4 _OC_SkyHorizon;
float4 _OC_SkyGround;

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
// glow. The browser blends the whole lit colour by the opacity, so the glow is scaled by it here too (URP keeps emission
// and the reflection out of the alpha blend). The shelter glass (transit/shelter-view.js) is a pale blue-grey at 0.22 with a
// band of white frit dots (3.5 cm pitch) at 1.16-1.4 m, averaging out with distance instead of shimmering.
void OCClearGlass_float(float4 Face, float4 Light, float4 Tint, out float3 BaseColor, out float Metallic, out float Smoothness, out float Alpha,
    out float3 Emission)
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
        return;
    }
    BaseColor = Tint.rgb;
    Metallic = Light.z;
    Smoothness = 0.92;
    Alpha = Tint.a;
    Emission = float3(1.0, 0.6939, 0.3916) * OCGroup(Light.x) * Light.y * 1.7 * Alpha;
}

// ---- light pools (game/buildings/view.js poolMaterial) -----------------------------------------------------------------
//   Face:  KitMesh face coordinates (u L, v H, L, H)
//   Light: light group + 1, the pool's share of it, unused, unused
//   Tint:  linear light colour
// The soft disc a downlight throws on a floor, ceiling or wall: additive, unlit, a wide radial falloff (the browser's
// gradient stops) times the colour, the group's level, the share and 0.9.
void OCPool_float(float4 Face, float4 Light, float4 Tint, out float3 BaseColor, out float Smoothness, out float3 Specular, out float Alpha,
    out float3 Emission)
{
    float r = saturate(length(Face.xy / max(Face.zw, 1e-4) - 0.5) * 2.0) * 5.0;
    // stops at r = 0, 0.2, 0.4, 0.6, 0.8, 1: 1, 0.86, 0.6, 0.32, 0.11, 0
    float a = r < 1.0 ? lerp(1.0, 0.86, r) : r < 2.0 ? lerp(0.86, 0.6, r - 1.0) : r < 3.0 ? lerp(0.6, 0.32, r - 2.0)
        : r < 4.0 ? lerp(0.32, 0.11, r - 3.0) : lerp(0.11, 0.0, r - 4.0);
    BaseColor = 0.0;
    Smoothness = 0.0;
    Specular = 0.0;
    Alpha = 1.0;
    Emission = Tint.rgb * a * OCGroup(Light.x) * Light.y * 0.9;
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
    float2 uv = fm * _OC_GroundLayer[layer].x + Mat.z * float2(0.37, 0.61);
    float3 tex = SAMPLE_TEXTURE2D_ARRAY(_OC_GroundAlbedo, sampler_OC_GroundAlbedo, uv, layer).rgb;
    float3 alb = lerp(tex, tex / max(_OC_GroundMean[layer].rgb, 0.02) * Tint.rgb, Mat.y);
    float4 t = SAMPLE_TEXTURE2D_ARRAY(_OC_GroundNormal, sampler_OC_GroundNormal, uv, layer);
    // Dry asphalt is matt (the browser's roughness 0.93): the texture's rougher spots stay, its glossy ones are floored.
    float rough = layer == 0 ? max(t.z, 0.82) : t.z;
    float3 nT = normalize(float3((t.xy * 2.0 - 1.0) * _OC_GroundLayer[layer].y * _OC_Tier.y, 1.0));
    // Large-scale variation so a street never reads as one tiled sheet: worn and patched stretches, stains.
    float macro = OCNoise(fm * 0.05 + Mat.z) * 0.6 + OCNoise(fm * 0.21 + 7.0) * 0.4;
    alb *= 0.86 + 0.28 * macro;
    float ao = 1.0;
    OCWet(Mat.w, layer == 0 ? 0.75 : 0.55, fm, alb, rough, nT, ao);
    BaseColor = saturate(alb);
    NormalTS = nT;
    Smoothness = 1.0 - rough;
    Occlusion = ao;
}

// ---- painted and plain parts: details, lit panels, doors, sign panels, street furniture --------------------------------
//   Mat:   roughness, metalness, glow share, glow gain
//   Light: light group + 1 (0 none), indoor fill (the share of the albedo a lit room's group adds after dark), unused, unused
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
    Emission = Tint.rgb * Mat.z * Mat.w * glow + Tint.rgb * level * _OC_Light.x * Light.y;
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

// Far crowd figures (OpenCity.Crowd.CrowdFar, lane U7b): walk-cycle poses of the crowd body baked to meshes, one draw per pose
// and part (skin, hair, top, bottom, shoes) of up to 256 instanced figures. _OC_CrowdTint[i] (set per draw) is instance i's
// linear colour of that part (rgb) and its smoothness (a).
float4 _OC_CrowdTint[256];
void OCCrowdFigure_float(float4 Face, out float3 BaseColor, out float Smoothness)
{
#if UNITY_ANY_INSTANCING_ENABLED
    uint i = min(unity_InstanceID, 255u);
#else
    uint i = 0u;
#endif
    float4 t = _OC_CrowdTint[i];
    BaseColor = t.rgb;
    Smoothness = t.a;
}

#endif
