// Galilego/ComMarker — маркер центра масс аппарата (точка видна СКВОЗЬ корпус).
//
// Рисуется аддитивно с ZTest Always: корпус, ступени и обтекатель не скрывают
// точку, а цвет только добавляется к кадру (HDR > 1 → свечение в bloom'е).
// Один шейдер на две роли (material._MarkerGlow = 1 — квад свечения):
//   • 3D-сетка (кольцо + три оси) — обычная геометрия с цветом в вершинах;
//   • квад, повёрнутый к камере, — радиальный профиль «ядро + ореол».
// Все параметры ставит CenterOfMassMarker.cs.
Shader "Galilego/ComMarker"
{
    Properties
    {
        [HDR] _MarkerColor ("Цвет маркера", Color) = (0.30, 1.70, 2.00, 1)
        _MarkerIntensity ("Яркость", Float) = 1
        _MarkerGlow ("Мягкое свечение (0 — сетка, 1 — квад)", Range(0, 1)) = 0
        _MarkerPulse ("Пульс", Float) = 1
    }

    SubShader
    {
        Tags
        {
            "RenderPipeline" = "HDRenderPipeline"
            "RenderType" = "Transparent"
            "Queue" = "Transparent+40"
            "IgnoreProjector" = "True"
        }

        Pass
        {
            Name "ComMarker"
            Tags { "LightMode" = "ForwardOnly" }

            // Виден сквозь корпус. Альфа кадра не трогаем (One Zero во второй
            // паре): маркер не должен портить канал прозрачности.
            Blend One One, Zero One
            ZWrite Off
            ZTest Always
            Cull Off

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment Frag

            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl"
            #include "Packages/com.unity.render-pipelines.high-definition/Runtime/ShaderLibrary/ShaderVariables.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _MarkerColor;
                float  _MarkerIntensity;
                float  _MarkerGlow;
                float  _MarkerPulse;
            CBUFFER_END

            struct Attributes
            {
                float3 positionOS : POSITION;
                float4 color : COLOR;
                float2 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float4 color : COLOR;
                float2 uv : TEXCOORD0;
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                float3 positionRWS = TransformObjectToWorld(input.positionOS);
                output.positionCS = TransformWorldToHClip(positionRWS);
                output.color = input.color;
                output.uv = input.uv;
                return output;
            }

            float4 Frag(Varyings input) : SV_Target
            {
                float glow = 1.0;
                if (_MarkerGlow > 0.5)
                {
                    // Прицел: точка в центре, тонкое кольцо и четыре штриха по
                    // осям. Не «пятно света»: у фигуры жёсткие, сглаженные по
                    // производной края, поэтому она читается точкой даже вплотную.
                    float2 d = (input.uv * 2.0) - 1.0;
                    float r = length(d);
                    float aa = max(fwidth(r) * 1.25, 1e-4);

                    float dot = 1.0 - smoothstep(0.10 - aa, 0.10 + aa, r);
                    float ring = 1.0 - smoothstep(0.032, 0.032 + aa, abs(r - 0.26));
                    float nearestAxis = min(abs(d.x), abs(d.y));
                    float ticks = (1.0 - smoothstep(0.040, 0.040 + aa, nearestAxis))
                        * step(0.34, r) * (1.0 - step(0.52, r));
                    float halo = exp(-r * r * 10.0) * 0.10;

                    // Точка светится меньше кольца и штрихов: это прицел, а не вспышка.
                    glow = (dot * 0.85) + ring + ticks + halo;
                }

                float3 rgb = _MarkerColor.rgb * input.color.rgb
                    * (input.color.a * _MarkerIntensity * _MarkerPulse * glow);

                // Дизеринг: без него мягкий ореол на тёмном небе идёт кольцами 8 бит.
                float hash = frac(sin(dot(input.positionCS.xy, float2(12.9898, 78.233))) * 43758.5453);
                rgb += (hash - 0.5) * (1.5 / 255.0);

                return float4(max(rgb, 0.0), 1.0);
            }
            ENDHLSL
        }
    }

    Fallback Off
}
