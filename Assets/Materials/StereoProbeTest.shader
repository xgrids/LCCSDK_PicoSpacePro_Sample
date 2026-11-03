// TEMP DIAGNOSTIC SHADER -- single-variable experiment. DELETE after use.
//
// Purpose: decide whether a CGPROGRAM + UnityCG.cginc shader can get the multiview
// variant at all in this build, independent of how the draw is issued.
//
// The earlier cube test used URP Lit, which changed TWO things at once versus our
// splats: the shader language/includes AND the draw path. The include path has since
// been ruled out -- HLSLSupport.cginc:22-24 and URP's UnityInput.hlsl:12-14 gate
// UNITY_STEREO_MULTIVIEW_ENABLED on a byte-for-byte identical condition. So this
// shader keeps the language fixed (CGPROGRAM, exactly like LCCSwan) and changes only
// the draw path: put it on a normal cube with a MeshRenderer so URP draws it through
// DrawRenderers inside its own XR pass.
//
// Expected readings:
//   GREEN (left) / BLUE (right) -> CGPROGRAM CAN get multiview. The variant is in the
//                                 APK and per-eye routing works. Therefore the fault is
//                                 our detached-CommandBuffer draw path.
//                                 Fix = RecordRenderGraph, NOT a shader rewrite.
//   RED (both eyes)             -> CGPROGRAM cannot get the variant in this build
//                                 config, even on URP's own draw path. Fix = convert
//                                 LCCSwan to HLSLPROGRAM + URP core.
//   Same colour in both eyes     -> variant active but gl_ViewID_OVR not routing.
Shader "Xgrids/StereoProbeTest"
{
    SubShader
    {
        Tags { "RenderType"="Opaque" }

        Pass
        {
            ZWrite On
            Cull Back

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            // Mirrors LCCSwan's pragma set as closely as is meaningful, so that whatever
            // governs variant generation there governs it here too.
            #pragma multi_compile_instancing
            #pragma multi_compile __ STEREO_MULTIVIEW_ON STEREO_INSTANCING_ON
            #include "UnityCG.cginc"

            struct VertexInput
            {
                float4 vertex : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varying
            {
                float4 vertex : SV_POSITION;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varying vert(VertexInput v)
            {
                Varying o = (Varying)0;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);

                // Same form LCCSwan uses: rely on UNITY_MATRIX_VP resolving per-eye.
                float4 posW = mul(unity_ObjectToWorld, v.vertex);
                o.vertex = mul(UNITY_MATRIX_VP, posW);
                return o;
            }

            half4 frag(Varying i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);

#if defined(UNITY_STEREO_MULTIVIEW_ENABLED)
                return unity_StereoEyeIndex == 0 ? half4(0,1,0,1) : half4(0,0,1,1);
#elif defined(UNITY_STEREO_INSTANCING_ENABLED)
                return unity_StereoEyeIndex == 0 ? half4(1,1,0,1) : half4(1,0,1,1);
#else
                return half4(1,0,0,1);
#endif
            }
            ENDCG
        }
    }
}
