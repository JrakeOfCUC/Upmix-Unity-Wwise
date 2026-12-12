Shader "Upmix/Hall Interior"
{
    Properties { _Overhead ("Hide in plan view", Float) = 0 }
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

            float _Overhead;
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
                o.finish = v.color;
                return o;
            }

            float hash(float2 p)
            {
                float3 a = frac(p.xyx * float3(.1031, .103, .0973));
                a += dot(a, a.yzx + 33.33);
                return frac((a.x + a.y) * a.z);
            }

            float noise(float2 p)
            {
                float2 f = frac(p);
                p = floor(p);
                f = f * f * (3 - 2 * f);
                return lerp(lerp(hash(p), hash(p + float2(1,0)), f.x),
                            lerp(hash(p + float2(0,1)), hash(p + 1), f.x), f.y);
            }

            float4 frag(Varyings i) : SV_Target
            {
                float3 p = i.world;
                float3 n = normalize(i.normal);
                float3 eye = normalize(_WorldSpaceCameraPos - p);
                float3 base = GammaToLinearSpace(i.finish.rgb);
                int kind = (int)round(i.finish.a * 255);
                if (kind == 5) return float4(base * 1.85, 1);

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
                    wood.x += .026 * noise(wood * float2(4,1.3));
                    base *= .76 + .26 * noise(wood * float2(78,3)) + .19 * noise(wood * float2(310,7));
                    if (n.y > .9 && abs(p.y - .4) < .01)
                    {
                        // Soft pools from the overhead lights, with contact shadows for fixed props.
                        float2 piano = (p.xz - float2(-3.9,-4.5)) * float2(.83,1.1);
                        float2 left = p.xz - float2(2.22,-3.51);
                        float2 right = p.xz - float2(3.78,-4.42);
                        float shade = .84 * exp(-dot(piano,piano)) + .74 * exp(-dot(left,left)*4) + .74 * exp(-dot(right,right)*4);
                        light *= (1 - shade) * (1 - .56 * exp(-abs(p.z + 2.235) * 5));
                        light *= .56 + .62 * exp(-.32 * (p.z + 5) * (p.z + 5));
                    }
                    if (p.y <= .01) light *= 1 - .74 * exp(-abs(p.z + 7.6) * 4);
                }
                float3 rgb = base * light * lerp(float3(.96,.91,.94), float3(1.07,.94,.81), deck);
                float3 r = reflect(-eye, n);
                float edge = pow(1 - saturate(dot(eye,n)), 3);
                if (kind == 2 || kind == 3)
                {
                    // Reflections of vertical light slots and horizontal gallery rails.
                    float slots = pow(saturate(.5 + .5 * sin(r.x * 12 + 2 * r.z)), 10);
                    float rails = pow(saturate(.5 + .5 * cos(16 * r.y)), 18);
                    float shine = slots + rails * .44 + edge * .27;
                    if (kind == 2) rgb = base * (.1 + .27 * light + 1.24 * shine);
                    else rgb += float3(.94,.73,.54) * (.017 + shine * (.13 + .37 * edge));
                }
                if (kind == 4) rgb += base * (.22 * edge + .09 * saturate(n.y) + seats * smoothstep(.58,.96,height) * (.18 + .23 * bay));
                if (kind == 1) rgb += float3(1,.76,.49) * deck * (.07 * edge + .22 * pow(saturate(dot(r, dir)), 25));
                return float4(rgb, 1);
            }
            ENDCG
        }
    }
}
