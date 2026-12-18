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
            Blend SrcAlpha OneMinusSrcAlpha, One OneMinusSrcAlpha

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Assets/Plugins/MajdataPlay/Rendering/RenderPipelines/MajRenderPipeline/Library/MajCore.hlsl"

            struct Attributes
            {
                float3 positionOS : POSITION;
                float4 geometry : TEXCOORD0;
                half3 target : TEXCOORD1;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float4 geometry : TEXCOORD0;
                half3 target : TEXCOORD1;
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                output.positionCS = TransformObjectToHClip(input.positionOS);
                output.geometry = input.geometry;
                output.target = input.target;
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                float2 p = input.geometry.xy;
                float radius = input.geometry.z;
                float reach = input.geometry.w;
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
                float dashes = 1.0;
                if (reach > 0)
                {
                    // Four double-angle steps give 16 evenly spaced dashes without atan2.
                    float wave = p.x / max(r, pixel);
                    [unroll]
                    for (int i = 0; i < 4; i++)
                    {
                        wave = 2.0 * wave * wave - 1.0;
                    }
                    dashes = max(abs(r - reach) - width, (-wave - 0.12) * reach / 16.0);
                }

                // A dark keyline keeps both rings visible over bright charts and sensor highlights.
                float stroke = min(ink, dashes);
                half outline = saturate(0.5 + (width - stroke) / pixel);
                half foreground = saturate(0.5 - stroke / pixel);
                half dash = saturate(0.5 - dashes / pixel);
                half3 accent = lerp(half3(1.0, 1.0, 1.0), half3(0.55, 1.0, 0.12), input.target.z);
                half3 color = lerp(tint, accent, dash);
                half fill = saturate((radius - r) / pixel) * 0.12;
                color = lerp(color, half3(0.015, 0.03, 0.08), outline - foreground);
                return half4(color, max(fill, max(outline * 0.76, foreground)));
            }
            ENDHLSL
        }
    }
    Fallback Off
}
