using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 格子地图的「点击目标指示器」：复用战斗 TargetIndicator 同款素材——
/// 尖朝下的 PT 箭头悬在目标格中心上方 + 脚下代码生成的椭圆光圈，常驻不消失，
/// 玩家沿 A* 走到下一个目标格时跟着挪，到终点才隐藏（2026-12-02 主人纠正口径）。
/// <para>· 箭头贴图 UI/Common/PT 与战斗同源，缺图 LogError、指示器隐藏（不造替代图）；</para>
/// <para>· 光圈在代码里生成（与战斗 TargetIndicator.GenerateRingSprite 同口径），不新增美术文件。</para>
/// </summary>
public class GridMapTargetMarker : MonoBehaviour
{
    const float ArrowSize = 72f;   // 地块 256 的下箭头，72 视觉合适（战斗 ×0.56 后的量级）
    const float ArrowLift = 96f;   // 箭头悬在格心上方多少（棋子 128 高，头顶约 +96）
    const float RingW = 128f;      // 光圈宽 = 半个地块
    const float RingH = 52f;       // 扁椭圆
    const float FloatAmp = 4f;     // 上下浮动幅度（px），与战斗同风格但不晃眼
    const float FloatFreq = 2.8f;

    Image _arrow;
    Image _ring;
    RectTransform _arrowRt;
    RectTransform _ringRt;
    Vector2 _cell;
    bool _shown;

    public static GridMapTargetMarker Create(Transform parent)
    {
        var go = new GameObject("TargetMarker", typeof(RectTransform));
        go.transform.SetParent(parent, false);
        var m = go.AddComponent<GridMapTargetMarker>();
        var root = go.GetComponent<RectTransform>();
        root.anchorMin = root.anchorMax = new Vector2(0.5f, 0.5f);
        root.pivot = new Vector2(0.5f, 0.5f);
        root.sizeDelta = Vector2.zero;
        root.anchoredPosition = Vector2.zero;

        var arrowSpr = Resources.Load<Sprite>("UI/Common/PT");
        if (arrowSpr == null)
            Debug.LogError("[GridMapTargetMarker] 缺图: UI/Common/PT.png，目标箭头将不可见");

        m._arrowRt = MakeImage(m.transform, "Arrow", arrowSpr, ArrowSize, ArrowSize);
        m._arrowRt.pivot = new Vector2(0.5f, 0f); // 尖端朝下：锚点放在尖端
        m._arrow = m._arrowRt.GetComponent<Image>();
        m._arrow.enabled = arrowSpr != null;

        var ringSpr = GenerateRingSprite();
        m._ringRt = MakeImage(m.transform, "Ring", ringSpr, RingW, RingH);
        m._ring = m._ringRt.GetComponent<Image>();
        m._ring.color = new Color(1f, 0.95f, 0.7f, 0.45f);
        m._ring.enabled = true;

        go.SetActive(false);
        return m;
    }

    static RectTransform MakeImage(Transform parent, string name, Sprite spr, float w, float h)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Image));
        go.transform.SetParent(parent, false);
        var rt = go.GetComponent<RectTransform>();
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.sizeDelta = new Vector2(w, h);
        rt.anchoredPosition = Vector2.zero;
        var img = go.GetComponent<Image>();
        img.sprite = spr;
        img.raycastTarget = false;
        return rt;
    }

    /// <summary>钉到某个格心（走一步调和一次）。</summary>
    public void MoveTo(Vector2 tileCenter)
    {
        _cell = tileCenter;
        _arrowRt.anchoredPosition = _cell + new Vector2(0f, ArrowLift);
        _ringRt.anchoredPosition = _cell;
    }

    public void Show() { gameObject.SetActive(true); _shown = true; }
    public void Hide() { gameObject.SetActive(false); _shown = false; }
    public bool IsShown { get { return _shown; } }

    void Update()
    {
        if (!_shown || _arrow == null || !_arrow.enabled) return;
        float fy = Mathf.Sin(Time.unscaledTime * FloatFreq) * FloatAmp;
        _arrowRt.anchoredPosition = _cell + new Vector2(0f, ArrowLift + fy);
    }

    /// <summary>与战斗 TargetIndicator 同口径：64×64 中心实、边缘透明的扁椭圆贴图。</summary>
    static Sprite GenerateRingSprite()
    {
        const int size = 64;
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
        tex.filterMode = FilterMode.Bilinear;
        var px = new Color[size * size];
        float c = (size - 1) * 0.5f;
        float r = size * 0.5f;
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float dx = (x - c) / r;
                float dy = (y - c) / r;
                float d = Mathf.Sqrt(dx * dx + dy * dy);
                px[y * size + x] = new Color(1f, 1f, 1f, d <= 1f ? 1f - Mathf.SmoothStep(0.55f, 1f, d) : 0f);
            }
        }
        tex.SetPixels(px);
        tex.Apply();
        return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f);
    }
}
