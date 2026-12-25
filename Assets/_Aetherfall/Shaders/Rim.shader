// "This one will be hit": a fresnel rim and a soft tint, drawn over one object's own shape. Colour and strength are set
// per renderer with a MaterialPropertyBlock, so lighting one skeleton never lights the rest of its clan.
Shader "Aetherfall/Rim"
{
    Properties
    {
        _RimColor("Colour", Color) = (1, 0.3, 0.2, 1)
        _RimStrength("Strength", Range(0, 2)) = 1
    }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Transparent" "Queue" = "Transparent+5" "IgnoreProjector" = "True" }
        Pass
        {
            Tags { "LightMode" = "UniversalForward" }
            Blend One One
            ZWrite Off
            ZTest LEqual
            Offset -1, -1

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _RimColor;
                half _RimStrength;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; };
            struct Varyings { float4 positionCS : SV_POSITION; float3 normalWS : TEXCOORD0; float3 viewWS : TEXCOORD1; };

            Varyings Vert(Attributes v)
            {
                Varyings o;
                float3 world = TransformObjectToWorld(v.positionOS.xyz);
                o.positionCS = TransformWorldToHClip(world);
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                o.viewWS = GetWorldSpaceViewDir(world);
                return o;
            }

            half4 Frag(Varyings i) : SV_Target
            {
                half facing = saturate(dot(normalize(i.viewWS), normalize(i.normalWS)));
                half rim = 0.14 + 1.5 * pow(1 - facing, 2.2);
                return half4(_RimColor.rgb * rim * _RimStrength, 0);
            }
            ENDHLSL
        }
    }
    FallBack Off
}
