#ifndef OPENCITY_CAR_INCLUDED
#define OPENCITY_CAR_INCLUDED

#include "Assets/OpenCity/Look/Shaders/OpenCityLook.hlsl"

// Traffic cars and signal faces (lane U6; OpenCity.Traffic), for SG_Car. Kept out of OpenCityLook.hlsl so a car change does not
// recompile every look shader; it reads the look's globals (_OC_Light) from there.
//   Part: vertex colour red = part id x 25 / 255 (0 paint, 1 trim and wheels, 2 glass, 3 head lamp, 4 tail lamp, 5 red / 6 amber / 7 green
//         signal lamp, 8 signal housing, 9 signal left arrow, 10 bright metal: rims, trim strips)
// One material for every car and every signal face, so the GPU Resident Drawer batches them whatever their paint. What differs per
// renderer is the Renderer Shader User Value (Renderer.SetShaderUserValue, Unity 6.3), a uint:
//   bits 0-2  paint, one of the browser catalogue's 8 (src/game/vehicles/catalog.js PAINT)       (cars)
//   bits 3-6  shade, 0..15: the paint's lightness varies +-4% round its catalogue colour          (cars)
//   bit 7     brake lamps lit                                                                    (cars)
//   bit 8     light bar flashing: parts 5 red / 6 blue with the vertex colour's blue at 255        (police light bar; the fire truck's is
//             all red, its lenses with the green at 255 lit in the other half of the beat)
//   bit 9     lamps off: head and tail lamps stay dark after nightfall (a parked car)               (cars)
//   bits 10-11 indicators blinking: 10 the car's left, 11 its right, both the hazard lights        (cars, BACKLOG 82)
//   bit 12    fire red paint instead of bits 0-2's                                                 (the fire truck, BACKLOG 106)
//   bits 0-3  red, amber, green lamp, left arrow lit                                             (signal faces)
//   bits 4-6  red figure lit, green figure lit, green figure flashing (1 Hz, in here)            (pedestrian heads)
// A pedestrian head's figures are parts 5 (red) and 7 (green) with the vertex colour's green at 255 (every other mesh writes 0 there):
// part ids stop at 10, since red carries part x 25 in a byte.
// Indicators (BACKLOG 82): the traffic meshes fold the indicator lenses into the head and tail lamps; TrafficMeshes marks them with the
// vertex alpha at 0 and puts the car's side in the green of every head and tail lamp vertex (255: its left). A marked lens whose side's
// bit is set blinks amber at 90 a minute, each car out of step with the next by its shade; between blinks, and unset, it is the lamp it
// sits in. Emission only, the same on every tier (no light).
// Lamps: head and tail lamps glow after dark (_OC_Light.x) and in gloomy weather (_OC_Lamps.z), tail lamps harder when braking; a lit signal lamp glows day and night.
// The emissions are solved backwards through the player's tone mapping (URP ACES, +0.8 EV by day and +0.5 at night, the same on every
// tier): ACES turns a bright saturated light pale, so 4 x red showed as #ffc39d and 4 x green as #e9fbee. A little light in the channel
// the hue lacks is all it takes, and the haze of a street's length adds some, hence the zeros. Shown by day at 4 m: red #f54035,
// amber #eba13d, green #48c573, left #bfd657, braking #f43934. Every lamp keeps a dark base: sunlight on a bright one adds white to a
// lit lamp, and makes an unlit tail lamp look lit. The smoke route traffic-look reads them back from the
// screen on every tier, by day and at night (CarLookRoute).
static const float3 OC_LAMP[4] = { float3(1.0, 0.005, 0.005), float3(0.92, 0.22, 0.0), float3(0.0, 0.45, 0.09), float3(0.36, 0.65, 0.0) }; // red, amber, green, left
static const float3 OC_LAMP_TAIL = float3(0.367, 0.018, 0.008), OC_LAMP_BRAKE = float3(0.95, 0.0, 0.01);
static const float OC_INDICATOR = 1.5; // x OC_LAMP[1]: a little over a signal's amber, so it reads by day beside a lit brake lamp
static const float3 OC_CAR_PAINT[8] = { float3(57.0, 108.0, 107.0), float3(161.0, 73.0, 61.0), float3(45.0, 70.0, 100.0), float3(176.0, 139.0, 69.0),
    float3(210.0, 206.0, 192.0), float3(64.0, 86.0, 67.0), float3(81.0, 72.0, 88.0), float3(53.0, 58.0, 64.0) };
static const float3 OC_FIRE_RED = float3(176.0, 28.0, 30.0);

void OCCar_float(float4 Part, out float3 BaseColor, out float Metallic, out float Smoothness, out float3 Emission)
{
    uint data = unity_RendererUserValue;
    int part = (int)round(Part.r * 255.0 / 25.0);
    float night = saturate((_OC_Light.x - 0.3) * 3.0);
    // a parked car's lamps are off; a driven car's are on after dark, or by day when the weather switched the lamps on (_OC_Lamps.z)
    float lampNight = ((data >> 9) & 1u) != 0u ? 0.0 : max(night, _OC_Lamps.z);
    BaseColor = float3(0.5, 0.5, 0.5);
    Metallic = 0.0;
    Smoothness = 0.5;
    Emission = float3(0.0, 0.0, 0.0);
    if (part == 0)
    {
        float shade = 0.96 + 0.0053 * (float)((data >> 3) & 15u);
        // Little metal: under a clear coat every paint mirrors about 4 %. At 0.4 metal the cream mirrored 26 %, so a flat panel that caught
        // the sun bloomed over the tail lamp beside it, and a lit brake lamp read salmon (LOW). 0.75 keeps the diffuse part as it was.
        BaseColor = saturate(pow((((data >> 12) & 1u) != 0u ? OC_FIRE_RED : OC_CAR_PAINT[data & 7u]) / 255.0, 2.2) * shade * 0.75);
        Metallic = 0.1;
        Smoothness = 0.8;
    }
    else if (part == 1) { BaseColor = float3(0.012, 0.013, 0.015); Smoothness = 0.35; }
    else if (part == 2) { BaseColor = float3(0.018, 0.026, 0.034); Metallic = 0.1; Smoothness = 0.94; }
    else if (part == 3) { BaseColor = float3(0.2, 0.215, 0.235); Metallic = 0.6; Smoothness = 0.92; Emission = float3(1.0, 0.9, 0.7) * 2.6 * lampNight; } // a clear lens on a reflector: grey by day, or it vanishes on white paint
    else if (part == 4)
    {
        bool braking = ((data >> 7) & 1u) != 0u;
        BaseColor = float3(0.12, 0.005, 0.005) * (braking ? 0.3 : 1.0);
        Smoothness = 0.85;
        Emission = braking ? OC_LAMP_BRAKE : OC_LAMP_TAIL * lampNight; // not the sum: 1.3 of red comes out of the tone mapping orange
    }
    else if (part == 8) { BaseColor = float3(0.012, 0.014, 0.014); Smoothness = 0.45; }
    else if (part == 10) { BaseColor = float3(0.55, 0.56, 0.57); Metallic = 1.0; Smoothness = 0.7; }
    else if (Part.b > 0.5)
    {
        // a police light bar lens (OpenCity.Session PoliceHost): 5 red, 6 blue, lit in turn at 4 Hz while bit 8 is set (life.js)
        bool blue = part == 6;
        bool on = ((data >> 8) & 1u) != 0u && ((uint)floor(_Time.y * 4.0) & 1u) == (blue || Part.g > 0.5 ? 1u : 0u);
        float3 hue = blue ? float3(0.02, 0.12, 1.0) : OC_LAMP[0];
        // the dark lens keeps its colour (red / blue reads even between flashes); the lit one is bright enough to bloom on HIGH and to
        // clip to a saturated hue without bloom (MINIMAL); red stays under ~1.3 or the tone mapping turns it orange (see part 4)
        BaseColor = hue * (on ? 0.05 : 0.22);
        Smoothness = 0.9;
        Emission = on ? hue * (blue ? 2.6 : 1.25) : float3(0.0, 0.0, 0.0);
    }
    else if (Part.g > 0.5)
    {
        // a pedestrian head's figure: 5 the red standing one (bit 4), 7 the green walking one (bit 5; flashing while bit 6)
        bool walk = part == 7;
        bool lit = ((data >> (walk ? 5u : 4u)) & 1u) != 0u;
        if (walk && ((data >> 6) & 1u) != 0u) lit = lit && frac(_Time.y) < 0.5;
        float3 hue = OC_LAMP[walk ? 2 : 0];
        BaseColor = hue * (lit ? 0.05 : 0.035);
        Smoothness = 0.9;
        Emission = lit ? hue : float3(0.0, 0.0, 0.0);
    }
    else
    {
        // signal lamps: 5 red, 6 amber, 7 green, 9 the protected-left arrow; user value bits 0 to 3 say which is lit
        uint lamp = part == 9 ? 3u : (uint)clamp(part - 5, 0, 2);
        bool lit = ((data >> lamp) & 1u) != 0u;
        float3 hue = OC_LAMP[lamp];
        BaseColor = hue * (lit ? 0.05 : 0.035);
        Smoothness = 0.9;
        Emission = lit ? hue : float3(0.0, 0.0, 0.0);
    }
    if ((part == 3 || part == 4) && Part.a < 0.5)
    {
        uint side = Part.g > 0.5 ? 10u : 11u;
        float phase = frac(_Time.y * 1.5 + (float)((data >> 3) & 15u) * 0.0625);
        if (((data >> side) & 1u) != 0u && phase < 0.5)
        {
            BaseColor = OC_LAMP[1] * 0.05;
            Metallic = 0.0;
            Smoothness = 0.9;
            Emission = OC_LAMP[1] * OC_INDICATOR;
        }
    }
}

#endif
