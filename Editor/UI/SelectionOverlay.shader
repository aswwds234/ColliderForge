Shader "Hidden/ColliderForge/SelectionOverlay" {
 Properties { _Color ("Color", Color) = (0.2,0.85,1,0.35) _ZTest ("Depth",Float) = 4 }
 SubShader { Tags { "Queue"="Transparent" } Pass { Blend SrcAlpha OneMinusSrcAlpha ZWrite Off Cull Off ZTest [_ZTest] Offset -1,-1
 CGPROGRAM
 #pragma vertex vert
 #pragma fragment frag
 #include "UnityCG.cginc"
 float4 _Color;
 struct appdata { float4 vertex:POSITION; };
 struct v2f { float4 vertex:SV_POSITION; };
 v2f vert(appdata v){v2f o;o.vertex=UnityObjectToClipPos(v.vertex);return o;}
 fixed4 frag(v2f i):SV_Target{return _Color;}
 ENDCG
 } }
}
