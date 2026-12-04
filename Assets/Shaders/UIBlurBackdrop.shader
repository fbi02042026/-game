// 【2026-12-04 主人拍板】Newstage 模糊背景 shader：
// 把选中章节横图铺在章节列表底层，模糊 + 去饱和 + 压暗，衬托前面的行/文字。
// 切章渐变（旧图淡出/新图淡入）由 C#（NewStageBackdrop.cs）用 CanvasGroup 双层交叉完成，
// shader 本身无状态、不参与动画，切材质参数也不在这里做。
//
// 写法沿用项目在用的 CGPROGRAM + UnityCG.cginc 口径（见 BattleNightVignette.shader 头注释），
// 另加 UnityUI.cginc 的 UnityGet2DClipping 以支持 UGUI RectMask2D/CilpRect 裁剪。
//
// ⚠ 采样注意：模糊核按 _MainTex 的 texel 偏移取样，超出 sprite 矩形会取到贴图边缘（clamp）。
// 章节图是独立贴图（非图集打包），边缘取样安全；若以后换进图集，边缘会出现邻图串色，
// 那时要么改独立贴图、要么把 _Radius 调小。
Shader "PixelTown/UI/BlurBackdrop"
{
    Properties
    {
        [PerRendererData] _MainTex ("Sprite Texture", 2D) = "white" {}
        _Color ("Tint", Color) = (1, 1, 1, 1)

        // 模糊半径（单位 = 源图 texel）。5x5 高斯核，实际取样范围 = ±2*_Radius texel。
        // 章节图 387x97 被放大约 3~4 倍显示，_Radius=3 时屏幕上约 24~48px 的模糊，够柔。
        _Radius ("Blur Radius (texels)", Range(0, 8)) = 3

        // 去饱和（0=原色，1=全灰）。模糊底不能抢前面的行和文字。
        _Desat ("Desaturate", Range(0, 1)) = 0.45

        // 压暗（0=不压，1=全黑）。与 _Desat 配合保证前景可读。
        _Darken ("Darken", Range(0, 1)) = 0.55

        // ---- UGUI 标准状态（照抄 UI/Default 的 Properties，缺了 RectMask2D/Stencil 会画不对）----
        _StencilComp ("Stencil Comparison", Float) = 8
        _Stencil ("Stencil ID", Float) = 0
        _StencilOp ("Stencil Operation", Float) = 0
        _StencilWriteMask ("Stencil Write Mask", Float) = 255
        _StencilReadMask ("Stencil Read Mask", Float) = 255
        _ColorMask ("Color Mask", Float) = 15

        [Toggle(UNITY_UI_CLIP_RECT)] _UseUIClipRect ("Use UI Clip Rect", Float) = 1
    }

    SubShader
    {
        Tags
        {
            "Queue" = "Transparent"
            "IgnoreProjector" = "True"
            "RenderType" = "Transparent"
            "PreviewType" = "Plane"
            "CanUseSpriteAtlas" = "True"
        }

        Stencil
        {
            Ref [_Stencil]
            Comp [_StencilComp]
            Pass [_StencilOp]
            ReadMask [_StencilReadMask]
            WriteMask [_StencilWriteMask]
        }

        Cull Off
        Lighting Off
        ZWrite Off
        ZTest [unity_GUIZTestMode]

        // 直通 alpha 混合（不预乘）：frag 直接输出 straight alpha 结果。
        Blend SrcAlpha OneMinusSrcAlpha
        ColorMask [_ColorMask]

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #include "UnityCG.cginc"
            #include "UnityUI.cginc"
            #pragma multi_compile_local _ UNITY_UI_CLIP_RECT

            struct appdata_t
            {
                float4 vertex : POSITION;
                fixed4 color : COLOR;
                float2 texcoord : TEXCOORD0;
            };

            struct v2f
            {
                float4 vertex : SV_POSITION;
                fixed4 color : COLOR;
                float2 texcoord : TEXCOORD0;
                float4 worldPosition : TEXCOORD1;
            };

            sampler2D _MainTex;
            float4 _MainTex_TexelSize;   // 1/宽, 1/高, 宽, 高 —— 模糊核的步长来源
            float4 _MainTex_ST;
            fixed4 _Color;
            fixed4 _TextureSampleAdd;
            float4 _ClipRect;
            float _Radius;
            fixed _Desat;
            fixed _Darken;
            int _ColorMask;              // ColorMask [_ColorMask] 用，CG 里不需读

            v2f vert(appdata_t v)
            {
                v2f OUT;
                OUT.worldPosition = v.vertex;
                OUT.vertex = UnityObjectToClipPos(OUT.worldPosition);
                OUT.texcoord = TRANSFORM_TEX(v.texcoord, _MainTex);
                OUT.color = v.color * _Color;
                return OUT;
            }

            // 5x5 高斯权重（sigma≈1）：w(u,v) = exp(-(u*u+v*v)/2) / 2π，
            // 归一化系数在 frag 里累加时一并除掉，避免手写死小数出错。
            static const float GAUSS_NORM = 0.1591549431;   // 1/(2π)

            fixed4 frag(v2f IN) : SV_Target
            {
                float2 step = _MainTex_TexelSize.xy * max(_Radius, 0.0);

                fixed4 acc = fixed4(0, 0, 0, 0);
                float wsum = 0.0;
                [unroll]
                for (int y = -2; y <= 2; y++)
                {
                    [unroll]
                    for (int x = -2; x <= 2; x++)
                    {
                        float w = exp(-(x * x + y * y) * 0.5) * GAUSS_NORM;
                        float2 uv = IN.texcoord + float2(x, y) * step;
                        acc += (tex2D(_MainTex, uv) + _TextureSampleAdd) * w;
                        wsum += w;
                    }
                }
                fixed4 c = acc / wsum;

                // 去饱和（TV 亮度公式）+ 压暗
                float lum = dot(c.rgb, float3(0.299, 0.587, 0.114));
                c.rgb = lerp(c.rgb, lum, saturate(_Desat));
                c.rgb *= (1.0 - saturate(_Darken));

                // UGUI 顶点色（Image.color + CanvasGroup 淡入淡出都从这里进来）
                c *= IN.color;

                #ifdef UNITY_UI_CLIP_RECT
                float m = UnityGet2DClipping(IN.worldPosition.xy, _ClipRect);
                c.a *= m;
                #endif

                return c;
            }
            ENDCG
        }
    }
}
