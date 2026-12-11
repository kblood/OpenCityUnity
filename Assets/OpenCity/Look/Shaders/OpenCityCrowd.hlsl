#ifndef OPENCITY_CROWD_INCLUDED
#define OPENCITY_CROWD_INCLUDED

// Far crowd figures (OpenCity.Crowd.CrowdFar, lane U7b), for SG_CrowdFigure: walk-cycle poses of each cast's body baked to one
// mesh per pose, the part (0 skin, 1 hair, 2 top, 3 bottom, 4 shoes, 5 outer garment) in uv0.x; one draw per cast and pose of
// up to 200 instanced figures. _OC_CrowdTint[i * 6 + part] (set per draw) is instance i's linear colour of that part (rgb)
// and its smoothness (a). Kept out of OpenCityLook.hlsl so a crowd change does not recompile every look shader.
float4 _OC_CrowdTint[1200];

void OCCrowdFigure_float(float4 Face, out float3 BaseColor, out float Smoothness)
{
    uint part = min((uint)round(max(Face.x, 0.0)), 5u);
#if UNITY_ANY_INSTANCING_ENABLED
    uint i = min(unity_InstanceID, 199u) * 6u + part;
#else
    uint i = part;
#endif
    float4 t = _OC_CrowdTint[i];
    BaseColor = t.rgb;
    Smoothness = t.a;
}

#endif
