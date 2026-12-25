// Single-pass URP Forward+ outdoor terrain shader:
//   - Height-modulated splat blending between grass, trodden dirt tracks, and wet riverbank earth (no jagged quad seams)
//   - Automatic slope-driven 3-axis world-space triplanar cliff rock projection with subtle sedimentary strata (no UV stretching)
//   - Dual-scale macro variation so large outdoor boards never show repetitive tile patterns
//   - Full URP PBR lighting, directional + Forward+ point light shadows, DepthOnly, and DepthNormals for SSAO & FogOfWar
Shader "Aetherfall/OutdoorTerrain"
{
    Properties
    {
        _GrassMap("Grass Albedo", 2D) = "white" {}
        _GrassNormal("Grass Normal", 2D) = "bump" {}
        _GrassMask("Grass Mask (R met, G ao, A smooth)", 2D) = "white" {}
        _DirtMap("Dirt & Rock Albedo", 2D) = "white" {}
        _DirtNormal("Dirt & Rock Normal", 2D) = "bump" {}
        _DirtMask("Dirt & Rock Mask (R met, G ao, A smooth)", 2D) = "white" {}
        _TileScale("Ground Tile Scale", Float) = 0.25
        _CliffScale("Triplanar Cliff Scale", Float) = 0.34
        _CliffTint("Cliff Stone Tint", Color) = (0.60, 0.69, 0.83, 1.0)
        _BankTint("Wet Riverbank Tint", Color) = (0.62, 0.58, 0.54, 1.0)
    }

    SubShader
    {
        Tags
        {
            "RenderPipeline" = "UniversalPipeline"
            "RenderType" = "Opaque"
            "UniversalMaterialType" = "Lit"
            "Queue" = "Geometry"
            "IgnoreProjector" = "True"
        }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        CBUFFER_START(UnityPerMaterial)
            float _TileScale;
            float _CliffScale;
            half4 _CliffTint;
            half4 _BankTint;
        CBUFFER_END
        ENDHLSL

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            Blend One Zero
            ZWrite On
            Cull Back

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #pragma multi_compile_fragment _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            TEXTURE2D(_GrassMap);    SAMPLER(sampler_GrassMap);
            TEXTURE2D(_GrassNormal); SAMPLER(sampler_GrassNormal);
            TEXTURE2D(_GrassMask);   SAMPLER(sampler_GrassMask);
            TEXTURE2D(_DirtMap);     SAMPLER(sampler_DirtMap);
            TEXTURE2D(_DirtNormal);  SAMPLER(sampler_DirtNormal);
            TEXTURE2D(_DirtMask);    SAMPLER(sampler_DirtMask);

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float4 tangentOS  : TANGENT;
                float4 color      : COLOR;      // R = dirt track, G = riverbank/wet, B = macro meadow tone
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                half3  normalWS   : TEXCOORD1;
                half4  tangentWS  : TEXCOORD2;
                half4  splat      : TEXCOORD3;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings Vert(Attributes v)
            {
                Varyings o = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_TRANSFER_INSTANCE_ID(v, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                VertexPositionInputs p = GetVertexPositionInputs(v.positionOS.xyz);
                VertexNormalInputs n = GetVertexNormalInputs(v.normalOS, v.tangentOS);
                o.positionCS = p.positionCS;
                o.positionWS = p.positionWS;
                o.normalWS = n.normalWS;
                o.tangentWS = half4(n.tangentWS, v.tangentOS.w * GetOddNegativeScale());
                o.splat = v.color;
                return o;
            }

            // Height-modulated blend so pebbles and rock ridges poke cleanly through grass instead of blurry alpha fades
            half HeightLerp(half weight, half hA, half hB, half sharpness)
            {
                half d = (weight * 2.0h - 1.0h) + (hB - hA) * 0.38h;
                return saturate(d * sharpness + 0.5h);
            }

            half4 Frag(Varyings i) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(i);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);

                float3 wp = i.positionWS;
                half3 geomN = NormalizeNormalPerPixel(i.normalWS);

                // Dual-scale planar ground UVs (second octave slightly rotated to break up long-range repetition)
                float2 uvGround = wp.xz * _TileScale;
                float2 uvMacro  = float2(wp.x * 0.866 - wp.z * 0.5, wp.x * 0.5 + wp.z * 0.866) * (_TileScale * 0.29);

                half3 grassCol  = SAMPLE_TEXTURE2D(_GrassMap, sampler_GrassMap, uvGround).rgb;
                half3 grassMac  = SAMPLE_TEXTURE2D(_GrassMap, sampler_GrassMap, uvMacro).rgb;
                grassCol = lerp(grassCol, grassCol * (grassMac * 1.42h), 0.28h);
                // Macro meadow warmth vs cool woodland shade from vertex splat.b
                grassCol *= lerp(half3(0.91h, 0.98h, 0.93h), half3(1.07h, 1.03h, 0.90h), i.splat.b);
                half4 grassMask = SAMPLE_TEXTURE2D(_GrassMask, sampler_GrassMask, uvGround);
                half3 grassNrm  = UnpackNormalScale(SAMPLE_TEXTURE2D(_GrassNormal, sampler_GrassNormal, uvGround), 0.95h);

                half3 dirtCol   = SAMPLE_TEXTURE2D(_DirtMap, sampler_DirtMap, uvGround * 1.12).rgb;
                half3 dirtMac   = SAMPLE_TEXTURE2D(_DirtMap, sampler_DirtMap, uvMacro * 1.18).rgb;
                dirtCol = lerp(dirtCol, dirtCol * (dirtMac * 1.38h), 0.25h);
                half4 dirtMask  = SAMPLE_TEXTURE2D(_DirtMask, sampler_DirtMask, uvGround * 1.12);
                half3 dirtNrm   = UnpackNormalScale(SAMPLE_TEXTURE2D(_DirtNormal, sampler_DirtNormal, uvGround * 1.12), 1.05h);

                // Riverbank wet silt darkening & subtle wet sheen
                half wet = i.splat.g;
                dirtCol = lerp(dirtCol, dirtCol * _BankTint.rgb, wet * 0.85h);

                // Height-modulated grass -> dirt blend
                half hGrass = dot(grassCol, half3(0.3h, 0.55h, 0.15h)) * 0.65h + grassMask.g * 0.35h;
                half hDirt  = dot(dirtCol,  half3(0.45h, 0.4h, 0.15h)) * 0.65h + dirtMask.g  * 0.35h;
                half dirtW  = saturate(max(i.splat.r, wet * 0.82h));
                half dirtT  = HeightLerp(dirtW, hGrass, hDirt, 2.6h);

                half3 groundAlbedo = lerp(grassCol, dirtCol, dirtT);
                half3 groundNrmTS  = normalize(lerp(grassNrm, dirtNrm, dirtT));
                half  groundAO     = lerp(grassMask.g, dirtMask.g, dirtT);
                half  groundSmooth = lerp(grassMask.a * 0.22h, lerp(dirtMask.a * 0.26h, 0.58h, wet), dirtT);

                half3 bitangent = i.tangentWS.w * cross(geomN, i.tangentWS.xyz);
                half3 groundNrmWS = NormalizeNormalPerPixel(TransformTangentToWorld(groundNrmTS, half3x3(i.tangentWS.xyz, bitangent, geomN)));

                // True 3-axis world-space triplanar cliff projection on slopes
                half slope = 1.0h - saturate(geomN.y);
                half cliffRaw = smoothstep(0.16h, 0.44h, slope);
                half3 finalAlbedo = groundAlbedo;
                half3 finalNrmWS  = groundNrmWS;
                half  finalAO     = groundAO;
                half  finalSmooth = groundSmooth;

                if (cliffRaw > 0.005h)
                {
                    float3 triW = pow(abs(geomN), 4.0);
                    triW /= (triW.x + triW.y + triW.z + 1e-5);

                    float2 uvX = float2(wp.z, wp.y * 1.15) * _CliffScale;
                    float2 uvY = wp.xz * (_CliffScale * 0.9);
                    float2 uvZ = float2(wp.x, wp.y * 1.15) * _CliffScale;

                    half3 cX = SAMPLE_TEXTURE2D(_DirtMap, sampler_DirtMap, uvX).rgb;
                    half3 cY = SAMPLE_TEXTURE2D(_DirtMap, sampler_DirtMap, uvY).rgb;
                    half3 cZ = SAMPLE_TEXTURE2D(_DirtMap, sampler_DirtMap, uvZ).rgb;
                    half3 rockCol = (cX * triW.x + cY * triW.y + cZ * triW.z) * _CliffTint.rgb;

                    // Subtle horizontal sedimentary rock strata so cliff elevation steps read crisp and natural
                    half strata = 0.91h + 0.14h * sin(wp.y * 6.2 + (cX.r + cZ.r) * 2.4);
                    rockCol *= strata;

                    half4 mX = SAMPLE_TEXTURE2D(_DirtMask, sampler_DirtMask, uvX);
                    half4 mZ = SAMPLE_TEXTURE2D(_DirtMask, sampler_DirtMask, uvZ);
                    half rockAO = lerp(mX.g, mZ.g, triW.z / (triW.x + triW.z + 1e-4));

                    half3 nX = UnpackNormalScale(SAMPLE_TEXTURE2D(_DirtNormal, sampler_DirtNormal, uvX), 1.45h);
                    half3 nY = UnpackNormalScale(SAMPLE_TEXTURE2D(_DirtNormal, sampler_DirtNormal, uvY), 1.25h);
                    half3 nZ = UnpackNormalScale(SAMPLE_TEXTURE2D(_DirtNormal, sampler_DirtNormal, uvZ), 1.45h);

                    // Whiteout world-space triplanar normal blend
                    half3 wnX = half3(0, nX.y, nX.x);
                    half3 wnY = half3(nY.x, 0, nY.y);
                    half3 wnZ = half3(nZ.x, nZ.y, 0);
                    half3 rockNrmWS = NormalizeNormalPerPixel(geomN + wnX * triW.x + wnY * triW.y + wnZ * triW.z);

                    half hGround = lerp(hGrass, hDirt, dirtT);
                    half hRock   = dot(rockCol, half3(0.35h, 0.35h, 0.3h)) * 0.65h + rockAO * 0.35h;
                    half cliffT  = HeightLerp(cliffRaw, hGround, hRock, 3.1h);

                    finalAlbedo = lerp(groundAlbedo, rockCol, cliffT);
                    finalNrmWS  = NormalizeNormalPerPixel(lerp(groundNrmWS, rockNrmWS, cliffT));
                    finalAO     = lerp(groundAO, rockAO, cliffT);
                    finalSmooth = lerp(groundSmooth, 0.28h, cliffT);
                }

                InputData inputs = (InputData)0;
                inputs.positionWS = wp;
                inputs.positionCS = i.positionCS;
                inputs.normalWS = finalNrmWS;
                inputs.viewDirectionWS = GetWorldSpaceNormalizeViewDir(wp);
                inputs.shadowCoord = TransformWorldToShadowCoord(wp);
                inputs.bakedGI = SampleSH(finalNrmWS);
                inputs.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(i.positionCS);
                inputs.shadowMask = half4(1, 1, 1, 1);

                SurfaceData surface = (SurfaceData)0;
                surface.albedo = finalAlbedo;
                surface.metallic = 0;
                surface.specular = half3(0.04h, 0.04h, 0.04h);
                surface.smoothness = finalSmooth;
                surface.occlusion = finalAO;
                surface.normalTS = half3(0, 0, 1);
                surface.emission = 0;
                surface.alpha = 1;

                return UniversalFragmentPBR(inputs, surface);
            }
            ENDHLSL
        }

        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }
            ZWrite On
            ZTest LEqual
            ColorMask 0
            Cull Back

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

            float3 _LightDirection;
            float3 _LightPosition;

            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; UNITY_VERTEX_INPUT_INSTANCE_ID };

            float4 Vert(Attributes v) : SV_POSITION
            {
                UNITY_SETUP_INSTANCE_ID(v);
                float3 p = TransformObjectToWorld(v.positionOS.xyz);
                float3 n = TransformObjectToWorldNormal(v.normalOS);
                #if _CASTING_PUNCTUAL_LIGHT_SHADOW
                float3 l = normalize(_LightPosition - p);
                #else
                float3 l = _LightDirection;
                #endif
                return ApplyShadowClamping(TransformWorldToHClip(ApplyShadowBias(p, n, l)));
            }

            half4 Frag() : SV_Target { return 0; }
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ZWrite On
            ColorMask R
            Cull Back

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing

            struct Attributes { float4 positionOS : POSITION; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Varyings { float4 positionCS : SV_POSITION; UNITY_VERTEX_INPUT_INSTANCE_ID UNITY_VERTEX_OUTPUT_STEREO };

            Varyings Vert(Attributes v)
            {
                Varyings o = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_TRANSFER_INSTANCE_ID(v, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.positionCS = TransformObjectToHClip(v.positionOS.xyz);
                return o;
            }

            half Frag(Varyings i) : SV_TARGET
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                return i.positionCS.z;
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode" = "DepthNormals" }
            ZWrite On
            Cull Back

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing

            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Varyings { float4 positionCS : SV_POSITION; half3 normalWS : TEXCOORD0; UNITY_VERTEX_INPUT_INSTANCE_ID UNITY_VERTEX_OUTPUT_STEREO };

            Varyings Vert(Attributes v)
            {
                Varyings o = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_TRANSFER_INSTANCE_ID(v, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.positionCS = TransformObjectToHClip(v.positionOS.xyz);
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                return o;
            }

            half4 Frag(Varyings i) : SV_TARGET
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                return half4(NormalizeNormalPerPixel(i.normalWS), 0.0h);
            }
            ENDHLSL
        }
    }
    FallBack Off
}
