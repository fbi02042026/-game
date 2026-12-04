using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 格子地图顶条章节名（2026-12-04 主人要求）：顶部居中显示「第X章」。
/// <para>· 数据源 = ChapterManager.Instance.currentChapter；</para>
/// <para>· 纯显示，不改存档；挂在 GridMapHud 下。</para>
/// </summary>
public class GridMapChapterLabel : MonoBehaviour
{
    Text _label;
    float _nextRefresh;

    /// <summary>在 parent 下创建顶条章节名 Text。</summary>
    public static GridMapChapterLabel Create(Transform parent)
    {
        var go = new GameObject("GridMapChapterLabel", typeof(RectTransform));
        go.transform.SetParent(parent, false);
        var rt = go.GetComponent<RectTransform>();
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 1f);
        rt.pivot = new Vector2(0.5f, 1f);
        rt.anchoredPosition = new Vector2(0f, -16f);
        rt.sizeDelta = new Vector2(200f, 32f);
        var label = go.AddComponent<GridMapChapterLabel>();
        label.Build();
        go.SetActive(false);
        return label;
    }

    void Build()
    {
        var t = new GameObject("Text", typeof(RectTransform), typeof(Text));
        t.transform.SetParent(transform, false);
        var trt = (RectTransform)t.transform;
        trt.anchorMin = Vector2.zero;
        trt.anchorMax = Vector2.one;
        trt.offsetMin = Vector2.zero;
        trt.offsetMax = Vector2.zero;
        _label = t.GetComponent<Text>();
        _label.font = GameFonts.GetChinese();
        _label.fontSize = 24;
        _label.alignment = TextAnchor.MiddleCenter;
        _label.color = new Color(1f, 0.84f, 0.29f);
        _label.raycastTarget = false;
    }

    public void Show()
    {
        Refresh();
        gameObject.SetActive(true);
    }

    public void Hide()
    {
        gameObject.SetActive(false);
    }

    void Update()
    {
        if (!gameObject.activeSelf) return;
        if (Time.unscaledTime < _nextRefresh) return;
        _nextRefresh = Time.unscaledTime + 0.5f;
        Refresh();
    }

    void Refresh()
    {
        if (_label == null) return;
        int ch = ChapterManager.Instance != null ? ChapterManager.Instance.currentChapter : 1;
        _label.text = "第" + ch + "章";
    }
}
