using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 探索地图内「探索」任务条（2026-12-09 主人拍板：探索地图里也统一任务条，名字改成探索）。
/// <para>· 只显示当前章探索任务（ExploreQuestSystem.CurrentView），独立于主线任务条；</para>
/// <para>· 点击铺指引圆点指向目标精英/Boss 格（复用 GridMapUI.ShowGuideFromHud 口径）；</para>
/// <para>· 挂在 GridMapHud 下，拖图时不动；地图 Hide 随 HUD 一起收掉。</para>
/// </summary>
public class GridMapExploreQuestBar : MonoBehaviour
{
    const float RefreshInterval = 0.5f;
    const int FontSize = 16;
    const int MaxChars = 20;

    Text _titleText;
    Text _infoText;
    float _timer;
    bool _built;

    /// <summary>代码生成「探索」任务条到 parent（GridMapHud 调用）。</summary>
    public static GridMapExploreQuestBar Create(Transform parent)
    {
        var go = new GameObject("ExploreQuestBar", typeof(RectTransform));
        go.transform.SetParent(parent, false);
        var rt = go.GetComponent<RectTransform>();
        rt.anchorMin = rt.anchorMax = new Vector2(0f, 1f);
        rt.pivot = new Vector2(0f, 1f);
        rt.anchoredPosition = new Vector2(16f, -360f);   // 罗盘/诱饵按钮下方，独立于主线任务条
        rt.sizeDelta = new Vector2(300f, 36f);

        var bar = go.AddComponent<GridMapExploreQuestBar>();
        bar.Build();
        return bar;
    }

    void Build()
    {
        if (_built) return;
        _built = true;

        // 底框
        var bgGo = new GameObject("Bg", typeof(RectTransform), typeof(Image));
        bgGo.transform.SetParent(transform, false);
        var bgRt = bgGo.GetComponent<RectTransform>();
        bgRt.anchorMin = Vector2.zero;
        bgRt.anchorMax = Vector2.one;
        bgRt.offsetMin = Vector2.zero;
        bgRt.offsetMax = Vector2.zero;
        var bgImg = bgGo.GetComponent<Image>();
        bgImg.color = new Color(0.06f, 0.07f, 0.10f, 0.85f);
        bgImg.raycastTarget = true;

        // 标题 Text「探索」
        var titleGo = new GameObject("Title", typeof(RectTransform), typeof(Text));
        titleGo.transform.SetParent(transform, false);
        var titleRt = titleGo.GetComponent<RectTransform>();
        titleRt.anchorMin = new Vector2(0f, 0f);
        titleRt.anchorMax = new Vector2(0.35f, 1f);
        titleRt.offsetMin = new Vector2(8f, 0f);
        titleRt.offsetMax = Vector2.zero;
        _titleText = titleGo.GetComponent<Text>();
        _titleText.font = GameFonts.GetChinese();
        _titleText.fontSize = FontSize;
        _titleText.fontStyle = FontStyle.Bold;
        _titleText.color = new Color(1f, 0.88f, 0.45f);
        _titleText.alignment = TextAnchor.MiddleLeft;
        _titleText.raycastTarget = false;
        _titleText.text = "探索";

        // 信息 Text（任务名 + 进度）
        var infoGo = new GameObject("Info", typeof(RectTransform), typeof(Text));
        infoGo.transform.SetParent(transform, false);
        var infoRt = infoGo.GetComponent<RectTransform>();
        infoRt.anchorMin = new Vector2(0.35f, 0f);
        infoRt.anchorMax = new Vector2(1f, 1f);
        infoRt.offsetMin = new Vector2(4f, 0f);
        infoRt.offsetMax = new Vector2(-8f, 0f);
        _infoText = infoGo.GetComponent<Text>();
        _infoText.font = GameFonts.GetChinese();
        _infoText.fontSize = FontSize;
        _infoText.color = new Color(0.95f, 0.92f, 0.80f);
        _infoText.alignment = TextAnchor.MiddleLeft;
        _infoText.raycastTarget = false;

        // 整条可点：点击铺指引圆点
        var btn = gameObject.AddComponent<Button>();
        btn.onClick.AddListener(OnClicked);

        _timer = RefreshInterval;
    }

    void Update()
    {
        _timer -= Time.unscaledDeltaTime;
        if (_timer > 0f) return;
        _timer = RefreshInterval;
        Refresh();
    }

    void Refresh()
    {
        if (_titleText == null || _infoText == null) return;
        if (SaveSystem.Instance == null || SaveSystem.Instance.Data == null)
        {
            _infoText.text = "";
            return;
        }

        var cur = ExploreQuestSystem.CurrentView();
        if (cur == null || cur.Value.done)
        {
            _infoText.text = "本章探索任务已完成";
            return;
        }

        string s = cur.Value.title;
        if (s.Length > MaxChars) s = s.Substring(0, MaxChars - 1) + "…";
        string prog = cur.Value.need > 1 ? " " + cur.Value.progress + "/" + cur.Value.need : "";
        _infoText.text = s + prog;
    }

    void OnClicked()
    {
        // 点击铺指引圆点指向当前探索任务目标（精英/Boss 格）
        var ui = GridMapUI.Instance;
        if (ui != null) ui.ShowGuideFromHud();
    }
}
