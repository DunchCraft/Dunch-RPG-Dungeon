// Flat coloured shapes laid on the board: rulers, reach outlines, vision cones, rings. Colour and opacity come from the
// vertices, so one mesh can fade along its length.
Shader "Aetherfall/Overlay"
{
    Properties
    {
        _MainTex("Glyphs", 2D) = "white" {}
        _Alpha("Alpha", Range(0, 1)) = 1
        [Enum(UnityEngine.Rendering.BlendMode)] _DstBlend("Destination", Float) = 10
        [Enum(UnityEngine.Rendering.CompareFunction)] _ZTest("Depth test", Float) = 4
    }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Transparent" "Queue" = "Transparent" "IgnoreProjector" = "True" }
        Pass
        {
            Tags { "LightMode" = "UniversalForward" }
            Blend SrcAlpha [_DstBlend]
            ZWrite Off
            ZTest [_ZTest]
            Cull Off
            Offset -1, -1

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half _Alpha;
                half _DstBlend;
                half _ZTest;
            CBUFFER_END

            // only the alpha of the texture is used: it carries the glyphs of the ruler labels
            TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex);

            struct Attributes { float4 positionOS : POSITION; half4 color : COLOR; float2 uv : TEXCOORD0; };
            struct Varyings { float4 positionCS : SV_POSITION; half4 color : COLOR; float2 uv : TEXCOORD0; };

            Varyings Vert(Attributes v)
            {
                Varyings o;
                o.positionCS = TransformObjectToHClip(v.positionOS.xyz);
                o.color = v.color;
                o.uv = v.uv;
                return o;
            }

            half4 Frag(Varyings i) : SV_Target { return half4(i.color.rgb, i.color.a * _Alpha * SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, i.uv).a); }
            ENDHLSL
        }
    }
    FallBack Off
}
