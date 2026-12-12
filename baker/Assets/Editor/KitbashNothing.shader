// Draws nothing, casts no shadow: the character bake swaps it onto material slots it leaves
// out of a capture (a helmet's face shield, to capture the helmet behind it on its own).
Shader "Hidden/KitbashNothing"
{
    SubShader
    {
        Tags { "Queue" = "Geometry" }
        Pass
        {
            ColorMask 0
            ZWrite Off
            ZTest Never
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            float4 vert(float4 p : POSITION) : SV_POSITION { return UnityObjectToClipPos(p); }
            fixed4 frag() : SV_Target { discard; return 0; }
            ENDCG
        }
    }
}
