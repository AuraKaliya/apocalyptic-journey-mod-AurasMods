#include "UnityCG.cginc"

// Design space is 480 x 746 with the origin in the upper left.
struct InputVertex { float4 vertex:POSITION; float2 uv:TEXCOORD0; float4 light:TEXCOORD1; float4 tint:COLOR; };
struct Surface { float4 vertex:SV_POSITION; float2 xy:TEXCOORD0; float4 light:TEXCOORD1; float4 tint:COLOR; };
Surface vert(InputVertex v)
{
    Surface o;
    o.vertex = UnityObjectToClipPos(v.vertex);
    o.xy = float2(v.uv.x,1-v.uv.y);
    o.light = v.light;
    o.tint = v.tint;
    return o;
}
float spot(float x) { return exp2(-x*x); }
float stroke(float d,float w) { return 1-smoothstep(w-.65,w+.65,abs(d)); }
float bevel(float2 p,float2 wh,float n)
{
    float2 d=abs(p)-wh;
    return max(max(d.x,d.y), (d.x+d.y+n)*.70710678);
}
float ring(float2 p,float r,float w) {return stroke(length(p)-r,w);}
float diamond(float2 p,float2 wh) {return (dot(abs(p),1/wh)-1)*min(wh.x,wh.y);}
float2 rot(float2 p,float a)
{
    float s,c; sincos(a,s,c);
    return float2(p.x*c-p.y*s,p.y*c+p.x*s);
}
float3 prism(float t)
{
    return .765+.235*cos(6.283185*(t+float3(.13,-.185,-.463)));
}
float hash21(float2 p)
{
    float3 q=frac(p.xyx*float3(.1031,.1030,.0973));
    q+=dot(q,q.yzx+33.33);
    return frac((q.x+q.y)*q.z);
}
float star(float2 p, float r)
{
    p=abs(p)/r;
    return saturate(1.35-1.35*(p.x+p.y+15*p.x*p.y));
}
float flare(float2 p, float r)
{
    return star(p,r)+.65*star(rot(p,.785398),r*.48)+.4*exp2(-dot(p,p)*12/(r*r));
}
float sweep(float2 xy, float2 tilt)
{
    return dot(xy-.5,float2(.87,.62)) + .11 - dot(tilt,float2(.55,.39));
}
static const float2 BleedOrigin = float2(-10,52);
static const float2 BleedSize = float2(500,750);
