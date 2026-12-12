Shader "Upmix/Hall Glow"
{
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "DisableBatching"="True" }
        Pass
        {
            Blend One One
            ZWrite Off
            Cull Off
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            struct Varyings
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 color : COLOR;
            };
            Varyings vert(appdata_full v)
            {
                Varyings o;
                float3 view = UnityObjectToViewPos(v.vertex);
                view.xy += v.normal.xy;
                o.pos = mul(UNITY_MATRIX_P, float4(view, 1));
                if (unity_OrthoParams.w > .5) o.pos = float4(2,2,2,1);
                o.color = v.color.rgb * v.color.a * smoothstep(.45,2,-view.z);
                o.uv = sign(v.normal.xy);
                return o;
            }
            half4 frag(Varyings i) : SV_Target
            {
                float d = saturate(dot(i.uv,i.uv));
                float glow = (1-d)*(1-d) / (1 + 29*d);
                return half4(i.color * glow, 0);
            }
            ENDCG
        }
    }
}
