Shader "Hidden/Aura/BattlefieldSurface"
{
    Properties
    {
        [PerRendererData] _MainTex ("Colour", 2D) = "white" {}
        _Mirror ("Water line and depth", Vector) = (0,1,0,0)
        _Mood ("Motif, stacks, atlas, strength", Vector) = (0,0,0,1)
        _Phase ("Clock, drift, response, sweep", Vector) = (0,0,0,0)
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "IgnoreProjector"="True" }
        ZWrite Off Cull Off Lighting Off
        Blend SrcAlpha OneMinusSrcAlpha
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #include "UnityCG.cginc"
            sampler2D _MainTex;
            float4 _MainTex_TexelSize, _Mood, _Phase, _Mirror;
            struct v2f { float4 pos:SV_POSITION; float2 uv:TEXCOORD0; half4 color:COLOR0; float depth:TEXCOORD1; };
            v2f vert(appdata_full v)
            {
                v2f o;
                o.pos=UnityObjectToClipPos(v.vertex);
                o.uv=v.texcoord.xy;o.color=v.color;
                o.depth=(_Mirror.x-mul(unity_ObjectToWorld,v.vertex).y)*_Mirror.y;
                return o;
            }
            float band(float d,float radius) { return 1-smoothstep(0,radius,abs(d)); }
            fixed4 frag(v2f i):SV_Target
            {
                if(_Mood.z>1.5)
                {
                    // Borrow the current sprite UVs, including packed atlas sprites. Fade entirely below the platform.
                    fixed4 sprite=tex2D(_MainTex,i.uv);
                    float water=smoothstep(.0,.06,i.depth)*(1-smoothstep(.06,1,i.depth));
                    float ripple=.88+.12*_Phase.y*sin(floor(75*i.depth)*1.31+_Phase.x*2.2);
                    sprite.rgb*=(_Mood.x<2.5?float3(.54,.94,.82):float3(.69,.78,1));
                    sprite.a*=water*ripple*.30;
                    return sprite*i.color;
                }
                float2 q=i.uv;
                float u=q.x,v=1-q.y,t=_Phase.x,drift=_Phase.y,hit=_Phase.z;
                float strength=_Mood.w,level=_Mood.y;
                float3 add=0;
                if(_Mood.z<.5)
                {
                    if(_Mood.x<1.5)
                    {
                        // Clouds above the skyline. The inverse falloff excludes the solar disc.
                        float2 delta=float2(u-.54125,(v-.2644)*.5625);
                        float d=length(delta);
                        float cloud=band(v-.25,.32)*smoothstep(.033,.12,d);
                        float hot=band(v-.52,.125)*(.25+.075*level);
                        q.x+=drift*(.003*cloud*sin(t*.37+v*9)+.00085*hot*(sin(v*164+t*3.8)+sin(u*157-v*67+t*4.3)));
                        q.y+=drift*cloud*(.0019*sin(t*.58+u*18)+max(level-6,0)*.003);
                        float wake=band(d-.038,.065)*(.026+.007*level)*(.81+.19*drift*sin(t*1.84));
                        add=float3(1,.46,.16)*strength*wake;
                    }
                    else if(_Mood.x<2.5)
                    {
                        // Two local vertical curtains of water. Keep the stone portal and tree still.
                        float falls=(band(u-.164,.034)+band(u-.89,.032))*band(v-.85,.156);
                        q.x+=falls*drift*.0016*sin(v*48-u*177+t*8);
                        float stream=pow(saturate(.5+.5*sin(v*42-t*7+sin(u*420)*4)),5);
                        add=falls*drift*float3(.23,.65,.57)*stream*.52;
                        q.y+=band(v-.24,.23)*band(u-.532,.17)*drift*.00075*sin(42*u+t);
                    }
                    else
                    {
                        float clouds=band(v-.55,.38)*smoothstep(.111,.19,abs(u-.515));
                        q.x+=drift*clouds*.003*sin(v*11+t*.31);
                        float beam=band(u-.742,.003)+band(u-.755,.002)+band(u-.838,.003);
                        add=float3(.6,.72,1)*drift*beam*band(v-.683,.31)*pow(saturate(sin(t*3+v*18)),6)*.45;
                    }
                }
                else if(v>.625 && v<.875)
                {
                    float depth=(v-.625)*4;
                    if(_Mood.x>1.5)
                    {
                        // Reflection only. Never pull a sample across the stone lip or into a neighbouring cell.
                        float water=smoothstep(_Mood.x<2.5?.167:.097,.23,depth);
                        float stripe=floor(depth*151);
                        float wave=sin(stripe*.49+t*1.35+sin(u*39+stripe*.07-t*.44))+.45*sin(stripe*1.88-t*2.7);
                        q.x+=wave*water*drift*(.0008+.0017*depth+.0022*hit);
                        float path=band(u-.525,.18+depth*.15);
                        float shine=pow(saturate(sin(u*31+wave*2+stripe*1.63+t)),10);
                        add=water*path*(.08+.12*hit)*drift*shine*(_Mood.x<2.5?float3(.6,1,.85):float3(.78,.81,1));
                    }
                    else
                    {
                        float pathway=band(depth-.054,.043);
                        float wave=band(abs(u-.5)-_Phase.w*.62,.1)*hit;
                        add=float3(1,.38,.04)*pathway*strength*(wave*.91+max(0,level-5)*.042);
                    }
                }
                else if(v>=.877 && _Mood.x<1.5)
                {
                    float flow=.5+.5*sin(t*4+q.y*62+q.x*13);
                    add=float3(1,.63,.22)*strength*(drift*.24*flow+hit*.45);
                }
                else if(v<.625 && _Mood.x>1.5 && _Mood.x<2.5)
                {
                    float tip=band(v-.109,.11)+band(v-.51,.105);
                    q.x+=.0017*drift*tip*sin(t*1.46+v*21+u*11);
                }
                float2 edge=abs(_MainTex_TexelSize.xy)*.501;
                fixed4 c=tex2D(_MainTex,clamp(q,edge,1-edge));
                c.rgb+=add;
                return c*i.color;
            }
            ENDCG
        }
    }
}
