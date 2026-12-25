// Full-screen URP depth-projected pass (BeforeRenderingTransparents):
//   1. Multiplies the lit opaque board by Fog of War (unseen / explored / visible) and the static room light map.
//   2. Projects smooth, anti-aliased enemy vision cones (2D polar shadowmap texture), spell blast circles, hover rings,
//      and movement goal rings directly onto the 3D terrain/floor surface via _CameraDepthTexture with zero CPU meshes.
// Uses `Blend One SrcAlpha` so `Final = Out.rgb + Dst * Out.a`:
//   - With no overlay (`ovA = 0`): `Out = (0, 0, 0, k)` -> `Final = Dst * k` (exact multiplicative fog/light).
//   - With overlay `(ovCol, ovA)`: `Out = (ovCol * ovA, k * (1 - ovA))` -> `Final = lerp(Dst * k, ovCol, ovA)`.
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
            Blend One SrcAlpha

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"

            #define MAX_GPU_CONES 32
            #define CONE_RADIAL_BINS 64.0
            #define CONE_ANGULAR_BINS 72.0
            #define CONE_TEX_HEIGHT (32.0 * 72.0)

            TEXTURE2D(_AetherFog);
            TEXTURE2D(_AetherLight);
            TEXTURE2D(_AetherHeight);
            TEXTURE2D(_AetherConeMap);

            float4 _AetherBoard;         // 1 / width (m), 1 / height (m), shadow floor, unused
            float _AetherFogOn;
            float _AetherFogFloor;
            float _AetherLightOn;
            float _AetherHasHeight;

            float _AetherOverlayOn;
            float _AetherConeCount;
            float _AetherConeTime;
            float4 _AetherConePos[MAX_GPU_CONES];   // x = worldX, y = watcherGroundY, z = worldZ, w = reachMetres
            float4 _AetherConeMeta[MAX_GPU_CONES];  // x = midRad, y = halfRad, z = wary (0/1), w = emphasis

            float4 _AetherHoverRing;     // x = worldX, y = worldZ, z = outerRadiusM (0 = off), w = hostile (0/1)
            float4 _AetherGoalRing;      // x = worldX, y = worldZ, z = outerRadiusM (0 = off), w = unused
            float4 _AetherBlastRing;     // x = worldX, y = worldZ, z = radiusM (0 = off), w = unused
            float4 _AetherBlastColor;    // linear rgb, a = active

            // Crisp screen-space anti-aliased ring SDF
            half RingMask(float dist, float innerR, float outerR, float aa)
            {
                float halfW = 0.5 * (outerR - innerR);
                float midR  = 0.5 * (outerR + innerR);
                return (half)(1.0 - smoothstep(halfW - aa, halfW + aa, abs(dist - midR)));
            }

            half4 Frag(Varyings i) : SV_Target
            {
                bool fogActive = _AetherFogOn >= 0.5 || _AetherLightOn >= 0.5;
                bool ovActive  = _AetherOverlayOn >= 0.5;
                if (!fogActive && !ovActive) return half4(0, 0, 0, 1);

                float2 uv = i.texcoord;
                float rawDepth = SampleSceneDepth(uv);
                #if UNITY_REVERSED_Z
                    if (rawDepth <= 1e-6) return half4(0, 0, 0, 1);
                    float depth = rawDepth;
                #else
                    if (rawDepth >= 0.999999) return half4(0, 0, 0, 1);
                    float depth = lerp(UNITY_NEAR_CLIP_VALUE, 1, rawDepth);
                #endif

                float3 world = ComputeWorldSpacePosition(uv, depth, UNITY_MATRIX_I_VP);
                // Offscreen HeroPortraits / PaperdollStage booths sit at (-500, 0, 500..700): never darken them with _AetherFogFloor
                if (world.x < -150.0 || world.z > 150.0) return half4(0, 0, 0, 1);
                // The board lies south of the origin: row 0 is at z = 0
                float2 at = float2(world.x * _AetherBoard.x, -world.z * _AetherBoard.y);

                if (any(at < -0.02) || any(at > 1.02))
                {
                    half outK = fogActive && _AetherFogFloor > 0 ? (half)_AetherFogFloor : 1.0h;
                    return half4(0, 0, 0, outK);
                }
                float2 atClamped = saturate(at);

                half k = 1.0h;
                half seen = 1.0h;
                if (fogActive)
                {
                    half light = 1.0h;
                    if (_AetherLightOn > 0.5) light = lerp((half)_AetherBoard.z, 1.0h, SAMPLE_TEXTURE2D_LOD(_AetherLight, sampler_LinearClamp, atClamped, 0).r);
                    if (_AetherFogOn > 0.5) seen = SAMPLE_TEXTURE2D_LOD(_AetherFog, sampler_LinearClamp, atClamped, 0).r;
                    k = seen * light;
                    if (seen > 0.2h) k = max(k, 0.24h);
                    k = max(k, (half)_AetherFogFloor);
                }

                if (!ovActive || any(at < 0.0) || any(at > 1.0)) return half4(0, 0, 0, k);

                // Project floor overlays strictly onto terrain/floor (fading off character bodies, tall walls, and tree crowns)
                float groundY = _AetherHasHeight > 0.5 ? SAMPLE_TEXTURE2D_LOD(_AetherHeight, sampler_LinearClamp, atClamped, 0).r : 0.0;
                float above = world.y - groundY;
                half surfaceMask = (half)((1.0 - smoothstep(0.45, 0.95, above)) * smoothstep(-0.90, -0.20, above));
                if (surfaceMask <= 0.004h) return half4(0, 0, 0, k);

                float aa = clamp(length(fwidth(world.xz)) * 0.85, 0.015, 0.08);
                half3 ovCol = 0;
                half  ovA   = 0;

                // Linear-space palette matching Coords.Hex(..., a) under ACES tonemapping
                const half3 colBrightRed  = half3(0.79h, 0.045h, 0.018h);
                const half3 colHalfOrange = half3(0.87h, 0.285h, 0.018h);
                const half3 colAmber      = half3(1.00h, 0.355h, 0.015h);
                const half3 colGold       = half3(0.91h, 0.640h, 0.235h);
                const half3 colCrimson    = half3(0.74h, 0.100h, 0.068h);

                // 1. GPU Polar Shadowmap Vision Cones
                int coneCount = min((int)_AetherConeCount, MAX_GPU_CONES);
                if (coneCount > 0 && seen > 0.05h)
                {
                    half3 coneAccumCol = 0;
                    half  coneAccumA   = 0;
                    for (int c = 0; c < coneCount; c++)
                    {
                        float4 cp = _AetherConePos[c];
                        float2 d  = world.xz - cp.xz;
                        float dist2 = dot(d, d);
                        float reachM = max(0.5, cp.w);
                        if (dist2 > (reachM + 0.15) * (reachM + 0.15) || dist2 < 0.0004) continue;

                        float4 cm = _AetherConeMeta[c];
                        float angle = atan2(d.x, d.y);
                        float delta = angle - cm.x;
                        delta -= 6.2831853 * floor((delta + 3.14159265) / 6.2831853);
                        float halfAng = max(0.01, cm.y);
                        bool fullCircle = halfAng >= 3.135;
                        float angEdge = 1.0;
                        if (!fullCircle)
                        {
                            float angOver = abs(delta) - halfAng;
                            float distM = sqrt(dist2);
                            float angAa = aa / max(0.35, distM);
                            if (angOver > angAa) continue;
                            angEdge = 1.0 - smoothstep(-angAa, angAa, angOver);
                        }

                        float distM2 = sqrt(dist2);
                        float uNorm = saturate(distM2 / reachM);
                        float vNorm = saturate((delta + halfAng) / (2.0 * halfAng));

                        float uTex = (0.5 + uNorm * (CONE_RADIAL_BINS - 1.0)) / CONE_RADIAL_BINS;
                        float vTex = ((float)c * CONE_ANGULAR_BINS + 0.5 + vNorm * (CONE_ANGULAR_BINS - 1.0)) / CONE_TEX_HEIGHT;
                        half2 cov  = SAMPLE_TEXTURE2D_LOD(_AetherConeMap, sampler_LinearClamp, float2(uTex, vTex), 0).rg;

                        half totalCov  = cov.g * (half)angEdge * (half)(1.0 - smoothstep(reachM - aa, reachM + aa, distM2));
                        if (totalCov <= 0.01h) continue;
                        half brightCov = min(totalCov, cov.r * (half)angEdge);

                        bool wary = cm.z > 0.5;
                        half emphasis = min(1.5h, (half)cm.w);
                        half pulse = wary ? (half)(0.80 + 0.35 * sin(_AetherConeTime * 5.0)) : 1.0h;
                        half radialFade = (half)(0.55 + 0.45 * uNorm);

                        half3 dimHue = wary ? colAmber : colHalfOrange;
                        half  brightMix = saturate((brightCov - 0.35h) * 2.5h);
                        half3 fillCol = lerp(dimHue, colBrightRed, brightMix);
                        half  baseStr = lerp(0.22h, 0.34h, brightMix) * emphasis * pulse * radialFade;

                        // Smooth anti-aliased outer & obstacle-shadow rim
                        half outerRim = saturate(1.0h - abs(totalCov - 0.52h) * 3.1h) * smoothstep(0.12h, 0.45h, totalCov);
                        half innerRim = saturate(1.0h - abs(brightCov - 0.52h) * 3.4h) * smoothstep(0.65h, 0.95h, totalCov) * 0.55h;
                        half rimMask  = max(outerRim, innerRim);
                        if (!fullCircle)
                        {
                            float sideDist = (halfAng - abs(delta)) * distM2;
                            half sideRim = (half)(1.0 - smoothstep(0.015, 0.065 + aa, sideDist)) * smoothstep(0.35h, 0.75h, totalCov);
                            rimMask = max(rimMask, sideRim * 0.85h);
                        }

                        half  aFill = smoothstep(0.15h, 0.65h, totalCov) * baseStr;
                        half  aRim  = rimMask * 0.78h * emphasis;
                        half  cA    = saturate(max(aFill, aRim));
                        half3 cCol  = lerp(fillCol, brightMix > 0.45h ? colBrightRed : dimHue, saturate(aRim / max(0.01h, cA)));

                        if (cA > coneAccumA)
                        {
                            coneAccumCol = lerp(coneAccumCol, cCol, saturate(cA));
                            coneAccumA   = max(coneAccumA, cA);
                        }
                    }
                    half visMask = saturate((seen - 0.15h) * 2.2h) * surfaceMask;
                    coneAccumA *= visMask;
                    ovCol = coneAccumCol;
                    ovA   = coneAccumA;
                }

                // 2. GPU Depth-Projected Spell Blast Disc & Dual Crisp Rings
                if (_AetherBlastRing.z > 0.01)
                {
                    float bDist = length(world.xz - _AetherBlastRing.xy);
                    float bRad  = _AetherBlastRing.z;
                    if (bDist <= bRad + 0.12)
                    {
                        half discA  = (half)(1.0 - smoothstep(bRad - aa, bRad + aa, bDist)) * 0.20h;
                        half ring1  = RingMask(bDist, bRad - 0.055, bRad + 0.055, aa) * 0.95h;
                        half ring2  = bRad > 0.45 ? RingMask(bDist, bRad - 0.34, bRad - 0.14, aa) * 0.28h : 0.0h;
                        half bA     = max(discA, max(ring1, ring2)) * surfaceMask;
                        ovCol = lerp(ovCol, _AetherBlastColor.rgb, bA);
                        ovA   = saturate(ovA * (1.0h - bA) + bA);
                    }
                }

                // 3. GPU Depth-Projected Walk Goal Ring + Center Pip
                if (_AetherGoalRing.z > 0.01)
                {
                    float gDist = length(world.xz - _AetherGoalRing.xy);
                    if (gDist <= 0.65)
                    {
                        half gRing = RingMask(gDist, 0.42, 0.52, aa) * 0.95h;
                        half gPip  = (half)(1.0 - smoothstep(0.14 - aa, 0.14 + aa, gDist)) * 0.82h;
                        half gA    = max(gRing, gPip) * surfaceMask;
                        ovCol = lerp(ovCol, colGold, gA);
                        ovA   = saturate(ovA * (1.0h - gA) + gA);
                    }
                }

                // 4. GPU Depth-Projected Pointer Hover Ring
                if (_AetherHoverRing.z > 0.01)
                {
                    float hDist = length(world.xz - _AetherHoverRing.xy);
                    if (hDist <= 0.72)
                    {
                        half hA = RingMask(hDist, 0.50, 0.60, aa) * 0.92h * surfaceMask;
                        half3 hCol = _AetherHoverRing.w > 0.5 ? colCrimson : colGold;
                        ovCol = lerp(ovCol, hCol, hA);
                        ovA   = saturate(ovA * (1.0h - hA) + hA);
                    }
                }

                return half4(ovCol * ovA, k * (1.0h - ovA));
            }
            ENDHLSL
        }
    }
    FallBack Off
}
