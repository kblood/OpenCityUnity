// The sky while the day/night clock runs (OpenCity.Look.CityLight, lane day-cycle). The scattering is Unity's own
// Skybox/Procedural (built-in shader source, Copyright (c) 2016 Unity Technologies, MIT licence), drawn twice: once for the
// sun where it really stands, at the day's exposure, and once for the calibrated night (its light fixed where the look's night
// light always stood, so the night sky keeps the blue it was measured at), at the night's. With the clock at 12 or at 0 it is
// the same picture as Skybox/Procedural with CityLight's day or night settings; in between one fades into the other, which a
// single light direction cannot do (it would turn the whole sky round when the moon takes over from the sun).
// URP has no Shader Graph target for a skybox (tools/check-materials.mjs, SKY_EXCEPTIONS), hence a written shader; it has no
// keywords, so nothing is compiled when the clock starts. The scattering is per vertex and the discs per pixel, as in the original.
Shader "OpenCity/ClockSky"
{
    Properties
    {
        _DayDir ("Towards the sun", Vector) = (0, 1, 0, 0)
        _NightDir ("Towards the night sky's light", Vector) = (0, 1, 0, 0)
        _MoonDir ("Towards the moon", Vector) = (0, 1, 0, 0)
        _DayTint ("Day tint (gamma), w exposure", Vector) = (0.5, 0.5, 0.5, 1.3)
        _NightTint ("Night tint (gamma), w exposure", Vector) = (0.5, 0.5, 0.5, 0)
        _Ground ("Ground (linear), w atmosphere thickness", Vector) = (0.11, 0.1, 0.095, 1)
        _SunDisc ("Sun disc (linear)", Vector) = (1, 1, 1, 0)
        _MoonDisc ("Moon disc (linear)", Vector) = (0, 0, 0, 0)
        _Disc ("Disc size, convergence", Vector) = (0.04, 5, 0, 0)
    }
    SubShader
    {
        Tags { "Queue" = "Background" "RenderType" = "Background" "PreviewType" = "Skybox" }
        Cull Off ZWrite Off
        Pass
        {
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #include "UnityCG.cginc"

            float4 _DayDir, _NightDir, _MoonDir, _DayTint, _NightTint, _Ground, _SunDisc, _MoonDisc, _Disc;

            static const float OUTER = 1.025, OUTER2 = 1.025 * 1.025, CAMERA_HEIGHT = 0.0001;
            static const float MIE = 0.0010, SUN_BRIGHTNESS = 20.0, MAX_SCATTER = 50.0;
            static const float PI4 = 4.0 * 3.14159265;
            static const float SCALE = 1.0 / (1.025 - 1.0), SCALE_DEPTH = 0.25, SCALE_OVER_DEPTH = (1.0 / (1.025 - 1.0)) / 0.25;
            static const float DISC_INTENSITY = 15.0, MIE_G = -0.990, MIE_G2 = 0.9801, GROUND_THRESHOLD = 0.02;

            float Scale(float c)
            {
                float x = 1.0 - c;
                return 0.25 * exp(-0.00287 + x * (0.459 + x * (3.83 + x * (-6.80 + x * 5.25))));
            }

            // The light scattered in from a light at `sun` along `eye`: the sky's colour (its phase in), the ground's, and what
            // is left of the light itself (the disc's colour). CityLight.SkyScatter is the same sum on the processor.
            void Scatter(float3 eye, float3 sun, float3 tint, out float3 sky, out float3 ground, out float3 disc)
            {
                float3 wave = lerp(float3(0.5, 0.42, 0.325), float3(0.8, 0.72, 0.625), 1.0 - tint);
                float3 inv = 1.0 / pow(wave, 4.0);
                float rayleigh = lerp(0.0, 0.0025, pow(_Ground.w, 2.5));
                float krSun = rayleigh * SUN_BRIGHTNESS, kr4Pi = rayleigh * PI4, kmSun = MIE * SUN_BRIGHTNESS, km4Pi = MIE * PI4;
                float3 camera = float3(0.0, 1.0 + CAMERA_HEIGHT, 0.0);
                float3 cIn, cOut;
                if (eye.y >= 0.0)
                {
                    float far = sqrt(OUTER2 + eye.y * eye.y - 1.0) - eye.y;
                    float startOffset = exp(SCALE_OVER_DEPTH * -CAMERA_HEIGHT) * Scale(dot(eye, camera) / (1.0 + CAMERA_HEIGHT));
                    float len = far * 0.5, scaled = len * SCALE;
                    float3 at = camera + eye * len * 0.5, front = 0.0;
                    for (int i = 0; i < 2; i++)
                    {
                        float height = length(at), depth = exp(SCALE_OVER_DEPTH * (1.0 - height));
                        float scatter = startOffset + depth * (Scale(dot(sun, at) / height) - Scale(dot(eye, at) / height));
                        front += exp(-clamp(scatter, 0.0, MAX_SCATTER) * (inv * kr4Pi + km4Pi)) * (depth * scaled);
                        at += eye * len;
                    }
                    cIn = front * (inv * krSun);
                    cOut = front * kmSun;
                }
                else
                {
                    float far = -CAMERA_HEIGHT / min(-0.001, eye.y);
                    float3 pos = camera + far * eye;
                    float cameraScale = Scale(dot(-eye, pos)), lightScale = Scale(dot(sun, pos));
                    float cameraOffset = exp(-CAMERA_HEIGHT / SCALE_DEPTH) * cameraScale;
                    float len = far * 0.5, scaled = len * SCALE;
                    float3 at = camera + eye * len * 0.5;
                    float depth = exp(SCALE_OVER_DEPTH * (1.0 - length(at)));
                    float3 left = exp(-clamp(depth * (lightScale + cameraScale) - cameraOffset, 0.0, MAX_SCATTER) * (inv * kr4Pi + km4Pi));
                    cIn = left * (depth * scaled) * (inv * krSun + kmSun);
                    cOut = saturate(left);
                }
                float c = dot(sun, eye);
                sky = cIn * (0.75 + 0.75 * c * c);
                ground = cIn + _Ground.rgb * cOut;
                disc = DISC_INTENSITY * saturate(cOut);
            }

            float Mie(float3 light, float3 ray)
            {
                float c = pow(saturate(dot(light, ray)), _Disc.y);
                float t = pow(1.0 + MIE_G2 + 2.0 * MIE_G * c, pow(max(_Disc.x, 1e-4), 0.65) * 10.0);
                return 1.5 * ((1.0 - MIE_G2) / (2.0 + MIE_G2)) * (1.0 + c * c) / max(t, 1.0e-4);
            }

            struct Input { float4 vertex : POSITION; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Between
            {
                float4 pos : SV_POSITION;
                float3 ray : TEXCOORD0;
                float3 ground : TEXCOORD1;
                float3 sky : TEXCOORD2;
                float3 sun : TEXCOORD3;
                float3 moon : TEXCOORD4;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Between vert(Input v)
            {
                Between o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos = UnityObjectToClipPos(v.vertex);
                float3 eye = normalize(mul((float3x3)unity_ObjectToWorld, v.vertex.xyz));
                float3 daySky, dayGround, dayDisc, nightSky, nightGround, nightDisc;
                Scatter(eye, _DayDir.xyz, _DayTint.rgb, daySky, dayGround, dayDisc);
                Scatter(eye, _NightDir.xyz, _NightTint.rgb, nightSky, nightGround, nightDisc);
                o.ray = eye;
                o.sky = daySky * _DayTint.w + nightSky * _NightTint.w;
                o.ground = dayGround * _DayTint.w + nightGround * _NightTint.w;
                o.sun = dayDisc * _SunDisc.rgb;
                o.moon = nightDisc * _MoonDisc.rgb;
                return o;
            }

            half4 frag(Between i) : SV_Target
            {
                float3 ray = normalize(i.ray);
                float y = -ray.y / GROUND_THRESHOLD;
                float3 c = lerp(i.sky, i.ground, saturate(y));
                if (y < 0.0) c += i.sun * Mie(_DayDir.xyz, ray) + i.moon * Mie(_MoonDir.xyz, ray);
                return half4(c, 1.0);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
