Shader "Marbles/UI/Blood Batch Segment"
{
    Properties
    {
        _Tint ("Liquid", Color) = (.65,.12,.14,1)
        _Ink ("Markings", Color) = (1,.62,.45,1)
        _Hatch ("Bands (X, Y, Chevron, Crosshatch)", Vector) = (1,1,0,0)
        _PatternTex ("Optional repeating pattern", 2D) = "white" {}
        _StencilComp ("Stencil Comparison", Float) = 8
        _Stencil ("Stencil ID", Float) = 0
        _StencilOp ("Stencil Operation", Float) = 0
        _StencilWriteMask ("Stencil Write Mask", Float) = 255
        _StencilReadMask ("Stencil Read Mask", Float) = 255
        _ColorMask ("Color Mask", Float) = 15
        [Toggle(UNITY_UI_ALPHACLIP)] _UseUIAlphaClip ("Use Alpha Clip", Float) = 0
    }

    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "IgnoreProjector"="True" }
        Stencil
        {
            Ref [_Stencil]
            Comp [_StencilComp]
            Pass [_StencilOp]
            ReadMask [_StencilReadMask]
            WriteMask [_StencilWriteMask]
        }
        Cull Off Lighting Off ZWrite Off ZTest [unity_GUIZTestMode]
        Blend SrcAlpha OneMinusSrcAlpha
        ColorMask [_ColorMask]

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_local _ UNITY_UI_CLIP_RECT
            #pragma multi_compile_local _ UNITY_UI_ALPHACLIP
            #include "UnityCG.cginc"
            #include "UnityUI.cginc"

            struct Input
            {
                float4 vertex : POSITION;
                fixed4 color : COLOR;
                float2 uv : TEXCOORD0;
                float4 state : TEXCOORD1;
            };
            struct Varyings
            {
                float4 vertex : SV_POSITION;
                fixed4 color : COLOR;
                float2 uv : TEXCOORD0;
                float4 state : TEXCOORD1;
                float2 localPosition : TEXCOORD2;
            };
            fixed4 _Tint, _Ink;
            float4 _Hatch, _PatternTex_ST, _ClipRect;
            sampler2D _PatternTex;

            Varyings vert(Input v)
            {
                Varyings o;
                o.vertex = UnityObjectToClipPos(v.vertex);
                o.localPosition = v.vertex.xy;
                o.color = v.color;
                o.uv = v.uv;
                o.state = v.state;
                return o;
            }

            half band(float phase)
            {
                float aa = clamp(fwidth(phase) * .5, .015, .15);
                return 1 - smoothstep(.13 - aa, .13 + aa, abs(frac(phase + .5) - .5));
            }

            fixed4 frag(Varyings i) : SV_Target
            {
                // uv1 belongs to this quad: spent fraction, alert level, aspect, current-batch flag.
                float spent = i.state.x, level = i.state.y, aspect = max(.001, i.state.z);
                float2 p = i.uv * float2(aspect, 1);
                float slope = lerp(p.y, abs(p.y - .5), _Hatch.z) * _Hatch.y;
                half markings = max(band(p.x * _Hatch.x + slope), _Hatch.w * band(p.x * _Hatch.x - slope));
                fixed3 liquid = lerp(_Tint.rgb, _Ink.rgb, markings);
                liquid *= tex2D(_PatternTex, TRANSFORM_TEX(p, _PatternTex)).rgb;
                float full = step(spent, i.uv.x) * (1 - step(1, spent));
                fixed3 color = lerp(fixed3(.065,.040,.038), liquid, full);

                float side = min(i.uv.x, 1 - i.uv.x);
                float rim = max(1 - step(min(.12, .06 / aspect), side), 1 - step(.07, min(i.uv.y, 1 - i.uv.y)));
                color = lerp(color, fixed3(.34,.24,.16), rim);
                float pulse = .5 - .5 * cos(_Time.y * (level > 1.5 ? 8.2 : 4.7));
                float signal = level > 1.5 ? .55 + .45 * pulse : .22 + .56 * pulse;
                color = lerp(color, fixed3(1,.69,.21), rim * saturate(level) * signal);
                float cursor = i.state.w * (1 - step(min(.12, .11 / aspect), abs(i.uv.x - spent)));
                color = lerp(color, fixed3(1,.91,.66), cursor);
                fixed4 output = fixed4(color, 1) * i.color;
                #ifdef UNITY_UI_CLIP_RECT
                output.a *= UnityGet2DClipping(i.localPosition, _ClipRect);
                #endif
                #ifdef UNITY_UI_ALPHACLIP
                clip(output.a - .001);
                #endif
                return output;
            }
            ENDCG
        }
    }
}
