Shader "Hidden/StarTide/GuiSprites"
{
    Properties
    {
        _MainTex ("Atlas", 2D) = "white" {}
        _Bounds ("Clip rect", Vector) = (0,0,65536,65536)
    }
    SubShader
    {
        Pass
        {
            Cull Off ZWrite Off ZTest Always
            Blend SrcAlpha OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex Vertex
            #pragma fragment Pixel
            sampler2D _MainTex;
            float4 _Scale, _Bounds;
            struct Varyings
            {
                float4 position : SV_POSITION;
                float4 uv : TEXCOORD0;
                half4 tint : COLOR;
            };
            Varyings Vertex(float4 p : POSITION, float2 uv : TEXCOORD0, half4 color : COLOR)
            {
                Varyings v;
                v.position = float4(p.xy * _Scale.xy + _Scale.zw, 0, 1);
                v.uv = float4(uv, p.xy);
                v.tint = color;
                return v;
            }
            half4 Pixel(Varyings v) : SV_Target
            {
                clip(min(v.uv.zw - _Bounds.xy, _Bounds.zw - v.uv.zw));
                return tex2D(_MainTex, v.uv.xy) * v.tint;
            }
            ENDHLSL
        }
    }
}
