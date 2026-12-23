// A flame card that turns to the camera about its upright axis. Shape and flicker are procedural, so torches and candles share one material.
Shader "Aetherfall/Flame"
{
    Properties
    {
        [HDR] _CoreColor("Core", Color) = (6, 3.2, 1.1, 1)
        [HDR] _EdgeColor("Edge", Color) = (2.6, 0.55, 0.08, 1)
        _Speed("Speed", Range(0, 4)) = 1.4
    }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Transparent" "Queue" = "Transparent+10" "IgnoreProjector" = "True" "PreviewType" = "Plane" }
        Pass
        {
            Name "Flame"
            Tags { "LightMode" = "UniversalForward" }
            Blend One One
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _CoreColor;
                half4 _EdgeColor;
                half _Speed;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; float2 uv : TEXCOORD0; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; float seed : TEXCOORD1; };

            float Hash(float2 p) { return frac(sin(dot(p, float2(127.1, 311.7))) * 43758.5453); }
            float Noise(float2 p)
            {
                float2 i = floor(p), f = frac(p); f = f * f * (3 - 2 * f);
                return lerp(lerp(Hash(i), Hash(i + float2(1, 0)), f.x), lerp(Hash(i + float2(0, 1)), Hash(i + 1), f.x), f.y);
            }

            Varyings Vert(Attributes v)
            {
                UNITY_SETUP_INSTANCE_ID(v);
                Varyings o;
                float3 origin = GetObjectToWorldMatrix()._m03_m13_m23;
                float size = length(GetObjectToWorldMatrix()._m00_m10_m20);
                float3 toCam = GetCurrentViewPosition() - origin;
                float3 side = normalize(cross(float3(0, 1, 0), toCam));
                // lean the card back with the camera so it does not shrink to a sliver from above
                float3 up = normalize(lerp(float3(0, 1, 0), cross(normalize(toCam), side), 0.5));
                o.positionCS = TransformWorldToHClip(origin + (side * v.positionOS.x + up * v.positionOS.y) * size);
                o.uv = v.uv;
                o.seed = Hash(origin.xz) * 50;
                return o;
            }

            half4 Frag(Varyings i) : SV_Target
            {
                float t = _Time.y * _Speed + i.seed;
                float2 p = float2(i.uv.x * 2 - 1, i.uv.y);
                float wobble = (Noise(float2(p.y * 2.5 - t * 1.7, i.seed)) - 0.5) * 0.7 * p.y;
                float lick = Noise(float2(p.x * 2.2 + i.seed, p.y * 2.4 - t * 2.3)) * 0.5 + Noise(float2(p.x * 5, p.y * 5 - t * 3.6)) * 0.25;
                float width = 0.62 * sqrt(saturate(p.y * 5)) * pow(saturate(1 - p.y), 0.75);
                float body = saturate((width - abs(p.x + wobble)) * 3.2 - lick * p.y * 1.5);
                half core = smoothstep(0.35, 1, body) * saturate(1.25 - p.y);
                return half4(lerp(_EdgeColor.rgb, _CoreColor.rgb, core) * smoothstep(0, 0.35, body), 1);
            }
            ENDHLSL
        }
    }
    FallBack Off
}
