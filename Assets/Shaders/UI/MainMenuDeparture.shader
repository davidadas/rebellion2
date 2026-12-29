Shader "Rebellion/Main Menu/Departure"
{
    Properties
    {
        [PerRendererData] _MainTex ("Starfield", 2D) = "black" {}
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "IgnoreProjector"="True" }
        Cull Off
        ZWrite Off
        ZTest [unity_GUIZTestMode]
        Blend SrcAlpha OneMinusSrcAlpha

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_local_fragment _ FLIGHT_DECK
            #pragma target 3.0
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            float4x4 _SkyRotation;
            float4x4 _JumpRotation;
            // Width and height of the camera frustum at unit depth, turn progress, jump time.
            float4 _Flight;

            struct Varyings
            {
                float4 position : SV_POSITION;
                float2 uv : TEXCOORD0;
                half4 color : COLOR;
            };

            Varyings vert(appdata_full v)
            {
                Varyings o;
                o.position = UnityObjectToClipPos(v.vertex);
                o.uv = v.texcoord.xy;
                o.color = v.color;
                return o;
            }

            float hash(float n)
            {
                float3 p = frac(n * float3(0.1031, 0.1030, 0.0973));
                p += dot(p, p.yzx + 33.33);
                return frac((p.x + p.y) * p.z);
            }

            // Periodic around the flight axis so the two ends of the sky meet.
            float cloud(float2 uv, float cells)
            {
                float2 p = float2(uv.x * cells, uv.y);
                float2 i = floor(p);
                float2 f = frac(p);
                f = f * f * (3.0 - 2.0 * f);
                float2 x = frac((i.x + float2(0, 1)) / cells) * cells + i.y * 73.0;
                return lerp(lerp(hash(x.x), hash(x.y), f.x),
                    lerp(hash(x.x + 73.0), hash(x.y + 73.0), f.x), f.y);
            }

            // Each star keeps its angular bearing as its point of light stretches into a trail.
            float streaks(float angle, float radius, float cells, float stretch, float seed, float pixel)
            {
                float cell = angle * cells;
                float id = floor(cell) + seed;
                float depth = hash(id);
                float brightness = hash(id + 31.7);
                float offset = frac(cell) - (0.16 + 0.68 * hash(id + 14.2));
                float side = abs(offset) * (6.2831853 / cells) * radius;
                float start = 0.016 + depth * 1.04;
                float front = start * (1.0 + 9.0 * stretch * stretch);
                float tail = start * (1.0 + 2.5 * stretch * stretch * stretch);
                float axial = max(tail - radius, radius - front);
                float width = (0.00032 + 0.00078 * brightness) * (1.0 + stretch * radius * 1.4);
                float d = length(float2(side, max(0.0, axial)));
                float core = 1.0 - smoothstep(max(0.0, width - pixel), width + pixel, d);
                float halo = 1.0 - smoothstep(0.0, width * 4.0 + pixel, d);
                float along = saturate((radius - tail) / (front - tail + 0.0001));
                return (core + 0.28 * halo * halo) * (0.15 + 1.45 * brightness * brightness)
                    * (1.0 + stretch * (1.5 * along - 0.48)) * smoothstep(0.02, 0.14, radius);
            }

            float3 tunnel(float angle, float radius, float t)
            {
                float depth = 0.38 / (radius + 0.065);
                float twist = angle + depth * 0.052 + t * 0.047;
                float broad = cloud(float2(twist, depth + t * 2.7), 10.0);
                float filaments = cloud(float2(twist + 0.072 * broad, depth * 1.9 + t * 5.3), 43.0);
                float mist = cloud(float2(twist - 0.012 * filaments, depth * 3.0 + t * 8.4), 107.0);
                float dust = cloud(float2(twist + 0.009 * mist, depth * 6.1 + t * 17.0), 277.0);
                float light = 0.51 * broad + 0.28 * filaments + 0.15 * mist + 0.06 * dust;
                float glow = light * light * (0.76 + 1.46 * radius);
                float3 color = float3(0.005, 0.022, 0.10)
                    + float3(0.072, 0.32, 1.16) * glow
                    + float3(0.86, 1.15, 1.75) * glow * glow * glow;
                return color * smoothstep(0.018, 0.21, radius) + float3(0.002, 0.007, 0.024);
            }

            half4 frag(Varyings i) : SV_Target
            {
                float t = _Flight.w;
                float burst = (t - 0.79) * 6.8;
                float flash = exp2(-burst * burst);
                #if defined(FLIGHT_DECK)
                half4 panel = tex2D(_MainTex, i.uv) * i.color;
                float rise = smoothstep(0.06, 0.73, t);
                float rim = 1.0 - smoothstep(0.0, 0.54, abs(i.uv.y - 0.60));
                float bounce = (0.5 + 0.5 * rim) * (rise * (0.57 + 0.07 * sin(13.0 * t)) + 1.8 * flash);
                panel.rgb += (panel.rgb + 0.037) * float3(0.18, 0.57, 1.14) * bounce;
                return panel;
                #else
                float3 ray = float3((i.uv - 0.5) * _Flight.xy, 1.0);
                float3 heading = mul((float3x3)_JumpRotation, ray);
                float2 p = heading.xy / max(0.05, heading.z) - float2(0.0, 0.104);
                float radius = length(p);
                float angle = atan2(p.y, p.x) / 6.2831853 + 0.5;
                float3 color = 0.0;
                float warp = smoothstep(0.62, 1.0, t);
                if (warp < 1.0)
                {
                    float3 sky = mul((float3x3)_SkyRotation, ray);
                    float2 uv = 0.5 + sky.xy / (max(0.1, sky.z) * _Flight.xy);
                    float2 edge = max(abs(uv - 0.5) - 0.5, 0.0);
                    float3 backdrop = tex2D(_MainTex, 1.0 - abs(1.0 - abs(uv))).rgb;
                    color = lerp(backdrop, float3(0.001, 0.002, 0.008),
                        smoothstep(0.0, 0.22, max(edge.x, edge.y)));
                    color *= 1.0 - smoothstep(-0.8, 0.5, t);
                    float stretch = smoothstep(0.0, 0.82, t);
                    float pixel = max(0.00032, _Flight.y / _ScreenParams.y);
                    float stars = streaks(angle, radius, 191.0, stretch, 123.0, pixel)
                        + streaks(angle, radius, 313.0, stretch, 742.0, pixel)
                        + streaks(angle, radius, 491.0, stretch, 1389.0, pixel);
                    color += lerp(float3(0.70, 0.83, 1.0), float3(0.39, 0.68, 1.0), stretch)
                        * stars * smoothstep(0.0, 0.72, _Flight.z);
                }

                if (warp > 0.0)
                    color = lerp(color, tunnel(angle, radius, t), warp);
                color += float3(0.6, 0.86, 1.1) * flash / (0.55 + radius);
                return half4(color, 1.0) * i.color;
                #endif
            }
            ENDCG
        }
    }
}
