Shader "Hidden/Aura/Proof/Night"
{
    Properties { [PerRendererData] _MainTex("Canvas",2D)="white"{} }
    SubShader
    {
        Tags { "Queue"="Transparent" }
        Cull Off ZWrite Off ZTest [unity_GUIZTestMode]
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Foil.cginc"
            float4 frag(Surface i):SV_Target
            {
                float2 p=i.xy*float2(1920,1080);
                float2 q=p-float2(960,565);
                float3 col=float3(.029,.034,.072)+float3(.069,.099,.159)*spot(length(q*float2(.71,1))/557);
                col+=float3(.055,.021,.065)*spot(length(q-float2(505,-148))/465);
                float2 cell=floor(p/33);
                float seed=hash21(cell);
                float2 center=frac(p/33)-.22-.56*float2(seed,hash21(cell+38));
                float dust=star(center,seed>.958?.24:.07)*seed*.44;
                float2 arc=rot(q,-.236)*float2(1,2.98);
                float orbits=ring(arc,997,1.7)+ring(arc,1031,.9)+ring(arc,1074,1.3);
                orbits+=ring(q,962,.8)+ring(q,935,.6);
                col+=(dust+.065*orbits)*float3(.99,.85,.64)*smoothstep(100,212,p.y)*(1-smoothstep(861,1013,p.y));
                col+=.014*(hash21(floor(p))-.5);
                float inset=1-smoothstep(766,882,abs(q.x));
                col+=float3(.29,.26,.2)*stroke(p.y-124,.63)*inset;
                float2 logo=p-float2(151,70);
                col+=float3(.96,.81,.56)*(star(logo,36)*2+star(rot(logo,.7854),18)+
                     ring(logo,20,1)+ring(rot(logo,.54)*float2(.82,2.3),25,1));
                return float4(col,1);
            }
            ENDCG
        }
    }
}
