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
    // 【12-06 主人拍板】格子地图背景改用冒险页整页图 + 同款模糊材质；旧 CPU 模糊流水线停用但不删。
    const string Dir = "UI/Art/Adventure/StageIcons/Big/";
    const int ChapterCount = 8;
    // 数组按 1~8 章顺序；Resources.Load 路径省略 .jpg 扩展名（与 AdventureUI 同口径）。
    static readonly string[] ChapterFiles = { "森林", "亡灵", "雨林", "田野", "海岸", "洞穴", "熔岩", "冰川" };

    /// <summary>
    /// 模糊后贴图的长边像素。
    /// 【12-06 主人选 C「保持浮岛、把模糊背景做得更像场景」】64 太糊，整屏就是一团绿叶色斑、看不出是什么；
    /// 提到 160 后树冠/瀑布/浮岛轮廓都能辨认，才像"远方的山河"。仍由 Tint 0.62 压暗、暗角压边，不抢地图。
    /// </summary>
    const int BlurLongSide = 160;
    /// <summary>降采样后跑 1 遍 3×3 均值即可：160 分辨率下 2 遍会把刚显出的轮廓又抹平回色斑。</summary>
    const int BlurPasses = 1;

    /// <summary>
    /// 【2026-12-06 三次修「背景怎么还是黑的」】原 0.40 压太狠：模糊图合成后亮度仅 ~38/255，
    /// 整屏读成一片黑，主人两次反馈「黑的」。提到 0.62——模糊插画能看清轮廓与色块，
    /// 仍比地图 tiles 暗，不会抢地图。
    /// </summary>
    public static readonly Color Tint = new Color(0.62f, 0.64f, 0.68f, 1f);

    static readonly Dictionary<int, Sprite> _cache = new Dictionary<int, Sprite>();

    /// <summary>取第 chapter 章的虚化背景；章节越界自动夹到 1..8。取不到资源返回 null（调用方隐藏该层）。</summary>
    public static Sprite SpriteOf(int chapter)
    {
        int ch = Mathf.Clamp(chapter, 1, ChapterCount);
        if (_cache.TryGetValue(ch, out Sprite cached) && cached != null) return cached;

        string path = Dir + ChapterFiles[ch - 1];
        Sprite src = Resources.Load<Sprite>(path);
        if (src == null || src.texture == null)
        {
            Debug.LogError("[GridMapChapterBg] 缺图: " + path);
            return null;
        }

        _cache[ch] = src;
        return src;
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

        // 【2026-12-06 二次修「左下角还是有大片黑的区域」】
        // 上次只把 alpha 强制 255 不够：Downsample 对「完全透明块」写入的是 RGB=(0,0,0)，
        // 强制不透明后浮岛轮廓外就成了纯黑，再叠暗角/Dim → 截图采样 (3,3,5) 近纯黑。
        // 正解：透明区填「可见区平均色 × 压暗系数」，让它像远处雾中的雨林而不是黑洞。
        float rSum = 0f, gSum = 0f, bSum = 0f, aSum = 0f;
        for (int i = 0; i < small.Length; i++)
        {
            Color32 c = small[i];
            float a = c.a / 255f;
            rSum += c.r * a; gSum += c.g * a; bSum += c.b * a; aSum += a;
        }
        if (aSum <= 0.001f)
        {
            Debug.LogError("[GridMapChapterBg] 章节插画全透明，无法取氛围色: " + Dir);
            return null;
        }
        float invA = 1f / aSum;
        const float FillDarken = 0.85f;   // 氛围色整体压暗，不能比地图亮（0.72 偏黑，提到 0.85）
        byte fr = (byte)Mathf.Clamp(Mathf.RoundToInt(rSum * invA * FillDarken), 0, 255);
        byte fg = (byte)Mathf.Clamp(Mathf.RoundToInt(gSum * invA * FillDarken), 0, 255);
        byte fb = (byte)Mathf.Clamp(Mathf.RoundToInt(bSum * invA * FillDarken), 0, 255);
        for (int i = 0; i < small.Length; i++)
        {
            Color32 c = small[i];
            if (c.a < 8) c = new Color32(fr, fg, fb, 255);   // 近全透明像素（含边缘）统一铺氛围色
            small[i] = new Color32(c.r, c.g, c.b, 255);
        }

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
