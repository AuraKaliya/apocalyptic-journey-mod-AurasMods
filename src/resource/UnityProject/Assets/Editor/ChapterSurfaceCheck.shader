Shader "Hidden/AuraTests/ChapterSurface"
{
    Properties
    {
        [MainTexture] _BaseMap ("Face", 2D) = "white" {}
        [HideInInspector] _MainTex ("Legacy", 2D) = "white" {}
    }
    SubShader
    {
        Tags { "Queue"="Transparent" }
        Pass
        {
            Cull Off ZWrite Off Blend SrcAlpha OneMinusSrcAlpha
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            sampler2D _BaseMap;
            struct vertex { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; };
            vertex vert(appdata_base input)
            {
                vertex v;
                v.pos = UnityObjectToClipPos(input.vertex);
                v.uv = input.texcoord.xy;
                return v;
            }
            fixed4 frag(vertex v) : SV_Target { return tex2D(_BaseMap, v.uv); }
            ENDCG
        }
    }
}
