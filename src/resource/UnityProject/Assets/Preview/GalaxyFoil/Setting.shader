Shader "Hidden/Aura/Proof/Galaxy Setting"
{
    Properties
    {
        [PerRendererData] _MainTex ("Canvas",2D)="white"{}
        [NoScaleOffset] _Ornaments ("Jeweller's sheet",2D)="black"{}
        [Enum(Morning,0,Solar,1,Moon,2)] _Motif ("Insignia", Float) = 0
        _Metal ("Metal",Color) = (.9,.76,.49,1)
        _Enamel ("Enamel",Color) = (.18,.27,.6,1)
        _Iridescence ("Iridescence",Range(0,1.5))=.92
        _ClaspHeight ("Clasp height",Range(140,242))=216
        _Luster ("Jewel luster",Range(0,1.5))=1
        [Header(Sheet regions in pixels from top left)]
        _Clasp ("Side clasp",Vector)=(12,1,286,1241)
        _Mount ("Cost bezel",Vector)=(354,15,402,405)
        _Emblem ("Crest",Vector)=(795,11,417,417)
        _Guard ("Corner guard",Vector)=(406,440,692,542)
        _Finial ("Foot ornament",Vector)=(264,1029,964,153)
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" }
        Cull Off ZWrite Off ZTest [unity_GUIZTestMode] Blend One OneMinusSrcAlpha
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #include "Foil.cginc"
            float _Motif, _Iridescence, _Luster, _ClaspHeight;
            float4 _Metal, _Enamel, _Ornaments_TexelSize;
            float4 _Clasp, _Mount, _Emblem, _Guard, _Finial;
            sampler2D _MainTex, _Ornaments;

            // Accumulate premultiplied coverage so the chamfer, translucent enamel and
            // thin wires remain legible on both dark and light panoramas.
            void coat(inout float4 frame, float3 color, float opacity)
            {
                frame=lerp(frame,float4(color,1),saturate(opacity));
            }

            // The jewel and its contact shadow occupy the same atlas region. The prism
            // follows the bevel's light values and leaves deep blue and ruby facets intact.
            void mount(inout float4 frame, float2 local, float4 region, float2 size,
                       float3 reflection, float strength)
            {
                float2 norm=local/size;
                float2 texel=region.zw*_Ornaments_TexelSize.xy;
                float2 uv=(region.xy+region.zw*.5)*_Ornaments_TexelSize.xy+norm*texel;
                uv.y=1-uv.y;
                float4 paint=tex2D(_Ornaments,uv);
                float shadow=tex2D(_Ornaments,uv+float2(-.65,1.85)*texel/size).a;
                float border=saturate(min(size.x*.5-abs(local.x),size.y*.5-abs(local.y))+.5);
                float brightness=dot(paint.rgb,float3(.36,.54,.10));
                float edge=smoothstep(.31,.84,brightness);
                float glint=smoothstep(.69,.98,brightness)*strength;
                float3 jewel=paint.rgb*(1.01+.14*(brightness-.62));
                jewel=lerp(jewel,reflection*(.39+brightness*.76),strength*edge*.38);
                jewel+=(1-jewel)*glint*.56;
                coat(frame,float3(.014,.007,.043),shadow*.88*border);
                coat(frame,jewel,smoothstep(.047,.903,paint.a)*border);
            }

            float4 frag(Surface i):SV_Target
            {
                // 32 design units beyond each side are reserved for the ornaments.
                float2 p=i.xy*float2(544,810)-32;
                float2 q=p-float2(240,373);
                float2 a=abs(q);
                float2 b=float2(240,373)-a;
                float d=-bevel(q,float2(240,373),13);
                float u=sweep(i.xy,i.light.xy);
                float spark=spot(u*5)+.6*spot((u-.42)*8)+.5*spot((u+.5)*8);
                float film=i.light.z*_Iridescence;
                float3 spectrum=prism(1.23*u+.42*i.xy.y+.36*i.light.y+.18*sin(.02*p.y));
                float3 metal=lerp(_Metal.rgb,spectrum,saturate(film*(.27+.62*spark)));
                metal=metal*(.81+.135*cos(.019*p.y+.012*p.x)+.18*spark*film)+.046;
                float3 enamel=_Enamel.rgb;
                float4 frame=0;

                // Recessed strip of coloured enamel between the outer gilt and inner wire.
                coat(frame,float3(.018,.014,.042),stroke(d-6,6.6)*.92);
                coat(frame,metal*(.44+.76*spot((d-1.95)*.8)),stroke(d-2.65,2.24));
                coat(frame,enamel*(.52+.43*spot((d-5.9)*1.3)),stroke(d-6.8,1.96));
                coat(frame,metal,stroke(d-9.4,.82));
                coat(frame,metal,stroke(d-13,.47)*.61);

                float y=p.y;
                float divider=abs(y-514)+10*sqrt(a.x/234);
                float guards=smoothstep(12,26,b.x);
                float header=stroke(y-82,.78)*smoothstep(90,139,p.x)*guards*(1-i.light.w*.90);
                float rule=(stroke(y-514,.81)+stroke(divider-10,.64))*guards*(1-i.light.w);
                coat(frame,metal,header+rule);
                float2 center=p-float2(240,514);
                float solid=1-i.light.w;
                float bezel=diamond(center,float2(25,9));
                float stone=diamond(center,float2(12,8));
                float3 inset=lerp(enamel,metal,.20+.45*step(0,center.y)*step(0,center.x));
                coat(frame,enamel*.23,solid*(1-smoothstep(-1,0,bezel)));
                coat(frame,inset*(.62+.55*step(center.y,0)),solid*(1-smoothstep(-1,0,stone)));
                coat(frame,metal,solid*(stroke(bezel,1.15)+stroke(stone,.92)));
                float studs=diamond(float2(a.x-37,center.y),float2(5,3));
                coat(frame,metal*1.14,solid*(1-smoothstep(-.6,.6,studs)));

                // The panorama threads through the fine rail, behind the raised hardware.
                float2 uv=(p-BleedOrigin)/BleedSize;
                float3 subject=tex2D(_MainTex,float2(uv.x,1-uv.y)).rgb;
                float bright=_Motif<.5?max(subject.r,subject.b*.78):_Motif<1.5?subject.g:subject.r;
                float foreground=smoothstep(.29,.57,bright)*smoothstep(99,148,y)*(1-smoothstep(419,490,y));
                float overlap=_Motif>1.5 && q.x>0 ? smoothstep(-1,5,b.x) : smoothstep(-10,-3,b.x);
                coat(frame,subject,foreground*(1-smoothstep(10,16,b.x))*overlap*i.light.w);

                // Mirror the outer L profile. Shorter shoulders leave space for the rank
                // and the number. The foot tapers below the last line of typesetting.
                float shine=saturate(film*_Luster*(.26+.75*spark));
                float guardWidth=y<373 ? 68:113;
                float2 guardSize=_Guard.zw*(guardWidth/_Guard.z);
                float2 corner=float2(b.x,-b.y)+float2(1.5,-1.5)-guardSize*float2(.5,-.5);
                mount(frame,corner,_Guard,guardSize,spectrum,shine);
                mount(frame,p-float2(51,46),_Mount,_Mount.zw*(78/_Mount.z),spectrum,shine*.73);
                mount(frame,p-float2(423,46),_Emblem,_Emblem.zw*(61/_Emblem.z),spectrum,shine);
                mount(frame,p-float2(240,728),_Finial,_Finial.zw*(218/_Finial.z),spectrum,shine);

                // Side mounts stay pinned to the actual edge as the light moves.
                float2 side=float2(b.x-5,p.y-(q.x<0 ? 370:236));
                float2 size=_Clasp.zw*(_ClaspHeight/_Clasp.w);
                // The lower tip shares a few transparent columns with the horizontal ornament.
                float trim=1-smoothstep(.26,.40,side.x/size.x)*smoothstep(.28,.34,side.y/size.y);
                float4 hardware=0;
                mount(hardware,side,_Clasp,size,spectrum,shine);
                frame=frame*(1-hardware.a*trim)+hardware*trim;

                // Place the highlight on the high facet, away from the coloured core.
                float2 facet=side-size*(_Motif<.5?float2(-.026,-.056):
                                        _Motif<1.5?float2(-.046,-.064):float2(.045,-.036));
                float3 jewelleryLight=lerp(_Metal.rgb,spectrum,.43);
                coat(frame,jewelleryLight*1.34,flare(facet,14)*shine*.59);
                float flash=.64*flare(b-float2(3,115),18)+.71*flare(b-float2(3,218),13);
                flash+=.83*flare(b-float2(106,3),19)+flare(center+float2(3,3),10)*solid;
                coat(frame,spectrum*1.33,flash*(.09+.9*spark)*film);
                return frame*float4(i.tint.rgb,1)*i.tint.a;
            }
            ENDCG
        }
    }
}
