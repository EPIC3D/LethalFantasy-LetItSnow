// 3D snow: a flat grid laid over the sky map (_SnowOcc). Each vertex is lifted onto the top surface the sky
// sees (ground, roofs) plus the snow depth; where there is no snow (footprints, rebuilt houses, steep slopes,
// map border) it sinks just under the surface and is hidden. Triangles across a wall edge are cut away.
Shader "LetItSnow/SnowLayer"
{
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Opaque" "Queue" = "Geometry+10" }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

        TEXTURE2D(_SnowOcc); SAMPLER(sampler_SnowOcc);
        float4 _SnowOccRect;     // xy = world x/z of the map corner, z = size, w = 1 when valid
        float _SnowDepth;        // full snow thickness (world units)
        float _Coverage, _SunMelt, _Snowfall, _SnowNow;
        float4 _SnowColor;
        float2 _WindDir;         // xz, the way the wind blows (drifts pile up in front of walls, lee side is scoured)
        float _DriftAmount;      // 0 = flat, 1 = strong drifts
        float4 _PrintPos[96];    // footprints (0-31 hers, 32-63 your trail, 64-95 where her body rests now): world xyz, time pressed
        float4 _PrintShape[96];
            float _PrintCount, _SnowWarmCount;
            TEXTURE2D(_SnowTrail); SAMPLER(sampler_SnowTrail);   // when each spot was trodden by you
            float4 _SnowTrailRect;  // forward xz, half length, half width

        struct A { float4 pos : POSITION; float2 uv : TEXCOORD0; };
        struct V { float4 pos : SV_POSITION; float3 n : TEXCOORD0; float3 wp : TEXCOORD1; float cut : TEXCOORD2; float2 hv : TEXCOORD3; float amt : TEXCOORD4; };

        TEXTURE2D(_SnowGround); SAMPLER(sampler_SnowGround);   // r = ground height, g = blown-in openness
        TEXTURE2D(_SnowCover); SAMPLER(sampler_SnowCover);     // r = snow cover (fades), g = share of open sky

        // The surface the snow lies on, and how much of it: the top surface the sky sees - or, under eaves
        // and trees (not inside a house), the ground below, with a thinner blown-in layer.
        // Returns (height, amount scale, interior, roof) packed as the map's channels; .a stays the rebuild time.

        float _SnowAirC;
        float _SnowSun;             // 0..1 strength of the real sun (0 at night: the moon melts nothing)            // outdoor air (°C) from RealityCheck
        float _FloodY, _FloodIce;   // water level (world y, -1e6 = none); 1 when it has frozen over

        // lamps, torches, the light orb: point lights near you, passed in by LetItSnow (xyz pos, w range; rgb colour x intensity)
        float4 _SnowLightPos[16];
        float4 _SnowLightCol[16];
        float _SnowLightCount;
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

        float VHash(float2 p) { return frac(sin(dot(p, float2(127.1, 311.7))) * 43758.5453); }
        float VNoise(float2 p)
        {
            float2 i = floor(p), f = frac(p);
            f = f * f * (3 - 2 * f);
            return lerp(lerp(VHash(i), VHash(i + float2(1, 0)), f.x), lerp(VHash(i + float2(0, 1)), VHash(i + 1), f.x), f.y);
        }

        // Wind drifts: an obstacle a little downwind (the wind runs into a wall here) piles the snow up;
        // one a little upwind (we are in its lee) leaves less. Both fade over 3 units.
        float Drift(float2 uv, float y)
        {
            float cellUv = 1.0 / 256, cell = _SnowOccRect.z / 256;
            float up = 0, lee = 0;
            [unroll] for (int s = 1; s <= 6; s++)
            {
                float2 o = _WindDir * (s * cellUv);
                float w = 1 - (s - 1) / 6.0;
                float hd = SAMPLE_TEXTURE2D_LOD(_SnowOcc, sampler_SnowOcc, uv + o, 0).r;
                float hu = SAMPLE_TEXTURE2D_LOD(_SnowOcc, sampler_SnowOcc, uv - o, 0).r;
                up = max(up, (hd - y > 0.6 ? 1 : 0) * w);
                lee = max(lee, (hu - y > 0.6 ? 1 : 0) * w);
            }
            return 1 + _DriftAmount * (1.5 * up - 0.6 * lee);
        }

        float4 Occ(float2 uv)
        {
            float4 h = SAMPLE_TEXTURE2D_LOD(_SnowOcc, sampler_SnowOcc, uv, 0);
            float4 g = SAMPLE_TEXTURE2D_LOD(_SnowGround, sampler_SnowGround, uv, 0);
            float interior = h.g;   // read before h.g is reused (one texture read less per call)
            h.g = g.a > 0 ? g.a : 1;   // reused: amount scale (a = roads: half depth; 0 = not set)
            bool roofTop = h.b > 0.5;
            if (interior < 0.5 && h.r - g.r > 1.0 && g.r > -1e5)
            {
                h.r = g.r; h.g *= saturate(SAMPLE_TEXTURE2D_LOD(_SnowCover, sampler_SnowCover, uv, 0).g * 1.3); roofTop = false;   // depth follows the share of open sky
            }
            if (roofTop) h.g = -1;   // roofs: no 3D layer (the screen-space blanket covers them)
            return h;
        }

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
                if (s.w < 0) continue;   // your small prints: the trail map already presses the 3D snow
                float2 d = p.xz - a.xz;
                float u = dot(d, s.xy) / s.z, v = dot(d, float2(-s.y, s.x)) / s.w;
                float r = u * u + v * v;
                if (r < 2.2 && abs(p.y - a.y) < s.z * 0.6)
                    k = min(k, lerp(max(smoothstep(0.4, 2.2, r), 0), 1, max(saturate((_SnowNow - a.w) * _Snowfall), 1 - saturate((_SnowNow - a.w) / 0.4))));
            }
            // your trodden path: 20 % of the snow stays, fresh snow fills it in
            float2 tuv = (p.xz - _SnowTrailRect.xy) / _SnowTrailRect.z;
            if (_SnowTrailRect.w > 0.5 && all(tuv > 0) && all(tuv < 1))
            {
                // 5x5 taps 0.4 units apart, averaged: a press (her body, a blast, your path) gets a soft rim
                // about a metre wide instead of the map's square cells
                float st = 0.15 / _SnowTrailRect.z, sum = 0;   // tight: a narrow path keeps its depth (wide taps averaged it away)
                [unroll] for (int ty = -2; ty <= 2; ty++)
                [unroll] for (int tx = -2; tx <= 2; tx++)
                {
                    float t = SAMPLE_TEXTURE2D_LOD(_SnowTrail, sampler_SnowTrail, tuv + float2(tx, ty) * st, 0).r;
                    // > 5e5: pressed by her body (time + 1e6): pushed away completely; else your path keeps 20 %
                    float full = t > 5e5 ? 1 : 0;
                    t -= full * 1e6;
                    sum += t > -1e5 ? lerp(0.06 * (1 - full), 1, max(saturate((_SnowNow - t) * _Snowfall), 1 - saturate((_SnowNow - t) / 0.4))) : 1;
                }
                k = min(k, smoothstep(0, 1, sum / 25));
            }
            return k;
        }

        V Vert(A i)
        {
            V o;
            float2 uv = i.uv;
            float e = 1.0 / 256;
            float4 h = Occ(uv);
            float4 ol = Occ(uv - float2(e, 0)), or_ = Occ(uv + float2(e, 0));
            float4 ob = Occ(uv - float2(0, e)), ot = Occ(uv + float2(0, e));
            float hl = ol.r, hr = or_.r, hb = ob.r, ht = ot.r;
            // the two diagonal neighbours the triangles also connect to (corners of objects, tree roots)
            float4 od1 = Occ(uv + float2(e, -e)), od2 = Occ(uv + float2(-e, e));
            float cell = _SnowOccRect.z / 256;
            float lowest = min(min(hl, hr), min(hb, ht));
            // Something narrow sticks up (posts, board legs, crates: at most one neighbour as high): the vertex
            // comes down to the snow around it, so the snow just drifts up against it.
            int highN = (hl > h.r - 0.3) + (hr > h.r - 0.3) + (hb > h.r - 0.3) + (ht > h.r - 0.3);
            if (h.r - lowest > 0.25 && highN <= 1)
            {
                float sum = 0, cnt = 0;
                if (hl < h.r - 0.3) { sum += hl; cnt++; }
                if (hr < h.r - 0.3) { sum += hr; cnt++; }
                if (hb < h.r - 0.3) { sum += hb; cnt++; }
                if (ht < h.r - 0.3) { sum += ht; cnt++; }
                h.r = sum / max(cnt, 1) + 0.05;
                lowest = min(lowest, h.r);
            }
            // slope from the neighbours on the same surface (a wall drop next to it does not tilt the snow)
            float sl = abs(hl - h.r) > 0.45 ? h.r : hl, sr = abs(hr - h.r) > 0.45 ? h.r : hr;
            float sb = abs(hb - h.r) > 0.45 ? h.r : hb, st = abs(ht - h.r) > 0.45 ? h.r : ht;
            float3 n = normalize(float3(sl - sr, 2 * cell, sb - st));

            float3 p = float3(_SnowOccRect.x + uv.x * _SnowOccRect.z, h.r, _SnowOccRect.y + uv.y * _SnowOccRect.z);
            // under open water the snow has melted; on ice it lies on top of the ice
            bool drowned = h.r < _FloodY - 0.02 && _FloodIce < 0.5;
            if (h.r < _FloodY && _FloodIce > 0.5) p.y = _FloodY;
            float amount = _Coverage * smoothstep(0.45, 0.75, n.y);                       // steep slopes shed it
            // uneven surface: soft, wide undulations, and wind drifts against walls
            amount *= 0.75 + 0.5 * VNoise(p.xz * 0.35) * (0.6 + 0.4 * VNoise(p.xz * 1.3));
            amount *= Drift(uv, h.r);
            amount *= saturate(h.g);                                                               // thinner where blown in (already softened on the CPU)
            if (h.a > -1e5) amount *= saturate((_SnowNow - h.a) * _Snowfall);           // rebuilt: bare until it snows
            amount *= PrintFree(p) * Keep(p, n);
            if (drowned) amount = 0;
            float edge = min(min(uv.x, 1 - uv.x), min(uv.y, 1 - uv.y));
            amount *= smoothstep(0.0, 0.08, edge);                                       // fade out at the map border
            Light L = GetMainLight();
            amount *= 1 - _SunMelt * saturate(dot(n, L.direction)) * _SnowSun;
            // the top edge of a drop (roof eave, wall top, steep bank): the sheet tapers down to the surface
            // there, so its side is closed instead of an open slab edge
            if (h.r - min(lowest, min(od1.r, od2.r)) > 0.45) amount = 0;
            // the foot of a wall or of a house (its roof cells carry no layer): the sheet also comes down to the
            // ground there, so its side never shows - the cells' half-unit gap to the wall would let you see under
            float highest = max(max(max(hl, hr), max(hb, ht)), max(od1.r, od2.r));
            if (highest - h.r > 0.45 || min(min(min(ol.g, or_.g), min(ob.g, ot.g)), min(od1.g, od2.g)) < 0) amount = 0;
            bool cut = h.r < -1e5 || _SnowOccRect.w < 0.5 || h.g < 0;   // (the wall slivers were the 2D snow: the taper at drops stays)   // diagonals are 1.4x farther   // next to a cliff/rock face: no slivers down it

            // no snow: tuck the vertex just under the surface so nothing z-fights
            // thin blown-in snow is still a snow surface (a few cm), only a share of sky that is nearly zero leaves
            // the ground bare - otherwise the see-through overlay alone shows there and looks different
            // far away the depth buffer is coarse: the thin sheet sits a little higher (and the hidden one lower)
            // so the ground never pokes through it when the camera shakes
            float zf = 0.0015 * distance(p, _WorldSpaceCameraPos);
            p.y += lerp(-0.08 - zf, max(_SnowDepth * amount, 0.03 + zf), saturate(amount * 80));
            o.cut = cut ? 1 : 0;
            o.amt = amount;
            // height and its square, interpolated: inside a triangle that spans a drop (wall, eave) their
            // variance is large, and the fragment drops it - only that triangle, nothing around it
            float rel = h.r - _WorldSpaceCameraPos.y;
            o.hv = float2(rel, rel * rel);
            o.pos = TransformWorldToHClip(p);
            o.n = n;
            o.wp = p;
            return o;
        }
                // the snow's edge: thinning snow breaks up into ragged, rounded patches instead of the map's blocky cells
        float FringeA(V i) { return saturate((saturate(i.amt * 12) - (0.1 + 0.8 * VNoise(i.wp.xz * 0.9) * (0.7 + 0.3 * VNoise(i.wp.xz * 4.1)))) * 3); }
        void Fringe(V i) { clip(FringeA(i) - 0.5); }   // depth/normals: only where the sheet is visibly solid
        ENDHLSL

        Pass
        {
            Name "SnowLayer"
            Tags { "LightMode" = "UniversalForward" }
            ZWrite On Cull Off
            Blend SrcAlpha OneMinusSrcAlpha   // the edge fades out (drawn after the ground)
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT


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
            float Hash(float2 p) { return frac(sin(dot(p, float2(127.1, 311.7))) * 43758.5453); }
            float Noise(float2 p)
            {
                float2 i = floor(p), f = frac(p);
                f = f * f * (3 - 2 * f);
                return lerp(lerp(Hash(i), Hash(i + float2(1, 0)), f.x), lerp(Hash(i + float2(0, 1)), Hash(i + 1), f.x), f.y);
            }

            half4 Frag(V i) : SV_Target
            {
                clip(0.001 - i.cut);
                clip(0.06 - (i.hv.y - i.hv.x * i.hv.x)); float fa = FringeA(i); clip(fa - 0.02);
                // soft drifts: a little bump in the normal so it reads as a surface, not a projection
                float2 q = i.wp.xz * 1.7;
                float nx = Noise(q + float2(0.1, 0)) - Noise(q - float2(0.1, 0));
                float nz = Noise(q + float2(0, 0.1)) - Noise(q - float2(0, 0.1));
                // the snow's own surface (drifts, undulations) from the screen derivatives of its position
                float3 sn = normalize(cross(ddy(i.wp), ddx(i.wp)));
                if (sn.y < 0) sn = -sn;
                float3 n = normalize(normalize(lerp(normalize(i.n), sn, 0.75)) + float3(-nx, 0, -nz) * 0.4);
                Light L = GetMainLight(TransformWorldToShadowCoord(i.wp));
                float sh = lerp(0.55, 1, L.shadowAttenuation);   // snow bounces light: soft shadows, like the overlay
                half3 lit = SampleSH(n) * 0.9 + L.color * saturate(dot(n, L.direction)) * sh + SnowLamps(i.wp, n);
                lit = max(lit, 0.3 * Luminance(L.color) + 0.15);
                // glitter
                half3 lamps = SnowLamps(i.wp, n);
                float g = Glitter(i.wp, n, L.direction, Luminance(L.color) * sh * saturate(dot(n, L.direction)) + 0.6 * Luminance(lamps) + 0.4 * Luminance(SampleSH(n)));
                return half4(_SnowColor.rgb * lit + g * 0.6 * step(0.9, fa), fa);
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ZWrite On ColorMask R Cull Off
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment FragDepth
            half FragDepth(V i) : SV_Target { clip(0.001 - i.cut); clip(0.06 - (i.hv.y - i.hv.x * i.hv.x)); Fringe(i); return 0; }
            ENDHLSL
        }

        // URP renders the depth texture with this pass when SSAO or similar is on: without it the snow layer
        // is missing from the depth the screen-space snow reads, and buried things shine through it.
        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode" = "DepthNormals" }
            ZWrite On Cull Off
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment FragDN
            half4 FragDN(V i) : SV_Target { clip(0.001 - i.cut); clip(0.06 - (i.hv.y - i.hv.x * i.hv.x)); Fringe(i); return half4(normalize(i.n), 0); }
            ENDHLSL
        }
    }
}
