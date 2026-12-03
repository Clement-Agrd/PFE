#ifndef PFE_GRASS_INTERACTION_INCLUDED
#define PFE_GRASS_INTERACTION_INCLUDED

#define PFE_GRASS_BEND_POINTS 8
float4 _PFE_GrassBendPoints[PFE_GRASS_BEND_POINTS];
float4 _PFE_GrassBendParameters; // Radius, strength, vertical reach, unused.
float4 _PFE_GrassBendDirection;
float4 _PFE_GrassBendBounds; // World XZ center and squared outer radius.
int _PFE_GrassBendCount;

void PFEGrassInteraction_float(float3 PositionOS, float3 RestPositionOS, out float3 BentPositionOS)
{
    BentPositionOS = PositionOS;
#ifndef SHADERGRAPH_PREVIEW
    if (_PFE_GrassBendCount <= 0 || _PFE_GrassBendParameters.x <= 0.001) return;

    float3 rootWS = TransformObjectToWorld(float3(RestPositionOS.x, 0, RestPositionOS.z));
    float2 fromBounds = rootWS.xz - _PFE_GrassBendBounds.xy;
    if (dot(fromBounds, fromBounds) > _PFE_GrassBendBounds.z) return;
    float3 restWS = TransformObjectToWorld(RestPositionOS);
    float radius = _PFE_GrassBendParameters.x;
    float influence = 0;
    float2 push = float2(0, 0);
    [unroll]
    for (int i = 0; i < PFE_GRASS_BEND_POINTS; ++i)
    {
        if (i >= _PFE_GrassBendCount) break;
        float4 bendSample = _PFE_GrassBendPoints[i];
        float2 delta = rootWS.xz - bendSample.xz;
        float distanceXZ = length(delta);
        float radial = saturate(1 - distanceXZ / radius);
        radial = radial * radial * (3 - 2 * radial);
        float vertical = 1 - smoothstep(_PFE_GrassBendParameters.z * 0.5,
                                        _PFE_GrassBendParameters.z, abs(rootWS.y - bendSample.y));
        float weight = radial * vertical * bendSample.w;
        float2 direction = distanceXZ > 0.02 ? delta / distanceXZ : _PFE_GrassBendDirection.xz;
        push += direction * weight;
        influence = max(influence, weight);
    }
    float pushLength = length(push);
    if (influence <= 0.0001 || pushLength <= 0.0001) return;
    float flexibility = saturate((RestPositionOS.y + 0.025) / 0.65);
    flexibility *= flexibility;
    float height = max(0, restWS.y - rootWS.y);
    float amount = saturate(influence * _PFE_GrassBendParameters.y) * flexibility;
    float3 positionWS = TransformObjectToWorld(PositionOS);
    positionWS.xz += push / pushLength * height * amount * 0.95;
    positionWS.y -= height * amount * 0.65;
    BentPositionOS = TransformWorldToObject(positionWS);
#endif
}

void PFEGrassInteraction_half(half3 PositionOS, half3 RestPositionOS, out half3 BentPositionOS)
{
    float3 result;
    PFEGrassInteraction_float(PositionOS, RestPositionOS, result);
    BentPositionOS = (half3)result;
}
#endif

