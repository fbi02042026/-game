using UnityEngine;

/// <summary>
/// 格子地图「事件图标底框」——米白圆角方框 + 深棕厚边，运行时生成一次、全局共用。
/// <para>· 为什么要它：事件图标直接贴在草地上，颜色和地表糊在一起，扫一眼分不清哪格有东西。
///   垫一层浅色框后，图标像一张小贴纸，缩到 82px 也一眼能看见（主人 2026-12-02：「现在在地图上不太明显」）。</para>
/// <para>· 为什么程序生成：素材库里没有小尺寸的白色圆角框（`像素风空白对话框指针` 是 200×96 的横气泡，
///   拉成方的会变形）。这里只画一层 UI 底衬，**不新增美术文件、不入库、不引用任何库外资源**。</para>
/// <para>· 配色照抄项目现有 UI（米白 #FFF6E2 / 内侧浅金 / 深棕边 #4A2E1E），风格不跑偏。</para>
/// <para>🔴 九宫格切成 Sliced：图标宽度会随素材变（≤122），底框必须只拉中间、圆角不跟着变形。</para>
/// </summary>
public static class GridIconFrame
{
    /// <summary>底框比图标四周各外扩多少像素（图标 82 高 → 底框 100）。</summary>
    public const float Pad = 14f;

    const int Size = 100;       // 底图像素边长
    const int Radius = 16;      // 圆角半径
    const int Border = 4;       // 深棕外边厚度
    const int Inner = 2;        // 内侧浅金描边厚度
    const int SliceBorder = 23; // 九宫格切边（> Radius + Border + Inner，保证圆角区不被拉伸）

    static Sprite _sprite;

    /// <summary>唯一出口：全局只有这一张底框图。</summary>
    public static Sprite Sprite
    {
        get
        {
            if (_sprite == null) _sprite = Build();
            return _sprite;
        }
    }

    static Sprite Build()
    {
        var tex = new Texture2D(Size, Size, TextureFormat.RGBA32, false);
        tex.name = "GridIconFrame";
        tex.filterMode = FilterMode.Point;
        tex.wrapMode = TextureWrapMode.Clamp;

        Color32 fill  = new Color32(255, 246, 226, 255);
        Color32 inner = new Color32(226, 196, 148, 255);
        Color32 edge  = new Color32(74, 46, 30, 255);
        Color32 clear = new Color32(0, 0, 0, 0);

        var px = new Color32[Size * Size];
        for (int y = 0; y < Size; y++)
        {
            for (int x = 0; x < Size; x++)
            {
                float d = SignedDistance(x + 0.5f, y + 0.5f);
                Color32 c;
                if (d > 0f) c = clear;
                else if (d > -Border) c = edge;
                else if (d > -Border - Inner) c = inner;
                else c = fill;
                px[y * Size + x] = c;
            }
        }

        tex.SetPixels32(px);
        tex.Apply(false, true);

        Sprite s = Sprite.Create(tex, new Rect(0f, 0f, Size, Size), new Vector2(0.5f, 0.5f), 100f, 0,
            SpriteMeshType.FullRect, new Vector4(SliceBorder, SliceBorder, SliceBorder, SliceBorder));
        s.name = "GridIconFrame";
        return s;
    }

    /// <summary>圆角矩形有符号距离：&lt;0 在内部，0 在边界，&gt;0 在外部。</summary>
    static float SignedDistance(float x, float y)
    {
        float half = Size * 0.5f;
        float cx = Mathf.Abs(x - half) - (half - Radius);
        float cy = Mathf.Abs(y - half) - (half - Radius);
        float dx = Mathf.Max(cx, 0f);
        float dy = Mathf.Max(cy, 0f);
        return Mathf.Sqrt(dx * dx + dy * dy) + Mathf.Min(Mathf.Max(cx, cy), 0f) - Radius;
    }
}
