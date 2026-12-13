#ifndef OPENCITY_CARPAINT_INCLUDED
#define OPENCITY_CARPAINT_INCLUDED

// Car body paint (SG_CarPaint, lane U5 polish 2): URP Lit's base colour, metallic, smoothness and tiled normal map (what the
// GLB importer's Lit materials draw, so a clean car looks the same), plus the browser's crash marks: a port of ocCrash and its
// paint mixing from GameSystems extensions/vehicle-materials/paint-material.js. The marks come from the mesh's mark stream
// (TexCoord3, UNorm8 x4; com.gamesystems.vehicles DentBinding writes crumple.js markCrumple's bytes into it): x the crush a
// spot took on a face turned into the hit (1 at 25 cm), y how sharply the surface is bent beyond its rest shape (1 at
// ~57 degrees). The noise runs in the mesh frame mirrored back to the browser's (x * -1), so every hash and line falls where
// the browser draws it. The wear field, flakes, peel, grime and livery of the browser's paint are not ported (Unity's paint
// is URP Lit); only the crash layer is.
//
// Inputs: Marks (uv3), PosOS (object space), PosWS (absolute world), Uv (uv0), Tint (_BaseColor, linear), Finish (_Finish:
// metallic, smoothness, plastic kind 0/1, normal scale), Bump (_BumpMap with its tiling).
// Global: _OC_CarPaint x the detail tier (1: HIGH and MEDIUM draw the five noise octaves, 0: LOW and MINIMAL the streaks
// only; vehicle-materials tiers.js `detail`), set by OpenCity.Look.LookGlobals.SetTier.

float4 _OC_CarPaint;

uint3 OCCPHash(uint3 v)
{
    v = v * 1664525u + 1013904223u;
    v.x += v.y * v.z; v.y += v.z * v.x; v.z += v.x * v.y;
    v ^= v >> 16u;
    v.x += v.y * v.z; v.y += v.z * v.x; v.z += v.x * v.y;
    return v;
}

float OCCPUnit(uint h) { return float(h >> 8u) * (1.0 / 16777216.0); }

// 3D value noise (paint-material.js ocNoise3).
float OCCPNoise3(float3 x, uint salt)
{
    float3 i = floor(x), f = x - i;
    f = f * f * (3.0 - 2.0 * f);
    uint3 k = uint3(int3(i) + 32768) + uint3(0u, 0u, salt * 7919u);
    float n000 = OCCPUnit(OCCPHash(k).x), n100 = OCCPUnit(OCCPHash(k + uint3(1u, 0u, 0u)).x);
    float n010 = OCCPUnit(OCCPHash(k + uint3(0u, 1u, 0u)).x), n110 = OCCPUnit(OCCPHash(k + uint3(1u, 1u, 0u)).x);
    float n001 = OCCPUnit(OCCPHash(k + uint3(0u, 0u, 1u)).x), n101 = OCCPUnit(OCCPHash(k + uint3(1u, 0u, 1u)).x);
    float n011 = OCCPUnit(OCCPHash(k + uint3(0u, 1u, 1u)).x), n111 = OCCPUnit(OCCPHash(k + uint3(1u, 1u, 1u)).x);
    return lerp(lerp(lerp(n000, n100, f.x), lerp(n010, n110, f.x), f.y), lerp(lerp(n001, n101, f.x), lerp(n011, n111, f.x), f.y), f.z);
}

// A line's coverage of this pixel (ocThin): half its width and the distance to its middle in metres, px the pixel's size.
float OCCPThin(float halfWidth, float gap, float px)
{
    return saturate((halfWidth + px * 0.5 - gap) / px) * min(1.0, halfWidth * 2.0 / px);
}

// paint-material.js ocCrash: the crash marks as coverages (haze, clear coat, primer, bare metal, dark), from zero.
void OCCPCrash(float2 c, float3 p, float px, bool detail, bool plastic, out float haze, out float coat, out float primer,
    out float metal, out float dark)
{
    haze = 0.0; coat = 0.0; primer = 0.0; metal = 0.0; dark = 0.0;
    if (c.x + c.y < 0.02) return;
    float fold = smoothstep(0.25, 0.85, c.y);
    px = max(px, 1e-5);
    float4 v = 0.5, fade = 1.0;
    float g = 0.5, fadeG = 1.0;
    float s = 0.0, id = 0.0, sg = 0.0, idg = 0.0;
    int octaves = detail ? 5 : 1;
    [loop] for (int k = 0; k < octaves; k++)
    {
        float3 scale = k == 0 ? float3(4.0, 40.0, 4.0) : k == 1 ? float3(60.0, 60.0, 60.0) : k == 2 ? float3(200.0, 200.0, 200.0)
            : k == 3 ? float3(7.0, 0.0, 7.0) : float3(4.0, 0.0, 4.0);
        // Scrape lines on a 4 mm pitch up the panel and gouges on a 28 mm one, wobbling a little with the streaks.
        if (k == 3) { s = p.y * 250.0 + (v.x - 0.5) * 2.0; id = floor(s); }
        if (k == 4) { sg = p.y * 36.0 + (v.x - 0.5) * 0.5; idg = floor(sg); }
        float value = OCCPNoise3(p * scale + float3(0.0, k == 4 ? idg : id, 0.0), 51u + uint(k));
        float pitch = k == 3 ? 250.0 : k == 4 ? 36.0 : scale.y;
        float faded = k == 1 ? smoothstep(0.12, 0.35, px * pitch) : k == 4 ? smoothstep(0.3, 0.6, px * pitch) : smoothstep(0.2, 0.5, px * pitch);
        if (k == 0) { v.x = value; fade.x = faded; } else if (k == 1) { v.y = value; fade.y = faded; }
        else if (k == 2) { v.z = value; fade.z = faded; } else if (k == 3) { v.w = value; fade.w = faded; } else { g = value; fadeG = faded; }
    }
    float patches = lerp(v.x, 0.5, fade.x);
    float grain = lerp(v.y, 0.5, fade.y);
    float contact = smoothstep(0.1, 0.24, c.x + (grain - 0.5) * 0.16);
    float scuff = contact * lerp(0.4, 0.55, smoothstep(0.25, 0.8, c.x));
    float deep = contact * smoothstep(0.4, 1.0, c.x);
    uint3 h = OCCPHash(uint3(uint(int(id) + 32768), 91u, 5u));
    float h1 = OCCPUnit(h.x), h2 = OCCPUnit(h.y);
    float gap = abs(s - id - 0.5) / 250.0;
    float on = h1 < lerp(0.6, 0.85, deep) ? smoothstep(0.42, 0.5, v.w) * smoothstep(0.3, 0.45, patches) : 0.0;
    float gouged = h1 < lerp(0.25, 0.4, deep) ? deep : 0.0;
    float halfWidth = lerp(lerp(0.00015, 0.0004, h2), lerp(0.0006, 0.0013, h2), gouged);
    float scrape = contact * lerp(on * OCCPThin(halfWidth, gap, px), lerp(0.037, 0.11, deep), fade.w);
    float gouge = lerp(gouged * on * OCCPThin(halfWidth * 0.7, gap, px), deep * 0.05, fade.w);
    float bare = (1.0 - fade.w) * gouged * on * step(0.4, h2) * smoothstep(0.75, 1.0, c.x) * OCCPThin(halfWidth * 0.35, gap, px);
    float abrade = deep * 0.12;
    float craze = fold * lerp(OCCPThin(0.0003, abs(v.z - 0.5) / (200.0 * 0.9), px), 0.15, fade.z);
    uint3 hg = OCCPHash(uint3(uint(int(idg) + 32768), 93u, 7u));
    float gapG = abs(sg - idg - 0.5) / 36.0;
    float halfG = lerp(0.0015, 0.0035, OCCPUnit(hg.y)) * lerp(0.4, 1.0, smoothstep(0.46, 0.7, g));
    float tear = max(deep, smoothstep(0.55, 0.95, c.y + (grain - 0.5) * 0.1) * 0.5);
    float onG = OCCPUnit(hg.x) < 0.55 * tear ? smoothstep(0.44, 0.52, g) : 0.0;
    float groove = lerp(onG * OCCPThin(halfG, gapG, px), tear * 0.04, fadeG);
    float steel = (1.0 - fadeG) * onG * step(0.5, OCCPUnit(hg.y)) * smoothstep(0.6, 1.0, c.x) * OCCPThin(halfG * 0.35, gapG, px);
    if (plastic)
    {
        haze = max(scuff * 1.4, fold * 0.8);
        coat = max(max(scrape, abrade), max(craze * 0.5, groove * 0.8));
        return;
    }
    haze = max(scuff * (0.85 + 0.15 * deep), fold * 0.4);
    coat = max(scrape, abrade);
    primer = max(gouge, groove);
    metal = max(bare, steel);
    dark = craze * 0.55;
}

void OCCarPaint_float(float4 Marks, float3 PosOS, float3 PosWS, float4 Uv, float4 Tint, float4 Finish, UnityTexture2D Bump,
    out float3 BaseColor, out float3 NormalTS, out float Metallic, out float Smoothness)
{
    float4 t = SAMPLE_TEXTURE2D(Bump.tex, Bump.samplerstate, Bump.GetTransformedUV(Uv.xy));
    NormalTS = UnpackNormalScale(t, Finish.w);
    float3 base = Tint.rgb;
    float metallic = Finish.x, rough = 1.0 - Finish.y;
    // The pixel's size in metres across the view at this depth (paint-material.js ocPixM).
    float3 view = PosWS - _WorldSpaceCameraPos;
    float px = length(view) * length(ddx(normalize(view)));
    float haze, coat, primer, metal, dark;
    OCCPCrash(Marks.xy, PosOS * float3(-1.0, 1.0, 1.0), px, _OC_CarPaint.x > 0.5, Finish.z > 0.5, haze, coat, primer, metal, dark);
    // The paint mixing (paint-material.js COLOR / ROUGHNESS / METALNESS): scuffed clear coat scatters, fine lines paler still,
    // primer a mid grey, bare metal, the dark cracks.
    float lum = dot(base, float3(0.2126, 0.7152, 0.0722));
    float3 scuffed = lerp(base, lerp((lum * 1.1 + 0.1).xxx, base * 1.8 + lum * 0.5 + 0.05, 0.35), 0.75);
    base = lerp(base, scuffed, saturate(haze * 0.6));
    base = lerp(base, min(lerp((lum * 1.15 + 0.24).xxx, base * 2.4 + lum * 0.5 + 0.1, 0.35), 0.85), coat * 0.85);
    base = lerp(base, float3(0.2, 0.2, 0.195), primer);
    base = lerp(base, float3(0.5, 0.5, 0.52), metal);
    base *= 1.0 - dark * 0.75;
    rough = lerp(rough, 0.6, max(haze * 0.7, coat));
    rough = lerp(rough, 0.85, primer);
    rough = lerp(rough, 0.42, metal);
    metallic = lerp(metallic, 0.0, max(primer, coat * 0.5));
    metallic = lerp(metallic, 1.0, metal);
    BaseColor = base;
    Metallic = metallic;
    Smoothness = 1.0 - rough;
}

#endif
