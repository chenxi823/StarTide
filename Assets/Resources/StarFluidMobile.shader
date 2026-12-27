Shader "Hidden/StarTide/StarFluidMobile"
{
    Properties
    {
        [NoScaleOffset] _Sky ("Sky", 2D) = "black" {}
        [NoScaleOffset] _CellTex ("Grid", 2D) = "black" {}
    }
    SubShader
    {
        Cull Off ZWrite Off ZTest Always
        HLSLINCLUDE
        #define TIDE_RASTER
        #include "../StarTide/StarFluid.hlsl"

        // SV_Position and Texture2D.Load share the same texel origin on
        // each API. Invert simulation Y only when writing the final image.
        float4 FullScreen(float3 position : POSITION) : SV_POSITION
        {
            return float4(position.xy, 0, 1);
        }

        float4 Currents(float4 pos : SV_POSITION) : SV_Target
        {
            return .5 + float4(Displacement(pos.xy) / 14, Noise(pos.xy*.014));
        }
        float4 Reduce(float4 pos : SV_POSITION) : SV_Target
        {
            return ReduceAt((int2)pos.xy);
        }
        float4 BlurX(float4 pos : SV_POSITION) : SV_Target
        {
            return Blur((int2)pos.xy, float2(1,0));
        }
        float4 BlurY(float4 pos : SV_POSITION) : SV_Target
        {
            return BlurDetail((int2)pos.xy);
        }
        float4 Seed(float4 pos : SV_POSITION) : SV_Target
        {
            return PackSite(SeedAt((int2)pos.xy));
        }
        float4 Jump(float4 pos : SV_POSITION) : SV_Target
        {
            return PackSite(JumpAt((int2)pos.xy));
        }
        float4 Render(float4 pos : SV_POSITION) : SV_Target
        {
            // Flip pixel centres before converting them to integer grid
            // indices. The GLES cross-compiler otherwise emits an unsigned
            // negation for Y, which can sample outside every row.
            float2 centre = float2(pos.x, float(_Size) - pos.y);
            return RenderAt(int2(clamp(centre, .5, float(_Size) - .5)));
        }

        // Software GLES: keep the same sky, owners and timed projectile wakes
        // with one sample per 2x2 block and a short, four-sided edge filter.
        float4 Compact(float4 pos : SV_POSITION) : SV_Target
        {
            float2 centre = float2(pos.x * 2, float(_Size) - pos.y * 2);
            int2 p = int2(centre);
            uint cell = CellAt(p);
            uint owner = cell & 7u;
            float4 team = Channel(owner);
            float4 nearby = .25 * (Channel(Owner(centre + float2(3,0))) + Channel(Owner(centre - float2(3,0)))
                                 + Channel(Owner(centre + float2(0,3))) + Channel(Owner(centre - float2(0,3))));
            float3 hue = Pigment(team);
            float rim = saturate(1.8 * (1 - dot(team, nearby)));
            float2 uv = float2(.735,.516) + (centre / float(_Size) - .5) * float2(.529,-.94);
            float3 sky = _Sky.SampleLevel(sampler_Sky, uv, 0).rgb;
            float luma = dot(sky, float3(.24,.62,.14));
            float3 col = sky * float3(.73,.76,.92) + .013;
            if (owner != 0u)
            {
                col = sky * .28 + hue * (.105 + .36*luma + .51*rim) + .09*rim;
                uint kind = (cell >> 3u) & 7u;
                if (kind != 0u)
                {
                    uint shooter = TrailTeam(uint(p.y*_Size + p.x), owner);
                    float duration = kind == 1u ? .34 : kind == 2u ? _TrailSeconds.y :
                                     kind == 3u ? _TrailSeconds.x : _TrailSeconds.z;
                    float fade = 1 - smoothstep(0, duration, TrailAge(cell));
                    col += (Pigment(Channel(shooter)) + .1) * Thread(cell) * fade * .83;
                }
            }
            else col += Pigment(nearby) * .19;
            return float4(saturate(GuardDetail(centre, owner, owner, col)), 1);
        }
        ENDHLSL

        Pass
        {
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex FullScreen
            #pragma fragment Currents
            ENDHLSL
        }
        Pass
        {
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex FullScreen
            #pragma fragment Reduce
            ENDHLSL
        }
        Pass
        {
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex FullScreen
            #pragma fragment BlurX
            ENDHLSL
        }
        Pass
        {
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex FullScreen
            #pragma fragment BlurY
            ENDHLSL
        }
        Pass
        {
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex FullScreen
            #pragma fragment Seed
            ENDHLSL
        }
        Pass
        {
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex FullScreen
            #pragma fragment Jump
            ENDHLSL
        }
        Pass
        {
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex FullScreen
            #pragma fragment Render
            ENDHLSL
        }
        Pass
        {
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex FullScreen
            #pragma fragment Compact
            ENDHLSL
        }
    }
}
