// Green silhouette outline drawn around an engine part while a hand/ray hovers it.
//
// Classic "inverted hull": render the mesh again with front faces culled and every vertex
// pushed outwards along its normal. The expanded back-facing shell only survives the depth
// test where nothing else covers it, which is exactly the rim around the silhouette.
//
// Object space width is used on purpose: the engine root is scaled at runtime (the model is
// normalised to 1.4 m), so a fixed world width would need to be re-applied every resize.
// The scene builder sets _OutlineWidth from the model's own size.
Shader "EngineDemo/PartOutline"
{
    Properties
    {
        _OutlineColor ("Outline Color", Color) = (0.15, 1.0, 0.25, 1)
        _OutlineWidth ("Outline Width (object space)", Range(0, 2)) = 0.08
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Opaque"
            "RenderPipeline" = "UniversalPipeline"
            "IgnoreProjector" = "True"
            "Queue" = "Geometry+20"
        }

        Pass
        {
            Name "Outline"
            Tags { "LightMode" = "UniversalForward" }

            Cull Front
            ZWrite On
            ZTest LEqual
            Blend Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _OutlineColor;
                float _OutlineWidth;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
            };

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                float3 offsetOS = normalize(IN.normalOS) * _OutlineWidth;
                OUT.positionCS = TransformObjectToHClip(IN.positionOS.xyz + offsetOS);
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                return _OutlineColor;
            }
            ENDHLSL
        }
    }

    Fallback Off
}
