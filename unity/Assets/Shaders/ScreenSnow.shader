// Screen-space snow: rebuilds each pixel's world position and normal from the depth texture and
// lays white over surfaces that face the sky. Drawn as a full-screen triangle, alpha-blended.
Shader "LetItSnow/ScreenSnow"
{
    Properties
    {
        _SrcB ("Src blend", Float) = 5    // SrcAlpha; One for the half-resolution buffer
        _DstB ("Dst blend", Float) = 10   // OneMinusSrcAlpha; Zero for the half-resolution buffer
    }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" }
        Pass
        {
            Name "ScreenSnow"
            ZTest Always ZWrite Off Cull Off
            Blend [_SrcB] [_DstB]

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"

            float  _Coverage;      // 0..1 overall amount
            float4 _SnowColor;
            float  _UpStart, _UpEnd; // normal.y range where snow starts / is full
            float  _MaxDistance;   // fade out snow beyond this camera distance (m)
            TEXTURE2D(_SnowOcc); SAMPLER(sampler_SnowOcc);   // height of the first surface seen from the sky
            float4 _SnowOccRect;     // xy = world x/z of the map's corner, z = size, w = 1 when valid
            float _BlowIn;           // how far snow is blown in under cover (world units)
            float _SunMelt; float _Snowfall; float _SnowNow; // fresh snow per second; A channel = time it was rebuilt
            // _SunMelt: 0..1, how much less snow stays on sun-facing slopes
            float _Solid;            // 1, or more with 3D snow: the overlay is opaque instead of see-through
            float _DebugView;        // 0 off, 1 = red: roof blanket used, blue: covered (no sky), green: inside a house

            // 1 when nothing is above point p (+ offset) in the sky map, 0 when covered
            float Open(float3 p, float2 off)
            {
                float2 uv = (p.xz + off - _SnowOccRect.xy) / _SnowOccRect.z;
                float top = SAMPLE_TEXTURE2D_LOD(_SnowOcc, sampler_SnowOcc, uv, 0).r;
                return 1 - smoothstep(1.0, 2.0, top - p.y);
            }

            float4 _PrintPos[96];    // footprints (0-31 hers, 32-63 your trail, 64-95 where her body rests now): world xyz, time pressed
            float4 _PrintShape[96];
            float _PrintCount, _SnowWarmCount;
            TEXTURE2D(_SnowTrail); SAMPLER(sampler_SnowTrail);   // when each spot was trodden by you
            float4 _SnowTrailRect;
            float _SnowTrailSize;   // texels per side  // forward xz, half length, half width

            // 0 inside one of her footprints (until fresh snow fills it), 1 elsewhere
            float4 _SnowClear[32]; float _SnowClearCount;   // leylines: no snow over them
            float PrintFree(float3 p)
            {
                float k = 1;
                [loop] for (int lc = 0; lc < (int)_SnowClearCount; lc++)
                {
                    float4 L = _SnowClear[lc];
                    if (p.y < L.y + 0.4 && p.y > L.y - L.w - 4) k = min(k, smoothstep(1.0, 1.4, distance(p.xz, L.xz) / L.w));   // up to its top only: a roof above keeps its snow
                }
                [loop] for (int j = 0; j < (int)_PrintCount; j++)   // only the slots in use
                {
                    float4 a = _PrintPos[j], s = _PrintShape[j];
                    float2 d = p.xz - a.xz;
                    bool yours = s.w < 0;   // your own small prints: a dent that keeps some of the thin cover
                    float u = dot(d, s.xy) / s.z, v = dot(d, float2(-s.y, s.x)) / abs(s.w);
                    float r = u * u + v * v;
                    if (r < 2.2 && abs(p.y - a.y) < (yours ? 0.5 : s.z * 0.6))
                    {
                        float filled = max(saturate((_SnowNow - a.w) * _Snowfall), 1 - saturate((_SnowNow - a.w) / 0.4));   // pressed away in 0.4 s, not at once
                        float pk = yours ? lerp(0.2, 1, smoothstep(0.3, 1.6, r)) : max(smoothstep(0.4, 2.2, r), 0);
                        k = min(k, lerp(pk, 1, filled));
                    }
                }
                // your trodden path: 20 % of the snow stays, fresh snow fills it in
                float2 tuv = (p.xz - _SnowTrailRect.xy) / _SnowTrailRect.z;
                if (_SnowTrailRect.w > 0.5 && all(tuv > 0) && all(tuv < 1))
                {
                    // her presses (body, blasts) clear the thin cover too: 3x3 taps 0.5 units apart, averaged,
                    // for a soft rim (your path only presses the 3D snow; the thin cover stays)
                    // the map holds times (point-sampled): work out the cover at the 4 texels around, blend those
                    // smoothly (bilinear), at 4 spots 0.5 units apart - a soft rim with no square steps
                    float sum = 0;
                    float2 tsz = float2(_SnowTrailSize, 1.0 / _SnowTrailSize);
                    [unroll] for (int q = 0; q < 4; q++)
                    {
                        float2 quv = tuv + (float2(q & 1, q >> 1) - 0.5) * (0.5 / _SnowTrailRect.z);
                        float2 tp = quv * tsz.x - 0.5, f = frac(tp), base = (floor(tp) + 0.5) * tsz.y;
                        float c4[4];
                        [unroll] for (int m = 0; m < 4; m++)
                        {
                            float t = SAMPLE_TEXTURE2D_LOD(_SnowTrail, sampler_SnowTrail, base + float2(m & 1, m >> 1) * tsz.y, 0).r;
                            c4[m] = t > 5e5 ? max(saturate((_SnowNow - (t - 1e6)) * _Snowfall), 1 - saturate((_SnowNow - (t - 1e6)) / 0.4)) : 1;
                        }
                        sum += lerp(lerp(c4[0], c4[1], f.x), lerp(c4[2], c4[3], f.x), f.y);
                    }
                    k = min(k, smoothstep(0, 1, sum / 4));
                }
                return k;
            }

            TEXTURE2D(_SnowGround); SAMPLER(sampler_SnowGround);  // r = ground height, g = precomputed openness there
            TEXTURE2D(_SnowCover); SAMPLER(sampler_SnowCover);    // r = snow cover there (fades), g = share of open sky


            float _SnowAirC;
        float _SnowSun;             // 0..1 strength of the real sun (0 at night: the moon melts nothing)            // outdoor air (°C) from RealityCheck
        float _FloodY, _FloodIce;   // water level (world y, -1e6 = none); 1 when it has frozen over

        // lamps, torches, the light orb: point lights near you, passed in by LetItSnow (xyz pos, w range; rgb colour x intensity)
        float4 _SnowLightPos[16];
        float4 _SnowLightCol[16];
        float _SnowLightCount;

        // Glitter: rare sparkling crystals, in sun, moonlight (ambient) and lamp light; the cells grow in steps
        // with distance so far snow still sparkles instead of shimmering away below a pixel.
        float GlitterHash(float2 p) { return frac(sin(dot(p, float2(127.1, 311.7))) * 43758.5453); }
        float Glitter(float3 p, float3 n, float3 ldir, float lightLum)
        {
            float dist = length(p - _WorldSpaceCameraPos);
            float scale = exp2(floor(log2(max(1, dist / 4))));
            float g = step(0.995, GlitterHash(floor(p.xz * 40 / scale) + scale * 17.0));
            return g * lightLum;
        }

        half3 SnowLamps(float3 p, float3 n)
        {
            half3 sum = 0;
            [loop] for (int j = 0; j < (int)_SnowLightCount; j++)
            {
                float3 d = _SnowLightPos[j].xyz - p;
                float d2 = dot(d, d), r2 = _SnowLightPos[j].w * _SnowLightPos[j].w;
                float att = saturate(1 - d2 / r2); att *= att;
                sum += _SnowLightCol[j].rgb * att * (0.35 + 0.65 * saturate(dot(n, d * rsqrt(max(d2, 1e-4)))));   // snow scatters: lit a little from any side
            }
            return sum;
        }
            float4 _SnowWarm[16];        // her warmed air: centre, radius (units)
            float _SnowWarmC[16];        // warming at her (°C)
            // 1 = snow keeps, 0 = melted: the local air (outdoor + her warmth, falling off with distance) above +0.5 °C melts it
            float Keep(float3 p, float3 n)
            {
                float t = _SnowAirC;
                [loop] for (int w = 0; w < (int)_SnowWarmCount; w++)   // only the warm spots there are
                {
                    float d = distance(p, _SnowWarm[w].xyz) / _SnowWarm[w].w;
                    t += _SnowWarmC[w] / (1 + d * d);
                }
                // sunshine warms the surfaces facing it: melting starts on the sunny side
                Light Ls = GetMainLight();
                t += 3 * saturate(dot(n, Ls.direction)) * _SnowSun;
                return saturate(1 - (t - 0.5) / 2);
            }

            TEXTURE2D(_SnowCharMask); SAMPLER(sampler_SnowCharMask); // 1 = character pixel

            struct V { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; };

            V Vert(uint id : SV_VertexID)
            {
                V o;
                o.pos = GetFullScreenTriangleVertexPosition(id);
                o.uv = GetFullScreenTriangleTexCoord(id);
                return o;
            }

            float3 WorldAt(float2 uv)
            {
                float d = SampleSceneDepth(uv);
            #if !UNITY_REVERSED_Z
                d = lerp(UNITY_NEAR_CLIP_VALUE, 1, d);
            #endif
                return ComputeWorldSpacePosition(uv, d, UNITY_MATRIX_I_VP);
            }

            float3 NormalAt(float2 uv)
            {
                float2 px = _ScreenSize.zw;
                float3 c = WorldAt(uv);
                float3 l = WorldAt(uv - float2(px.x, 0)), r = WorldAt(uv + float2(px.x, 0));
                float3 b = WorldAt(uv - float2(0, px.y)), t = WorldAt(uv + float2(0, px.y));
                float3 dx = length(r - c) < length(c - l) ? r - c : c - l;
                float3 dy = length(t - c) < length(c - b) ? t - c : c - b;
                float3 n = normalize(cross(dy, dx));
                return dot(n, _WorldSpaceCameraPos - c) < 0 ? -n : n;
            }

            half4 Frag(V i) : SV_Target
            {
                float raw = SampleSceneDepth(i.uv);
            #if UNITY_REVERSED_Z
                if (raw < 1e-7) return 0;          // sky
            #else
                if (raw > 1 - 1e-7) return 0;
            #endif
                float2 px = _ScreenSize.zw;
                float3 c = WorldAt(i.uv);
                if (distance(c, _WorldSpaceCameraPos) > _MaxDistance) return 0;
                float3 l = WorldAt(i.uv - float2(px.x, 0)), r = WorldAt(i.uv + float2(px.x, 0));
                float3 b = WorldAt(i.uv - float2(0, px.y)), t = WorldAt(i.uv + float2(0, px.y));
                // the closer neighbour on each axis avoids smearing normals across edges
                float3 dx = length(r - c) < length(c - l) ? r - c : c - l;
                float3 dy = length(t - c) < length(c - b) ? t - c : c - b;
                float3 n = normalize(cross(dy, dx));
                if (dot(n, _WorldSpaceCameraPos - c) < 0) n = -n;
                // depth edge (both neighbours on an axis jump away): the normal is unreliable there
                float jump = 0.01 * distance(c, _WorldSpaceCameraPos) + 0.02;
                // a flat surface at a grazing angle also has big steps, but evenly spaced: only an uneven jump is an edge
                float3 ax = r - c, bx = c - l, ay = t - c, by = c - b;
                if ((min(length(ax), length(bx)) > jump && length(ax - bx) > 0.5 * max(length(ax), length(bx)))
                 || (min(length(ay), length(by)) > jump && length(ay - by) > 0.5 * max(length(ay), length(by)))) return 0;

                float cm = SAMPLE_TEXTURE2D(_SnowCharMask, sampler_SnowCharMask, i.uv).r;
                if (cm > 0.75) return 0;                 // characters, items
                bool isWall = cm > 0.25;                 // walls: no roof blanket
                // Depth precision noise on upright walls makes the 1-px normal tilt up in rows (dashed stripes).
                // A normal over a wider baseline (3 px) is much steadier; snow needs both to face up.
                float3 n3;
                {
                    float3 l3 = WorldAt(i.uv - float2(px.x * 3, 0)), r3 = WorldAt(i.uv + float2(px.x * 3, 0));
                    float3 b3 = WorldAt(i.uv - float2(0, px.y * 3)), t3 = WorldAt(i.uv + float2(0, px.y * 3));
                    float3 dx3 = length(r3 - c) < length(c - l3) ? r3 - c : c - l3;
                    float3 dy3 = length(t3 - c) < length(c - b3) ? t3 - c : c - b3;
                    n3 = normalize(cross(dy3, dx3));
                    if (dot(n3, _WorldSpaceCameraPos - c) < 0) n3 = -n3;
                }
                float ny = min(n.y, n3.y);
                // Far away (roofs beyond the sky map): roof tiles are a pixel or two, so the 1-3 px normal flips
                // between tread and riser every frame. A normal over a wide baseline sees the roof's slope instead.
                float camD = distance(c, _WorldSpaceCameraPos);
                if (camD > 30 && ny > _UpStart - 0.3)   // only near the snow / no-snow band
                {
                    float sp = clamp(camD / 12, 4, 16);
                    float3 lL = WorldAt(i.uv - float2(px.x * sp, 0)), rL = WorldAt(i.uv + float2(px.x * sp, 0));
                    float3 bL = WorldAt(i.uv - float2(0, px.y * sp)), tL = WorldAt(i.uv + float2(0, px.y * sp));
                    float3 dxL = length(rL - c) < length(c - lL) ? rL - c : c - lL;
                    float3 dyL = length(tL - c) < length(c - bL) ? tL - c : c - bL;
                    float3 nL = normalize(cross(dyL, dxL));
                    if (dot(nL, _WorldSpaceCameraPos - c) < 0) nL = -nL;
                    ny = lerp(ny, nL.y, saturate((camD - 30) / 30));
                }
                float up = smoothstep(_UpStart, _UpEnd, ny);
                // A rough stone wall or steep bank: its bumps face up over a few pixels only. Snow only where the
                // surface is also level over a wider span (8 px) - roofs get their own blanket normal further down.
                if (up > 0)
                {
                    float3 lW = WorldAt(i.uv - float2(px.x * 8, 0)), rW = WorldAt(i.uv + float2(px.x * 8, 0));
                    float3 bW = WorldAt(i.uv - float2(0, px.y * 8)), tW = WorldAt(i.uv + float2(0, px.y * 8));
                    float3 dxW = length(rW - c) < length(c - lW) ? rW - c : c - lW;
                    float3 dyW = length(tW - c) < length(c - bW) ? tW - c : c - bW;
                    float3 nW = normalize(cross(dyW, dxW));
                    up *= smoothstep(0.7, 0.88, abs(nW.y));
                }
                float3 ln = n;           // normal used for lighting the snow
                float blanket = 0, covered = 0;
                if (_SnowOccRect.w > 0)
                {
                    float2 ouv = (c.xz - _SnowOccRect.xy) / _SnowOccRect.z;
                    if (all(ouv > 0) && all(ouv < 1))
                    {
                        // Snow is blown in under cover: count how much open sky is around this point
                        // (here, and on two rings), so it thins out gradually under eaves and trees.
                        // inside a house (roof above a house floor): no snow at all
                        float4 here4 = SAMPLE_TEXTURE2D_LOD(_SnowOcc, sampler_SnowOcc, ouv, 0);
                        float3 here = here4.rgb;
                        // rebuilt (respawned) buildings and trees: bare until fresh snow falls
                        float freshK = saturate((_SnowNow - here4.a) * _Snowfall);
                        if (here4.a > -1e5 && c.y > here.r - 1.5) { if (freshK <= 0) return 0; }
                        else freshK = 1;
                        if (here.g > 0.5 && here.r - c.y > 1.5)
                            return _DebugView > 0.5 ? half4(0, 1, 0, 0.6) : 0;
                        // how open the sky is around this point: precomputed for the ground and the top surface,
                        // worked out live only for things in between (sills, steps, low walls)
                        // ground height (float map) and the snow cover (half-float map: always smoothly filtered)
                        float2 gr = float2(SAMPLE_TEXTURE2D_LOD(_SnowGround, sampler_SnowGround, ouv, 0).r,
                                           SAMPLE_TEXTURE2D_LOD(_SnowCover, sampler_SnowCover, ouv, 0).r);
                        float o;
                        if (abs(c.y - gr.r) < 0.4) o = gr.g;
                        else if (c.y > here.r - 0.4) o = 1;
                        else
                        {
                            float open = Open(c, float2(0, 0)) * 4;
                            float wsum = 4;
                            [loop] for (int k = 0; k < 8; k++)
                            {
                                float ang = k * 0.7854;
                                float2 d = float2(cos(ang), sin(ang));
                                open += Open(c, d * _BlowIn * 0.5) * 1.5 + Open(c, d * _BlowIn);
                                wsum += 2.5;
                            }
                            o = smoothstep(0.0, 0.5, open / wsum);
                        }
                        // On the top surface (roofs), use the smooth slope of the sky map instead of the
                        // pixel normal: snow lies over roof tiles as one blanket, not just on their lips.
                        float topHere = here.r;
                        // roofs only
                        // only the tile layer itself: a window or beam half a metre under the roof stays out
                        if (!isWall && here.b > 0.5 && topHere - c.y < 0.6 && c.y - topHere < 1.2)
                        {
                            float e = _SnowOccRect.z / 256.0;
                            float hx = SAMPLE_TEXTURE2D_LOD(_SnowOcc, sampler_SnowOcc, ouv + float2(1.0 / 256, 0), 0).r
                                     - SAMPLE_TEXTURE2D_LOD(_SnowOcc, sampler_SnowOcc, ouv - float2(1.0 / 256, 0), 0).r;
                            float hz = SAMPLE_TEXTURE2D_LOD(_SnowOcc, sampler_SnowOcc, ouv + float2(0, 1.0 / 256), 0).r
                                     - SAMPLE_TEXTURE2D_LOD(_SnowOcc, sampler_SnowOcc, ouv - float2(0, 1.0 / 256), 0).r;
                            float3 sn = normalize(float3(-hx, 2 * e, -hz));
                            float bu = smoothstep(_UpStart, _UpEnd, sn.y);
                            // An upright face gets the blanket only if a tile tread (facing up) lies just below
                            // it on screen: true for tile risers, false for eave beams, wall tops, dormer gables.
                            // facing down (eave and dormer undersides): never; upright: only tile risers
                            bool ok = n.y >= 0.3 && dot(n, sn) > 0.6 && dot(n3, sn) > 0.6;   // tile treads follow the roof slope; window frames don't
                            // a tile riser faces down the slope; a gable wall faces sideways to it
                            bool downslope = length(sn.xz) > 0.15 && length(n3.xz) > 0.1
                                && dot(normalize(n3.xz), normalize(sn.xz)) > 0.7;
                            if (!ok && downslope && n.y > -0.1 && n3.y > -0.1)
                            {
                                // screen direction that goes down in the world (uv flips differ per platform)
                                float dn = WorldAt(i.uv - float2(0, px.y * 4)).y < c.y ? -1 : 1;
                                // the tread must follow the roof slope and sit right next to this point in the world
                                // (a round window frame's top faces up too, but not along the roof)
                                [unroll] for (int s2 = 1; s2 <= 3; s2++)
                                {
                                    float2 tuv = i.uv + float2(0, dn * px.y * 4 * s2);
                                    float3 tn = NormalAt(tuv);
                                    float3 tp = WorldAt(tuv);
                                    ok = ok || (tn.y > 0.3 && dot(tn, sn) > 0.85 && distance(tp, c) < 0.4);
                                }
                            }
                            if (ok && abs(hx) < 4 * e && abs(hz) < 4 * e && bu > up)   // not across a wall edge
                            {
                                // fades in over the outer 15 % of the sky map: no hard switch from the patchy far
                                // look to the full blanket as the map follows you
                                // by distance from you (the map itself jumps as it follows you; you never get nearer
                                // than 32 units to its edge): full blanket within 20 units, the far look from 32
                                float2 dc = abs(c.xz - _WorldSpaceCameraPos.xz);
                                float bw = 1 - smoothstep(20.0, 32.0, max(dc.x, dc.y));
                                up = lerp(up, bu, bw); ln = normalize(lerp(ln, sn, bw)); blanket = bw;
                            }
                        }
                        // Grass and small things without colliders stand a little above the mapped ground:
                        // snow only at their foot, the blades stick out green.
                        float above = c.y - here.r;
                        up *= 1 - smoothstep(0.15, 0.5, above) * (1 - smoothstep(1.2, 1.6, above));
                        covered = 1 - o;
                        // soft, wavy edge instead of the map's blocky steps: a little world-space noise, then a wide ramp
                        {
                            float2 q = c.xz * 0.35, fq = floor(q), wq = frac(q); wq = wq * wq * (3 - 2 * wq);
                            float vn = lerp(lerp(GlitterHash(fq), GlitterHash(fq + float2(1, 0)), wq.x),
                                            lerp(GlitterHash(fq + float2(0, 1)), GlitterHash(fq + 1), wq.x), wq.y);
                            o = smoothstep(0.08, 0.6, o + (vn - 0.5) * 0.3);
                        }
                        up *= o * freshK;
                    }
                }
                float dist = distance(c, _WorldSpaceCameraPos);
                float a = saturate(up * _Coverage * _Solid) * saturate((_MaxDistance - dist) / (_MaxDistance * 0.2));
                if (_DebugView > 0.5) return half4(blanket, 0, covered, 0.6);
                if (a <= 0.001) return 0;
                a *= PrintFree(c) * Keep(c, ln);   // her footprints: only for pixels that would get snow
                if (c.y < _FloodY - 0.02 && _FloodIce < 0.5) a = 0;   // under open water: no snow

                Light L = GetMainLight();
                // sunny side melts: less snow the more the surface faces the sun (scaled by sun strength)
                float sun = saturate(dot(ln, L.direction)) * _SnowSun;
                a *= 1 - _SunMelt * sun;
                half3 lit = max(SampleSH(ln) + L.color * saturate(dot(ln, L.direction)), 0.45 * Luminance(L.color) + 0.25) + SnowLamps(c, ln);
                float g = Glitter(c, ln, L.direction, Luminance(L.color) * saturate(dot(ln, L.direction)) + 0.6 * Luminance(SnowLamps(c, ln)) + 0.4 * Luminance(SampleSH(ln)));
                return half4(_SnowColor.rgb * lit + g * 0.6 * step(0.5, a), a * _SnowColor.a);
            }
            ENDHLSL
        }

        // Pass 1: puts the half-resolution snow on screen. Each pixel takes the four nearest half-res texels,
        // weighted by how close their depth is to its own, so snow does not bleed over edges (roof against sky).
        Pass
        {
            Name "Upsample"
            ZTest Always ZWrite Off Cull Off
            Blend SrcAlpha OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
            TEXTURE2D(_SnowHalf); SAMPLER(sampler_point_clamp);
            float4 _SnowHalfSize;   // width, height, 1/width, 1/height

            struct V { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; };
            V Vert(uint id : SV_VertexID)
            {
                V o;
                o.pos = GetFullScreenTriangleVertexPosition(id);
                o.uv = GetFullScreenTriangleTexCoord(id);
                return o;
            }

            half4 Frag(V i) : SV_Target
            {
                float d0 = LinearEyeDepth(SampleSceneDepth(i.uv), _ZBufferParams);
                float2 t = i.uv * _SnowHalfSize.xy - 0.5;
                float2 b = floor(t), f = t - b;
                float3 rgb = 0; float a = 0, wsum = 0;
                [unroll] for (int k = 0; k < 4; k++)
                {
                    float2 o = float2(k & 1, k >> 1);
                    float2 tuv = (b + o + 0.5) * _SnowHalfSize.zw;
                    float bw = (o.x > 0 ? f.x : 1 - f.x) * (o.y > 0 ? f.y : 1 - f.y);
                    float dz = LinearEyeDepth(SampleSceneDepth(tuv), _ZBufferParams);
                    float w = bw / (1e-3 + abs(dz - d0) / max(d0, 1e-3) * 50);
                    half4 s = SAMPLE_TEXTURE2D_LOD(_SnowHalf, sampler_point_clamp, tuv, 0);
                    rgb += s.rgb * s.a * w; a += s.a * w; wsum += w;
                }
                if (a <= 1e-4) return 0;
                return half4(rgb / a, a / wsum);
            }
            ENDHLSL
        }
    }
}
