using System.Collections;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 格子地图的「点击落点标记」（2026-12-03 主人拍板）：
/// 只告诉玩家"点的是哪一格"——从格子上方落下、同步缩小、淡出后消失。
/// <para>· 🔴 它不是方向箭头，不旋转、不常驻；路线指引已改由 GridMapUI 的圆点负责。</para>
/// <para>· 素材复用 UI/Art/格子地图/grid_mark_arrow（缺图 LogError，不造替代图）。</para>
/// </summary>
public class GridMapTargetMarker : MonoBehaviour
{
    const string MarkerPath = "UI/Art/格子地图/grid_mark_arrow";
    const float MarkerSize = 88f;       // 与地块比例：素材 128 画布、内容约 69×93
    /// <summary>【2026-12-06 主人「点击地块的箭头动画整体往上20%」】起点/终点抬高量统一 ×1.2：
    /// 92→110.4、34.4→41.28。主人反馈「还是没有往上移」，再追加 ×1.2：
    /// 110.4→132.48、41.28→49.536。只改落点高度，尺寸/缩放/时长/素材一律不动。</summary>
    const float DropFromY = 132.48f;    // 起点在格心上方（原 92 → 110.4 → 132.48）
    /// <summary>
    /// 【2026-12-05 主人拍板「箭头尖端落在地块顶面中心，不算厚度」】
    /// 素材实测（alpha 扫描）：内容 bbox (17,17)-(114,115)，即箭头尖端在画布 y=114，
    /// pivot(0.5,0.5)=64 → 尖端在 pivot 下方 50px；MarkerSize=88 时画布偏移 = 50×88/128 = 34.4px。
    /// 落点抬高 49.536（原 34.4 → 41.28 → 49.536，主人 12-06 两次要求上移），尖端比格心更高。
    /// </summary>
    const float TipRaiseY = 49.536f;
    const float StartScale = 1.45f;     // 从上到下同步 大→小
    const float EndScale = 0.72f;
    const float Duration = 0.42f;

    Image _img;
    RectTransform _rt;
    Coroutine _co;
    Vector2 _cell;
    bool _shown;

    public static GridMapTargetMarker Create(Transform parent)
    {
        var go = new GameObject("ClickMarker", typeof(RectTransform), typeof(Image));
        go.transform.SetParent(parent, false);
        var m = go.AddComponent<GridMapTargetMarker>();
        var rt = go.GetComponent<RectTransform>();
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.sizeDelta = new Vector2(MarkerSize, MarkerSize);
        rt.anchoredPosition = Vector2.zero;

        var spr = Resources.Load<Sprite>(MarkerPath);
        if (spr == null)
            Debug.LogError("[GridMapTargetMarker] 缺图: " + MarkerPath + "，点击标记不可见");
        m._img = go.GetComponent<Image>();
        m._img.sprite = spr;
        m._img.enabled = spr != null;
        m._img.raycastTarget = false;
        m._rt = rt;
        go.SetActive(false);
        return m;
    }

    /// <summary>每次点格子播一次：上方落下 + 缩小 + 淡出，结束自动隐藏。</summary>
    public void PlayAt(Vector2 tileCenter)
    {
        if (_img == null || !_img.enabled) return;
        if (_co != null) StopCoroutine(_co);
        _cell = tileCenter;
        // 🔴 必须先激活再 StartCoroutine：Create 后对象默认隐藏，
        // 在 inactive 的 GameObject 上启动协程会直接失败（标记永远不播）。
        gameObject.SetActive(true);
        _co = StartCoroutine(CoPlay());
    }

    IEnumerator CoPlay()
    {
        _shown = true;
        float t = 0f;
        while (t < Duration)
        {
            t += Time.unscaledDeltaTime;
            float p = Mathf.Clamp01(t / Duration);
            // easeOutCubic：落下快、收尾慢，像点击确认
            float e = 1f - Mathf.Pow(1f - p, 3f);
            // 终点抬高 TipRaiseY：尖端（内容底边）落在格心，而不是把 34px 的尖端扎进地块厚度
            _rt.anchoredPosition = _cell + new Vector2(0f, Mathf.Lerp(DropFromY, TipRaiseY, e));
            float s = Mathf.Lerp(StartScale, EndScale, e);
            _rt.localScale = new Vector3(s, s, 1f);
            var c = _img.color;
            c.a = 1f - e;
            _img.color = c;
            yield return null;
        }
        _co = null;
        Hide();
    }

    public void Hide()
    {
        if (_co != null)
        {
            StopCoroutine(_co);
            _co = null;
        }
        _shown = false;
        gameObject.SetActive(false);
        if (_img != null)
        {
            var c = _img.color;
            c.a = 1f;
            _img.color = c;
        }
        if (_rt != null) _rt.localScale = Vector3.one;
    }

    public bool IsShown { get { return _shown; } }
}
