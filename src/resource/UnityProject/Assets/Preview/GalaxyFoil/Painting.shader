Shader "Hidden/Aura/Proof/Galaxy Painting"
{
    Properties
    {
        [PerRendererData] _MainTex("Illustration",2D)="white"{}
        [Enum(Morning,0,Solar,1,Moon,2)] _Motif ("Engraving", Float) = 0
        _Ink ("Lacquer", Color) = (.04,.06,.14,1)
        _Focus ("Light origin in picture", Vector) = (.5,.5,0,0)
        _Glints ("Two picked details",Vector) = (.2,.3,.8,.5)
        _Foil ("Film",Range(0,2))=1
        _Depth ("Emboss",Range(0,2))=1
        _Lines ("Etching",Range(0,2))=1
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" }
        Cull Off ZWrite Off ZTest [unity_GUIZTestMode] Blend SrcAlpha OneMinusSrcAlpha
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #include "Foil.cginc"
            sampler2D _MainTex;
            float4 _Ink,_Focus,_Glints;
            float _Motif,_Foil,_Depth,_Lines;
            float3 pigment(float2 uv) {return tex2D(_MainTex,float2(uv.x,1-uv.y)).rgb;}
            float height(float2 uv){return dot(pigment(uv),float3(.34,.53,.13));}
            float measure(float n) {return abs(frac(n+.5)-.5);}
            float engrave(float2 p,float2 tilt)
            {
                float r=length(p);
                float phi=atan2(p.y,p.x+.00001);
                if (_Motif < .5)
                {
                    // Armillary meridians, ticks on the limb, five-line stave.
                    float dial=ring(p,162,.7)+ring(p,178,.45)+ring(p,182,.4);
                    float marks=step(.42,abs(frac(64*phi/6.28318)-.5))*stroke(r-169,4);
                    float arc=length(rot(p-tilt*4,-.37)*float2(.78,2.5));
                    float staff=stroke(measure(arc*.13)*7.69,.95)*stroke(arc-169,16);
                    return saturate(dial+marks+staff);
                }
                if (_Motif < 1.5)
                {
                    // Unequal rays reflected in the ruptured blades.
                    float a=phi*24/3.14159;
                    float blades=stroke(measure(a)*max(1,r)/7.64,.65)*smoothstep(70,240,r);
                    float crown=abs(frac(a*.25)-.5)*82+103;
                    return saturate(blades+stroke(r-crown,.65)+.5*stroke(r-crown-9,.6));
                }
                // Tidal ripples and a small chain of moon phases.
                float tide=length((p-float2(0,212)-tilt*6)*float2(.36,1));
                float ripples=stroke(measure(tide/14)*14,.55)*smoothstep(80,280,p.y)*(1-smoothstep(54,236,p.x));
                float band=ring(p,112,.62)+.6*ring(p,121,.52);
                float2 orb=float2(r-112,(frac(phi*2.54648+.5)-.5)*44);
                float crescent=smoothstep(3,4.6,length(orb+float2(2.7,-1)))*(1-smoothstep(4,5,length(orb)));
                return saturate(.7*ripples+band+crescent);
            }
            float4 frag(Surface i):SV_Target
            {
                float2 p=i.xy*float2(480,746);
                float2 tilt=i.light.xy;
                float alt=i.light.w;
                float side=_Motif>1.5?466:430;
                float2 size=alt>.5?BleedSize:side.xx;
                float2 origin=alt>.5?BleedOrigin:float2(240,298)-size*.5;
                float2 uv=(p-origin)/size;
                float3 ink=_Ink.rgb;
                float3 col=pigment(uv);
                float frame=bevel(p-float2(240,373),float2(240,373),18);
                float field=smoothstep(74,87,p.y)*(1-smoothstep(494,542,p.y));
                float2 q=(uv-_Focus.xy)*size;
                float2 dp=1.3/size;
                float2 grad=float2(height(uv+float2(dp.x,0))-height(uv-float2(dp.x,0)),
                                   height(uv+float2(0,dp.y))-height(uv-float2(0,dp.y)));
                float3 normal=normalize(float3(-grad*_Depth*3,1));
                float3 light=normalize(float3(-.32+1.45*tilt.x,-.65-tilt.y,1));
                float emboss=dot(normal,light)-light.z;
                float metal=_Motif>1.5 ? smoothstep(.29,.95,col.g) : smoothstep(.18,.85,col.r)*smoothstep(-.1,.16,col.r-col.b);
                float mask=saturate(.14+metal*.83+.46*length(grad));
                float d=sweep(i.xy,tilt)+.052*normal.x-.056*normal.y;
                float film=spot(d*5.7)+.48*spot((d-.29)*10)+.18*spot((d+.4)*9);
                float3 chroma=prism(1.94*d+.57*i.xy.y+.36*tilt.y+.21*normal.x);
                float3 rim=metal*(_Motif<1.5?float3(1,.78,.52):float3(.74,.9,1));
                float lines=engrave(q,tilt)*_Lines;
                float sheen=film*(.47*mask+.35*lines);
                float3 shine=(chroma-.57*col)*sheen+emboss*mask*(.16+rim*.13);
                shine+=chroma*lines*(.045+.07*spot(d*3));
                float hot=flare(q,(1+film)*22)+.94*flare((uv-_Glints.xy)*size,26)+flare((uv-_Glints.zw)*size,20);
                shine+=(.27+.62*film)*hot*chroma;

                // Grain is attached to paper, so the points catch light without crawling.
                float2 cell=floor(p/29);
                float seed=hash21(cell);
                float2 offset=frac(p/29)-.26-.48*float2(seed,hash21(cell.yx+6));
                shine+=step(.71,seed)*star(offset,.09+.28*seed)*chroma*spot((d+seed-.85)*8);
                shine-=max(0,shine)*col*.84;
                col=saturate(col+shine*_Foil*i.light.z*field*(.80+.34*length(tilt)));

                // Typesetting sits above the light. Panorama continues through the dark ink.
                float shade=alt>.5 ? smoothstep(451,548,p.y)*(.81-.37*smoothstep(590,768,p.y)) : smoothstep(504,515,p.y);
                col=lerp(col,ink*(.62+.8*(1-i.xy.y)),shade);
                float upper=alt>.5 ? smoothstep(56,103,p.y) : smoothstep(64,85,p.y);
                col=lerp(ink*(1.55-.6*i.xy.x),col,upper);
                col*=1-.16*smoothstep(.39,.52,abs(i.xy.x-.5));
                return float4(col,1-smoothstep(-1.4,0,frame))*i.tint;
            }
            ENDCG
        }
    }
}
