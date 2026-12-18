Shader "LingChong/DaoistSpriteHitFlashRim"
{
    Properties
    {
        [PerRendererData] _MainTex ("Sprite Texture", 2D) = "white" {}
        _Color ("Tint", Color) = (1,1,1,1)
        _FlashAmount ("Hit Flash Amount", Range(0, 1)) = 0
        _FlashColor ("Hit Flash Color", Color) = (1, 0.98, 0.92, 1)
        _RimColor ("Rim Highlight Color", Color) = (0.96, 0.80, 0.36, 0.85)
        _RimStrength ("Rim Strength", Range(0, 1)) = 0.25
    }

    SubShader
    {
        Tags
        {
            "Queue"="Transparent"
            "IgnoreProjector"="True"
            "RenderType"="Transparent"
            "PreviewType"="Plane"
            "CanUseSpriteAtlas"="True"
        }

        Cull Off
        Lighting Off
        ZWrite Off
        Blend One OneMinusSrcAlpha

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            struct appdata_t
            {
                float4 vertex   : POSITION;
                float4 color    : COLOR;
                float2 texcoord : TEXCOORD0;
            };

            struct v2f
            {
                float4 vertex   : SV_POSITION;
                fixed4 color    : COLOR;
                float2 texcoord : TEXCOORD0;
            };

            sampler2D _MainTex;
            float4 _MainTex_TexelSize;
            fixed4 _Color;
            float _FlashAmount;
            fixed4 _FlashColor;
            fixed4 _RimColor;
            float _RimStrength;

            v2f vert(appdata_t IN)
            {
                v2f OUT;
                OUT.vertex = UnityObjectToClipPos(IN.vertex);
                OUT.texcoord = IN.texcoord;
                OUT.color = IN.color * _Color;
                return OUT;
            }

            fixed4 frag(v2f IN) : SV_Target
            {
                fixed4 c = tex2D(_MainTex, IN.texcoord) * IN.color;
                // Cheap 4-tap alpha edge detection for crisp 3-layer separation rim light
                float edge = 0.0;
                if (_RimStrength > 0.001 && c.a > 0.1)
                {
                    float aL = tex2D(_MainTex, IN.texcoord + float2(-_MainTex_TexelSize.x * 2.0, 0)).a;
                    float aR = tex2D(_MainTex, IN.texcoord + float2( _MainTex_TexelSize.x * 2.0, 0)).a;
                    float aU = tex2D(_MainTex, IN.texcoord + float2(0,  _MainTex_TexelSize.y * 2.0)).a;
                    float aD = tex2D(_MainTex, IN.texcoord + float2(0, -_MainTex_TexelSize.y * 2.0)).a;
                    edge = saturate(1.0 - min(min(aL, aR), min(aU, aD)));
                }

                fixed3 rgb = lerp(c.rgb, _RimColor.rgb, edge * _RimStrength * _RimColor.a);
                rgb = lerp(rgb, _FlashColor.rgb, saturate(_FlashAmount));
                return fixed4(rgb * c.a, c.a);
            }
            ENDCG
        }
    }
}
