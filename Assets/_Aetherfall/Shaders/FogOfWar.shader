// Full-screen pass that multiplies the lit board by what the party can see (never seen, remembered, visible now) and by
// the static room light map, both looked up by the world position under each pixel. Does nothing unless a board is loaded.
Shader "Hidden/Aetherfall/FogOfWar"
{
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" }
        ZWrite Off
        ZTest Always
        Cull Off

        Pass
        {
            Name "FogOfWar"
            Blend DstColor Zero

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"

            TEXTURE2D(_AetherFog);
            TEXTURE2D(_AetherLight);
            float4 _AetherBoard;     // 1 / width, 1 / height (metres), shadow floor, unused
            float _AetherFogOn;
            float _AetherLightOn;

            half4 Frag(Varyings i) : SV_Target
            {
                if (_AetherFogOn < 0.5 && _AetherLightOn < 0.5) return 1;
                float2 uv = i.texcoord;
                float depth = SampleSceneDepth(uv);
                #if !UNITY_REVERSED_Z
                    depth = lerp(UNITY_NEAR_CLIP_VALUE, 1, depth);
                #endif
                float3 world = ComputeWorldSpacePosition(uv, depth, UNITY_MATRIX_I_VP);
                // the board lies south of the origin: row 0 is at z = 0
                float2 at = float2(world.x * _AetherBoard.x, -world.z * _AetherBoard.y);
                if (any(at < -0.02) || any(at > 1.02)) return 1;
                at = saturate(at);
                half light = 1;
                if (_AetherLightOn > 0.5) light = lerp(_AetherBoard.z, 1, SAMPLE_TEXTURE2D_LOD(_AetherLight, sampler_LinearClamp, at, 0).r);
                half seen = 1;
                if (_AetherFogOn > 0.5) seen = SAMPLE_TEXTURE2D_LOD(_AetherFog, sampler_LinearClamp, at, 0).r;
                // ground the party remembers stays faintly readable even where no lamp reaches
                half k = seen * light;
                if (seen > 0.2) k = max(k, 0.24);
                return half4(k, k, k, 1);
            }
            ENDHLSL
        }
    }
    FallBack Off
}
