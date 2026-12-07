#ifndef PFE_PAINTED_GRASS_INTERACTION_INCLUDED
#define PFE_PAINTED_GRASS_INTERACTION_INCLUDED
#include "Assets/Shaders/GrassPastel/GrassInteraction.hlsl"
void PFE_BendPaintedGrass(inout float3 positionWS, float3 rootWS, float tip)
{
    if (_PFE_GrassBendCount <= 0 || _PFE_GrassBendParameters.x < .001) return;
    float2 fromBounds=rootWS.xz-_PFE_GrassBendBounds.xy;
    if (dot(fromBounds,fromBounds)>_PFE_GrassBendBounds.z) return;
    float influence=0;float2 push=0;
    [unroll] for(int i=0;i<8;i++)
    {
        if(i>=_PFE_GrassBendCount)break;
        float4 bendSample=_PFE_GrassBendPoints[i];float2 delta=rootWS.xz-bendSample.xz;float d=length(delta);
        float w=saturate(1-d/_PFE_GrassBendParameters.x);w=w*w*(3-2*w);
        w*=1-smoothstep(_PFE_GrassBendParameters.z*.5,_PFE_GrassBendParameters.z,abs(rootWS.y-bendSample.y));w*=bendSample.w;
        push+=(d>.02?delta/d:_PFE_GrassBendDirection.xz)*w;influence=max(influence,w);
    }
    float len=length(push);if(len<.0001)return;
    float height=max(0,positionWS.y-rootWS.y);float amount=saturate(influence*_PFE_GrassBendParameters.y)*tip*tip;
    positionWS.xz+=push/len*height*amount*.95;positionWS.y-=height*amount*.65;
}
#endif
