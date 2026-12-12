Shader "Upmix/Hall Interior"
{
    Properties
    {
        _Overhead ("Hide in plan view", Float) = 0
        _StageShadow ("Stage occlusion", 2D) = "black" {}
        _Grain ("Wood grain", 2D) = "gray" {}
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" }
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #include "UnityCG.cginc"

            sampler2D _StageShadow, _Grain;
            float _Overhead;
            float4 _AureliaLeftFoot, _AureliaRightFoot;
            struct Varyings
            {
                float4 pos : SV_POSITION;
                float3 world : TEXCOORD0;
                float3 normal : TEXCOORD1;
                float4 finish : COLOR;
            };

            Varyings vert(appdata_full v)
            {
                Varyings o;
                o.pos = UnityObjectToClipPos(v.vertex);
                if (_Overhead > .5 && unity_OrthoParams.w > .5 && UNITY_MATRIX_V[2].y > .99)
                    o.pos = float4(2, 2, 2, 1);
                o.world = mul(unity_ObjectToWorld, v.vertex).xyz;
                o.normal = UnityObjectToWorldNormal(v.normal);
                o.finish = float4(GammaToLinearSpace(v.color.rgb), v.color.a);
                return o;
            }

            float4 frag(Varyings i) : SV_Target
            {
                float3 p = i.world;
                float3 n = normalize(i.normal);
                float3 eye = normalize(_WorldSpaceCameraPos - p);
                float3 base = i.finish.rgb;
                int kind = (int)round(i.finish.a * 255);
                if (kind == 5) return float4(base * 1.67, 1);

                float x = abs(p.x);
                float deck = smoothstep(-8.8, -6.8, p.z);
                float3 dir = normalize(float3(-.38, .84, -.44));
                float key = saturate(dot(n, dir));
                float light = .108 + .235 * key + .096 * n.y;
                // Warm pools on the platform and a scalloped wash on the woodwork.
                float spots = .5 + .5 * cos(p.x * 1.7);
                light += deck * (.06 + key * (.41 + .48 * spots)) * saturate((8 - x) * .36);
                float bay = .5 + .5 * cos((p.z + .5) * 2.0944);
                float wall = smoothstep(5.7, 7.85, x);
                float dy = abs(p.y - 3);
                light += wall * (.055 + 2.1 * pow(bay, 6) / (1 + dy * dy * 2));
                light += smoothstep(-1.3, 0, p.z) * (.09 + .6 * spots) * saturate(1.2 - p.y * .1);
                light += saturate(n.y) * .3 * exp(-abs(p.z + 7.8));
                float floorY = clamp((-p.z - 10.8) * .111, 0, 1.15) + deck * .4;
                float height = p.y - floorY;
                float seats = smoothstep(10.1, 10.55, -p.z) * smoothstep(-21.9,-21.4,p.z)
                    * smoothstep(.8,1.18,x) * (1 - smoothstep(5.65,6,x));
                light *= 1 - .71 * seats * (1 - smoothstep(0,.88,height));
                light *= 1 - .36 * smoothstep(7,8,x) * saturate(1 - height);
                light *= 1 - .56 * smoothstep(5.8,7.6,x) * smoothstep(6,7,-p.z) * smoothstep(2.5,3.86,p.y) * (1 - smoothstep(3.86,4,p.y));
                float ceiling = smoothstep(6.6,7.2,p.y) * saturate(-n.y);
                light += ceiling * (.12 + .26 * pow(bay, 8));

                if (kind == 1)
                {
                    float2 wood = float2(abs(n.x) > .75 ? p.z : p.x, abs(n.y) > .75 ? p.z : p.y);
                    float grain = tex2D(_Grain, wood * float2(.71,.35)).r;
                    base *= .57 + .81 * grain;
                    if (n.y > .9 && abs(p.y - .4) < .01)
                    {
                        float shadow = tex2D(_StageShadow, (p.xz + float2(7,8)) / float2(14,10)).r;
                        float board = floor(p.x / .202 + .5);
                        float joins = abs(frac((p.z + board * 1.245) / 3.17) - .5);
                        float seam = 1 - smoothstep(0, max(.001, fwidth(p.z) * .36), joins);
                        base *= (1 - .36 * seam) * (.94 + .08 * frac(board * .618));
                        light *= (1 - .88 * shadow) * (1 - .56 * exp(-abs(p.z + 2.235) * 5));
                        light *= .46 + .76 * exp(-.32 * (p.z + 5) * (p.z + 5));
                    }
                    if (p.y <= .01) light *= 1 - .74 * exp(-abs(p.z + 7.6) * 4);
                }
                // Indirect fill cools in the shaded seating bowl.
                float3 rgb = base * light * lerp(float3(.82,.83,1.06), float3(1.08,.91,.73), deck);
                float3 warm = float3(1,.69,.36);
                float3 cool = float3(.49,.66,1);
                float3 r = reflect(-eye, n);
                float edge = pow(1 - saturate(dot(eye,n)), 3);
                if (kind == 2 || kind == 3)
                {
                    // Reflections of vertical light slots and horizontal gallery rails.
                    float slots = pow(saturate(.5 + .5 * sin(r.x * 13 + 2 * r.z)), 13);
                    // Integrate the narrow reflected lights when a pipe covers only a few pixels.
                    float blur = smoothstep(.025,.24,length(fwidth(n.xz)));
                    slots = lerp(slots, .18 + .13 * r.z, blur);
                    float rails = pow(saturate(.5 + .5 * cos(16 * r.y)), 22);
                    float roof = smoothstep(.05,.62,r.y);
                    float3 reflected = lerp(warm * .17, cool * .67, roof);
                    reflected += slots * lerp(warm, float3(1,1,1), roof) * 1.34;
                    reflected += rails * warm * .46 + edge * .23;
                    if (kind == 2) rgb = base * (.058 + .15 * light + reflected);
                    else rgb += reflected * (.045 + .71 * edge);
                }
                if (kind == 4)
                {
                    float nap = tex2D(_Grain, (p.xy + p.zy + p.xz) * 2).r;
                    rgb *= .79 + .38 * nap;
                    rgb += base * (.28 * edge + .09 * saturate(n.y) + seats * smoothstep(.58,.96,height) * (.25 + .29 * bay));
                    rgb += warm * .046 * edge * saturate(n.y + .24);
                }
                if (kind == 1)
                {
                    float sheen = pow(saturate(dot(r, dir)), 34);
                    float wash = smoothstep(1.8,2.7,p.y) * (1 - smoothstep(3.2,4,p.y));
                    rgb += warm * wall * .17 * pow(bay, 16) * wash;
                    rgb += warm * deck * (.09 * edge + .26 * sheen);
                    // Broad reflections of the stage lighting bridge in the satin floor.
                    float3 reflected = p + r * (7.4 - p.y) / max(.04,r.y);
                    float strip = exp(-.035 * (reflected.z + 2) * (reflected.z + 2));
                    float pool = .5 + .5 * cos(reflected.x * 1.65);
                    rgb += warm * .25 * pool * pool * strip * deck * saturate(n.y);
                }
                // Local contact on the stepped decks, with no extra camera or shadow map.
                if (_AureliaLeftFoot.w > 0 && n.y > .8 && abs(p.y - _AureliaLeftFoot.y) < .18)
                {
                    float2 a = p.xz - _AureliaLeftFoot.xz, b = p.xz - _AureliaRightFoot.xz;
                    float2 d = float2(dot(a,a), dot(b,b));
                    float contact = dot(exp2(-d * 39), float2(_AureliaLeftFoot.w, _AureliaRightFoot.w));
                    rgb *= 1 - min(.78, .57 * contact + .16 * exp2(-min(d.x, d.y) * 6));
                }
                return float4(rgb, 1);
            }
            ENDCG
        }
    }
}
