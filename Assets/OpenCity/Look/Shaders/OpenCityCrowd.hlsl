#ifndef OPENCITY_CROWD_INCLUDED
#define OPENCITY_CROWD_INCLUDED

// Far crowd figures (OpenCity.Crowd.CrowdFar, lane U7b), for SG_CrowdFigure: walk-cycle poses of each cast's body baked to one
// mesh per pose, the part (0 skin, 1 hair, 2 top, 3 bottom, 4 shoes, 5 outer garment) in uv0.x; one draw per cast and pose of
// up to 200 instanced figures. _OC_CrowdTints[(_OC_CrowdBase + i) * 6 + part] is instance i's linear colour of that part
// (rgb) and its smoothness (a): one buffer of every figure's tints a frame, the draw's first figure in _OC_CrowdBase.
// Kept out of OpenCityLook.hlsl so a crowd change does not recompile every look shader.
StructuredBuffer<float4> _OC_CrowdTints;
float _OC_CrowdBase;

void OCCrowdFigure_float(float4 Face, out float3 BaseColor, out float Smoothness)
{
    uint part = min((uint)round(max(Face.x, 0.0)), 5u);
#if UNITY_ANY_INSTANCING_ENABLED
    uint i = ((uint)_OC_CrowdBase + min(unity_InstanceID, 199u)) * 6u + part;
#else
    uint i = (uint)_OC_CrowdBase * 6u + part;
#endif
    float4 t = _OC_CrowdTints[i];
    BaseColor = t.rgb;
    Smoothness = t.a;
}

#endif
