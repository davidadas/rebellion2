Shader "Custom/AdvisorStage"
{
    Properties
    {
        [HideInInspector] _MainTex ("Floor reflection", 2D) = "black" {}
        [HideInInspector] _Lacquer ("Red lacquer and polished deck", Float) = 0
        [HideInInspector] _HighlightGain ("Panel and lamp gain", Float) = 1
    }

    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" }
        Cull Off
        Blend Off
        ZWrite On
        ZTest LEqual

        HLSLINCLUDE
        #include "UnityCG.cginc"

        // The four models use rigid mechanical links. Unity samples the GLB clips.
        // Each vertex belongs to one link, with its index mirrored into UV0.x.
        float4x4 _Links[64];
        float4 _Gate;     // height / width, floor up (y,z), distance along up
        float4 _Signals;  // animated light levels, in linear space
        float _Lacquer;
        float _HighlightGain;
        sampler2D _MainTex;
        float4 _MainTex_TexelSize;

        struct Vertex
        {
            float4 position : POSITION;
            float3 normal : NORMAL;
            float4 paint : COLOR;
            float2 linkRoughness : TEXCOORD0;
            float2 metalEmission : TEXCOORD1;
        };

        struct Surface
        {
            float4 clip : SV_POSITION;
            float3 viewPos : TEXCOORD0;
            float3 normal : TEXCOORD1;
            float4 coating : COLOR;
            float3 finish : TEXCOORD2;
            float elevation : TEXCOORD3;
        };

        Surface Project(Vertex input, bool reflected)
        {
            Surface result;
            float4x4 skin = _Links[clamp((int)round(input.linkRoughness.x), 0, 63)];
            float3 p = mul(skin, float4(input.position.xyz, 1)).xyz;
            float3x3 basis = (float3x3)skin;
            // Cofactors preserve the normals on the telescoping links.
            float3x3 normalMatrix = float3x3(cross(basis[1], basis[2]),
                                           cross(basis[2], basis[0]),
                                           cross(basis[0], basis[1]));
            float3 n = normalize(mul(normalMatrix, input.normal));
            // The importer reflects glTF X to enter Unity space.
            p.x = -p.x;
            n.x = -n.x;
            result.viewPos = p;
            result.normal = n;
            result.coating = input.paint;
            result.finish = float3(input.linkRoughness.y, input.metalEmission);
            result.elevation = dot(_Gate.yz, p.yz) - _Gate.w;
            if (reflected)
                p.yz -= 2.0 * result.elevation * _Gate.yz;
            float2 xy = float2(p.x * _Gate.x, p.y);
            #if UNITY_UV_STARTS_AT_TOP
                xy.y = -xy.y;
            #endif
            #if defined(UNITY_REVERSED_Z)
                float depth = 0.5 + p.z * 0.18;
            #else
                float depth = 0.5 - p.z * 0.18;
            #endif
            result.clip = float4(xy, depth, 1);
            return result;
        }

        Surface Vert(Vertex input) { return Project(input, false); }
        Surface VertMirror(Vertex input) { return Project(input, true); }

        // Soft rectangular sources reflected by the plated surfaces. The view is
        // orthographic and independent of the galaxy camera, post stack or sun.
        float Panel(float3 r, float3 direction, float2 halfSize, float roughness)
        {
            float3 along = normalize(direction);
            float3 across = normalize(float3(along.z, 0, -along.x));
            float3 up = cross(along, across);
            float f = dot(r, along);
            float2 delta = abs(float2(dot(r, across), dot(r, up))) / max(0.1, f);
            float2 side = 1.0 - smoothstep(halfSize - roughness, halfSize + roughness, delta);
            return side.x * side.y * saturate(5.0 * f);
        }

        float3 Light(Surface s)
        {
            float3 n = normalize(s.normal);
            float3 albedo = max(0, s.coating.rgb);
            float rough = saturate(s.finish.x);
            float metal = saturate(s.finish.y);
            float emission = s.finish.z;
            if (emission < -0.5)
                emission = emission < -2.5 ? _Signals.z : (emission < -1.5 ? _Signals.y : _Signals.x);
            if (s.finish.z > 0)
                return albedo * emission;

            // Keep recessed trim cool under the red lacquer. The white face
            // uses the unmodified emissive path above.
            if (_Lacquer > 0)
            {
                float pigment = smoothstep(.065, .46, albedo.r);
                float3 enamel = albedo * float3(1.07, 1.55, 1.1);
                albedo = lerp(float3(.055, .063, .072), enamel, pigment);
            }

            float3 key = normalize(float3(-1.6, 1.5, 2.05) - s.viewPos * 0.46);
            float3 back = normalize(float3(1.6, 1, -1.25) - s.viewPos * 0.24);
            float3 fill = normalize(float3(1.4, 0.3, 1.9));
            float3 r = reflect(float3(0,0,-1), n);
            float wide = 0.024 + rough * rough * 2.0;
            float3 light = float3(0.21,0.225,0.24) * (0.87 + 0.42 * n.y)
                        + float3(1.10,1.04,0.97) * saturate(dot(n,key))
                        + float3(0.52,0.58,0.70) * saturate(dot(n,fill))
                        + float3(0.49,0.64,0.79) * saturate(dot(n,back));
            float3 studio = lerp(float3(.055,.060,.072),float3(.34,.395,.45),smoothstep(-.6,.9,r.y));
            studio *= 1.0 - .7 * (1.0 - smoothstep(0,.4,abs(r.y + .075)));
            studio += float3(1.9,1.99,2.24) * Panel(r,key,float2(.23,.71),wide);
            studio += float3(1.2,1.4,1.64) * Panel(r,float3(.08,1,.23),float2(.72,.19),wide);
            studio += float3(1.23,1.34,1.58) * Panel(r,fill,float2(.12,.84),wide);
            studio += float3(1.0,2.7,3.65) * Panel(r,back,float2(.27,.75),wide);
            studio += float3(1.24,1.72,2.24) * Panel(r,float3(-1,-.4,-.6),float2(.17,.64),wide);
            studio += float3(.45,.40,.35) * Panel(r,float3(-.3,-1,.1),float2(.95,.20),wide);
            float fresnel = pow(1.0 - saturate(abs(n.z)),5.0);
            float3 specular = lerp(lerp(.045,albedo,metal),1.0,fresnel*.64);
            float ao = saturate(s.coating.a);
            float3 diffuse = light * albedo * (1.0 - .83 * metal);
            float3 gloss = specular * studio * (1.04 - .38 * rough);
            float edge = pow(1.0 - saturate(abs(n.z)), 2.0);
            float3 rim = float3(.105,.36,.52) * edge * saturate(.12 + .68 * n.x + .4 * n.y);
            float3 rgb = diffuse + gloss + rim;
            if (_Lacquer > 0)
            {
                // Pick up the long, warm window along the cylindrical panels.
                float window = Panel(r, float3(-1.45,.34,1.15), float2(.45,1.4), wide + .14);
                float3 coat = float3(.002,.005,.004)
                            + window * (float3(.022,.016,.014) + albedo * float3(.73,.24,.14));
                rgb = rgb * float3(.94,1,.98) + coat;
            }
            if (s.finish.z < -.5)
                rgb = .16 * studio + albedo * max(.015, emission);
            return rgb * (.14 + .86 * ao);
        }

        float3 ResolveLight(float3 x)
        {
            // Soft highlight shoulder retains coloration in high-value metal.
            float3 bright = max(0, x - .52);
            return min(x,.52) + .48 * bright / (.48 + bright);
        }

        float3 PortraitColor(Surface s)
        {
            float3 rgb = ResolveLight(Light(s));
            // Control fixed lamps and highlights after tone mapping. Animated
            // indicators keep their full range, including the dim pulse frames.
            if (_HighlightGain == 1 || s.finish.z < -.5)
                return rgb;
            float peak = max(rgb.r, max(rgb.g, rgb.b));
            float weight = s.finish.z > 0 ? 1.0 : smoothstep(.22, .52, peak);
            return rgb * lerp(1.0, _HighlightGain, weight);
        }

        half4 Frag(Surface s) : SV_Target
        {
            return half4(PortraitColor(s),1);
        }

        half4 FragMirror(Surface s) : SV_Target
        {
            clip(.75 - s.elevation);
            float fade = saturate(1.0 - s.elevation / .76);
            // Preserve a dark contact line under the moving foot while
            // letting more light return from the polished deck.
            float contact = exp2(-10.0 * max(0, s.elevation));
            float gain = lerp(.47 - .45 * contact, .59 - .52 * contact, _Lacquer);
            float3 reflection = PortraitColor(s) * gain;
            return half4(reflection, .66 + .32 * contact) * fade;
        }

        half4 Floor(v2f_img input) : SV_Target
        {
            float2 uv = input.uv.xy;
            float2 p = (uv * 2 - 1) / float2(_Gate.x,1);
            float floorY = _Gate.w * _Gate.y;
            float spread = (floorY + 0.12 - p.y);
            float radius = lerp(.92, 1.5, smoothstep(0, .25, abs(floorY - p.y)));
            // Keep the outline of the reflected boots clear at contact.
            // At half resolution one mirror texel covers two portrait pixels.
            float distanceOnDeck = max(0, floorY - p.y);
            float polished = lerp(.39, 1.48, smoothstep(.05, .32, distanceOnDeck));
            radius = lerp(radius, polished, _Lacquer);
            float2 blur = abs(_MainTex_TexelSize.xy) * radius;
            float4 sum = tex2D(_MainTex,uv) * 4;
            sum += 2 * (tex2D(_MainTex,uv + float2(blur.x,0)) + tex2D(_MainTex,uv - float2(blur.x,0))
                      + tex2D(_MainTex,uv + float2(0,blur.y)) + tex2D(_MainTex,uv - float2(0,blur.y)));
            sum += tex2D(_MainTex,uv + blur) + tex2D(_MainTex,uv - blur)
                 + tex2D(_MainTex,uv + float2(blur.x,-blur.y)) + tex2D(_MainTex,uv + float2(-blur.x,blur.y));
            sum *= .0625;
            // The chassis on a wide portrait covers more of the deck.
            float width = lerp(.26, .74, saturate(1.76 - _Gate.x));
            float2 local = (p - float2(0,floorY)) / float2(width, width * _Gate.z + .026);
            float shadow = lerp(.74, .48, _Lacquer) * exp2(-dot(local,local) * 1.52);
            sum *= smoothstep(-.045, .048, spread);
            sum.a += shadow * (1.0 - sum.a);

            // Limit the fade to the outer half of the available deck. A tall
            // portrait can leave just a few display pixels below the feet.
            float texel = min(abs(_MainTex_TexelSize.y), .16);
            float feather = clamp(.31 * (1.0 + floorY), texel, .16);
            feather = lerp(feather, .47 * (1.0 + floorY), _Lacquer);
            float falloff = smoothstep(.25 * texel, feather, uv.y)
                          * smoothstep(0, .05, min(uv.x, 1.0 - uv.x));
            return sum * falloff;
        }

        // Filter premultiplied samples before converting to the straight alpha
        // expected by the UI material. A light tent limits subpixel shimmer.
        half4 ResolvePortrait(v2f_img input) : SV_Target
        {
            float2 uv = input.uv.xy;
            float2 d = abs(_MainTex_TexelSize.xy) * .77;
            half4 c = tex2D(_MainTex,uv);
            c += tex2D(_MainTex,uv + d) + tex2D(_MainTex,uv - d)
               + tex2D(_MainTex,uv + float2(d.x,-d.y)) + tex2D(_MainTex,uv + float2(-d.x,d.y));
            c *= .2;
            float3 deckColor = float3(.004, .006, .011) * saturate(1.0 - c.a);
            return half4(deckColor + c.rgb / max(.008,c.a),c.a);
        }
        ENDHLSL

        Pass
        {
            Name "Portrait"
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            ENDHLSL
        }

        Pass
        {
            Name "Mirror"
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex VertMirror
            #pragma fragment FragMirror
            ENDHLSL
        }

        Pass
        {
            Name "Deck"
            ZWrite Off
            ZTest Always
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex vert_img
            #pragma fragment Floor
            ENDHLSL
        }

        Pass
        {
            Name "Resolve"
            ZWrite Off
            ZTest Always
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex vert_img
            #pragma fragment ResolvePortrait
            ENDHLSL
        }
    }
}
