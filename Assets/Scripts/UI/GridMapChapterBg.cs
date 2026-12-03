using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 格子地图的「当前章节背景」——把 8 张章节插画（<c>UI/Art/世界地图/1..8.png</c>）做成一张**虚化远景**。
/// <para>· 为什么虚化：插画本身是 200~400px 的等距浮岛，铺到 504×1064 的视口要放大 3~5 倍；
///   直接拉大会把像素块放大得难看，先降采样 + 多次模糊后反而像"远方的雾中山河"，只做氛围、不抢地图。</para>
/// <para>· 为什么不新增美术文件：原图已经入库（世界地图 1~8 正好一章一张），这里只在内存里生成模糊副本，
///   不落盘、不改 meta、不引第三方库。</para>
/// <para>· 为什么不写 shader：UI 层一次性生成、按章缓存即可；8 章各一张 64px 小图，内存可以忽略。</para>
/// <para>🔴 贴图 isReadable=0 取不到像素 —— 先 Blit 到 RT 再 ReadPixels 拿一份可读副本
///   （与 <c>VFX/PixelFxSheetPlayer.GetWhitened</c> 同一套做法，真机已验证）。</para>
/// </summary>
public static class GridMapChapterBg
{
    const string Dir = "UI/Art/世界地图/";
    const int ChapterCount = 8;

    /// <summary>模糊后贴图的长边像素：越小越糊。64 在 720 宽屏上是一团柔光，正好。</summary>
    const int BlurLongSide = 64;
    /// <summary>降采样后再跑几遍 3×3 均值。2 遍足够抹掉像素块，再多就成一坨色斑。</summary>
    const int BlurPasses = 2;

    /// <summary>整体压暗 + 略偏冷：背景只做氛围，不能比地图亮。</summary>
    public static readonly Color Tint = new Color(0.40f, 0.42f, 0.48f, 1f);

    static readonly Dictionary<int, Sprite> _cache = new Dictionary<int, Sprite>();

    /// <summary>取第 chapter 章的虚化背景；章节越界自动夹到 1..8。取不到资源返回 null（调用方隐藏该层）。</summary>
    public static Sprite SpriteOf(int chapter)
    {
        int ch = Mathf.Clamp(chapter, 1, ChapterCount);
        if (_cache.TryGetValue(ch, out Sprite cached) && cached != null) return cached;

        Sprite src = Resources.Load<Sprite>(Dir + ch);
        if (src == null || src.texture == null)
        {
            Debug.LogError("[GridMapChapterBg] 缺图: " + Dir + ch);
            return null;
        }

        Texture2D tex = BuildBlurred(src.texture);
        if (tex == null)
        {
            Debug.LogError("[GridMapChapterBg] 模糊贴图生成失败: " + Dir + ch);
            return null;
        }

        Sprite sp = Sprite.Create(tex, new Rect(0f, 0f, tex.width, tex.height),
            new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect);
        sp.name = "GridMapChapterBg_" + ch;
        _cache[ch] = sp;
        return sp;
    }

    // ─────────────────────────────────────────────────────────────
    // 模糊流水线：可读副本 → 降采样 → 多次均值 → 小贴图
    // ─────────────────────────────────────────────────────────────

    static Texture2D BuildBlurred(Texture2D src)
    {
        int sw = src.width, sh = src.height;
        Color32[] full = ReadPixelsOf(src);
        if (full == null || full.Length == 0) return null;

        // 目标尺寸：长边固定 BlurLongSide，短边按比例（至少 4，避免极端比例取到 0）
        float k = BlurLongSide / (float)Mathf.Max(sw, sh);
        int dw = Mathf.Max(4, Mathf.RoundToInt(sw * k));
        int dh = Mathf.Max(4, Mathf.RoundToInt(sh * k));

        Color32[] small = Downsample(full, sw, sh, dw, dh);
        Blur3x3(small, dw, dh, BlurPasses);

        var tex = new Texture2D(dw, dh, TextureFormat.RGBA32, false);
        tex.name = "GridMapChapterBgBlur";
        tex.filterMode = FilterMode.Bilinear;   // 拉伸到全屏靠它把 64px 糊开
        tex.wrapMode = TextureWrapMode.Clamp;
        tex.SetPixels32(small);
        tex.Apply(false, true);
        return tex;
    }

    /// <summary>不可读贴图 → 可读副本（Blit 到 RT + ReadPixels）。</summary>
    static Color32[] ReadPixelsOf(Texture2D src)
    {
        int w = src.width, h = src.height;
        var rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
        RenderTexture prev = RenderTexture.active;
        Graphics.Blit(src, rt);
        RenderTexture.active = rt;

        var copy = new Texture2D(w, h, TextureFormat.RGBA32, false);
        copy.ReadPixels(new Rect(0f, 0f, w, h), 0, 0);
        copy.Apply(false, false);
        Color32[] px = copy.GetPixels32();

        RenderTexture.active = prev;
        RenderTexture.ReleaseTemporary(rt);
        Object.Destroy(copy);
        return px;
    }

    /// <summary>块平均降采样。按预乘累加再还原直通 alpha，边缘才不会出现黑框。</summary>
    static Color32[] Downsample(Color32[] src, int sw, int sh, int dw, int dh)
    {
        var acc = new float[dw * dh * 4];
        var cnt = new int[dw * dh];

        for (int y = 0; y < sh; y++)
        {
            int ty = Mathf.Min(dh - 1, y * dh / sh);
            int rowSrc = y * sw;
            int rowDst = ty * dw;
            for (int x = 0; x < sw; x++)
            {
                int tx = Mathf.Min(dw - 1, x * dw / sw);
                Color32 c = src[rowSrc + x];
                float a = c.a / 255f;
                int i = (rowDst + tx) * 4;
                acc[i + 0] += c.r * a;
                acc[i + 1] += c.g * a;
                acc[i + 2] += c.b * a;
                acc[i + 3] += a;
                cnt[rowDst + tx]++;
            }
        }

        var dst = new Color32[dw * dh];
        for (int i = 0; i < dst.Length; i++)
        {
            int n = cnt[i];
            if (n <= 0) { dst[i] = new Color32(0, 0, 0, 0); continue; }
            float aSum = acc[i * 4 + 3];
            float aOut = aSum / n;
            if (aOut <= 0.001f) { dst[i] = new Color32(0, 0, 0, 0); continue; }
            // 预乘和 / aSum = 该块的平均颜色（与 alpha 加权），透明区不会被拉灰
            float inv = 1f / aSum;
            dst[i] = new Color32(
                (byte)Mathf.Clamp(Mathf.RoundToInt(acc[i * 4 + 0] * inv), 0, 255),
                (byte)Mathf.Clamp(Mathf.RoundToInt(acc[i * 4 + 1] * inv), 0, 255),
                (byte)Mathf.Clamp(Mathf.RoundToInt(acc[i * 4 + 2] * inv), 0, 255),
                (byte)Mathf.Clamp(Mathf.RoundToInt(aOut * 255f), 0, 255));
        }
        return dst;
    }

    /// <summary>3×3 均值模糊（边缘 clamp，不会把边缘压暗）。</summary>
    static void Blur3x3(Color32[] buf, int w, int h, int passes)
    {
        var tmp = new Color32[buf.Length];
        for (int p = 0; p < passes; p++)
        {
            for (int y = 0; y < h; y++)
            {
                int y0 = Mathf.Max(0, y - 1), y1 = Mathf.Min(h - 1, y + 1);
                for (int x = 0; x < w; x++)
                {
                    int x0 = Mathf.Max(0, x - 1), x1 = Mathf.Min(w - 1, x + 1);
                    int r = 0, g = 0, b = 0, a = 0, n = 0;
                    for (int yy = y0; yy <= y1; yy++)
                    {
                        int row = yy * w;
                        for (int xx = x0; xx <= x1; xx++)
                        {
                            Color32 c = buf[row + xx];
                            r += c.r; g += c.g; b += c.b; a += c.a; n++;
                        }
                    }
                    tmp[y * w + x] = new Color32(
                        (byte)(r / n), (byte)(g / n), (byte)(b / n), (byte)(a / n));
                }
            }
            System.Array.Copy(tmp, buf, buf.Length);
        }
    }
}
