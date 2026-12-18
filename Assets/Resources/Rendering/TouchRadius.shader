Shader "Maj/Debug/TouchRadius"
{
    SubShader
    {
        Tags { "Queue"="Overlay+1000" "RenderType"="Transparent" "IgnoreProjector"="True" }
        Pass
        {
            Name "Touch Radius"
            Tags { "LightMode"="SRPDefaultUnlit" }
            ZWrite Off
            ZTest Always
            Cull Off
            Blend One OneMinusSrcAlpha

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Assets/Plugins/MajdataPlay/Rendering/RenderPipelines/MajRenderPipeline/Library/MajCore.hlsl"

            struct Attributes
            {
                float3 positionOS : POSITION;
                float4 geometry : TEXCOORD0;
                float4 groups : TEXCOORD1;
                half2 target : TEXCOORD2;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float4 geometry : TEXCOORD0;
                float4 groups : TEXCOORD1;
                half2 target : TEXCOORD2;
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                output.positionCS = TransformObjectToHClip(input.positionOS);
                output.geometry = input.geometry;
                output.groups = input.groups;
                output.target = input.target;
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                float2 p = input.geometry.xy;
                float radius = input.geometry.z;
                float r = length(p);
                float pixel = max(length(ddx(p)), 0.0001);
                float width = max(0.012, pixel);
                half button = input.target.x;
                half sensor = input.target.y;
                half3 tint = lerp(half3(0.70, 0.76, 0.84), half3(0.06, 0.89, 1.0), sensor);
                tint = lerp(tint, half3(1.0, 0.47, 0.07), button);

                // Solid base circle and distinct centre silhouettes, even for point-only input.
                float marker = lerp(r, (abs(p.x) + abs(p.y)) * 0.76, button) - 3.1 * width;
                float ring = radius > 0 ? abs(r - radius) - width : 1.0;
                float ink = min(ring, marker);
                // A negative distance marks a hit. Find only the rings under this pixel.
                float4 groups = input.groups;
                float groupE = input.geometry.w;
                float4 distances = abs(r - abs(groups));
                float distanceE = abs(r - abs(groupE));
                float nearest = min(min(distances.x, distances.y), min(distances.z, distances.w));
                nearest = min(nearest, distanceE);
                float dashes = 1.0;
                half3 accent = tint;
                if (nearest < 3.5 * width && r > pixel)
                {
                    // Split a shared circumference in A-E order. Gaps reveal the solid base
                    // even when all five groups have exactly the same reach as the base.
                    float4 matches = step(distances, nearest + 0.0001) * step(0.0001, abs(groups));
                    float matchE = step(distanceE, nearest + 0.0001) * step(0.0001, abs(groupE));
                    float count = dot(matches, float4(1, 1, 1, 1)) + matchE;
                    if (count > 0)
                    {
                        float turns = atan2(p.x, p.y) * 0.159154943;
                        float repeats = count == 1 ? 12.0 : 4.0;
                        // Keep short arcs legible on small circles and low-resolution displays.
                        float reach = (dot(matches, abs(groups)) + matchE * abs(groupE)) / count;
                        repeats = min(repeats, max(1.0, floor(reach * 0.5 / (count * pixel) + 0.5)));
                        float sector = frac(turns * repeats) * count;
                        float selected;
                        if (sector < matches.x)
                        {
                            accent = half3(1.0, 0.06, 0.12);
                            selected = groups.x;
                        }
                        else if (sector < matches.x + matches.y)
                        {
                            accent = half3(0.06, 0.32, 1.0);
                            selected = groups.y;
                        }
                        else if (sector < matches.x + matches.y + matches.z)
                        {
                            accent = half3(0.15, 1.0, 0.18);
                            selected = groups.z;
                        }
                        else if (sector < count - matchE)
                        {
                            accent = half3(1.0, 0.84, 0.04);
                            selected = groups.w;
                        }
                        else
                        {
                            accent = half3(0.68, 0.12, 1.0);
                            selected = groupE;
                        }
                        float arcLength = 6.2831853 * abs(selected) / (repeats * count);
                        float arcEdge = (abs(frac(sector) - 0.5) - 0.34) * arcLength;
                        float thickness = selected < 0 ? 1.65 * width : width;
                        dashes = max(nearest - thickness, arcEdge);
                    }
                }

                // A dark keyline keeps both rings visible over bright charts and sensor highlights.
                float stroke = min(ink, dashes);
                half outline = saturate(0.5 + (width - stroke) / pixel);
                half foreground = saturate(0.5 - stroke / pixel);
                half dash = saturate(0.5 - dashes / pixel);
                half3 color = lerp(tint, accent, dash);
                // Premultiply each coverage band so partially covered outline pixels stay dark.
                half border = (outline - foreground) * 0.76;
                half fill = saturate((radius - r) / pixel) * 0.12 * (1.0 - outline);
                half3 rgb = color * foreground + half3(0.015, 0.03, 0.08) * border + tint * fill;
                return half4(rgb, foreground + border + fill);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
