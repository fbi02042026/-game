using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 格子地图任务栏（2026-12-06 主人拍板「任务条要从主界面复制过来」）。
/// <para>· 直接克隆主界面 GuildHallUI/LeftBar/任务栏 的现成子树（含运行时按路径补好的 8 张美术图），
///   外观与主界面 1:1，不另画一套、不写第二份数据出口；</para>
/// <para>· 数据只读 QuestBarData.Build()，与 QuestBarBinder 同源；文案/字号口径照抄主界面；</para>
/// <para>· 点击三行走格子地图的指引圆点（ShowGuideFromHud，2026-12-08 起铺完圆点形象自动走过去），不是主界面的功能页跳转；
///   支线为空时隐藏支线行、日常补位；折叠按钮收起/展开三行+黑底；</para>
/// <para>· 挂在 GridMapHud 下（不是 _content），拖图时不动；地图 Hide 随 HUD 一起收掉，无需归还。</para>
/// </summary>
public class GridMapQuestBar : MonoBehaviour
{
    const string BarNode = "任务栏";
    const string RowMain = "主线";
    const string RowSide = "支线";
    const string RowDaily = "日常";
    const float RefreshInterval = 0.5f;

    Transform _rowMain, _rowSide, _rowDaily;
    Text _mainText, _sideText, _dailyText;
    RectTransform _dimRt;
    float _sideBaseY, _dailyBaseY;
    float _timer;
    bool _collapsed;

    static readonly Vector3[] _corners = new Vector3[4];

    /// <summary>从主界面实例克隆一棵任务栏到 parent，并按主界面世界矩形落位。</summary>
    public static GridMapQuestBar Create(Transform parent)
    {
        var hall = GuildHallUI.Instance;
        if (hall == null)
        {
            Debug.LogError("[GridMapQuestBar] 主界面实例不存在，任务栏无法克隆（不兜底）");
            return null;
        }
        var src = FindDeep(hall.transform, BarNode) as RectTransform;
        if (src == null)
        {
            Debug.LogError("[GridMapQuestBar] 主界面下找不到「任务栏」节点（不兜底）");
            return null;
        }

        src.GetWorldCorners(_corners);
        Vector3 worldCenter = (_corners[0] + _corners[2]) * 0.5f;
        float worldW = Vector3.Distance(_corners[0], _corners[3]);
        float worldH = Vector3.Distance(_corners[0], _corners[1]);

        var go = Instantiate(src.gameObject, parent, false);
        go.name = "GridMapQuestBar";
        var rt = go.GetComponent<RectTransform>();
        var host = parent as RectTransform;
        if (host == null)
        {
            Debug.LogError("[GridMapQuestBar] 宿主不是 RectTransform，任务栏落位失败（不兜底）");
            return null;
        }
        float sx = Mathf.Abs(host.lossyScale.x); if (sx < 1e-4f) sx = 1e-4f;
        float sy = Mathf.Abs(host.lossyScale.y); if (sy < 1e-4f) sy = 1e-4f;
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.localScale = Vector3.one;
        rt.sizeDelta = new Vector2(worldW / sx, worldH / sy);
        var hostRect = host.rect;
        Vector2 anchorOrigin = new Vector2(
            hostRect.width * (0.5f - host.pivot.x), hostRect.height * (0.5f - host.pivot.y));
        rt.anchoredPosition = (Vector2)host.InverseTransformPoint(worldCenter) - anchorOrigin;

        var bar = go.AddComponent<GridMapQuestBar>();
        bar.Bind(rt);
        return bar;
    }

    void Bind(Transform bar)
    {
        _rowMain = FindDeep(bar, RowMain);
        _rowSide = FindDeep(bar, RowSide);
        _rowDaily = FindDeep(bar, RowDaily);
        if (_rowMain == null || _rowDaily == null)
        {
            Debug.LogError("[GridMapQuestBar] 克隆的任务栏缺「主线」/「日常」行（不兜底）");
            enabled = false;
            return;
        }
        _mainText = ContentText(_rowMain);
        if (_rowSide != null) _sideText = ContentText(_rowSide);
        _dailyText = ContentText(_rowDaily);

        if (_rowSide != null) _sideBaseY = ((RectTransform)_rowSide).anchoredPosition.y;
        _dailyBaseY = ((RectTransform)_rowDaily).anchoredPosition.y;
        _dimRt = FindDeep(bar, "Dim") as RectTransform;
        if (_dimRt == null) Debug.LogError("[GridMapQuestBar] 克隆的任务栏缺黑底 panl/Dim（不兜底）");

        BindRow(_rowMain);
        if (_rowSide != null) BindRow(_rowSide);
        BindRow(_rowDaily);
        BindFold(bar);

        _timer = RefreshInterval;   // 首刷延半拍，等存档与任务系统就绪
        Refresh();
    }

    void BindRow(Transform row)
    {
        // 行根 Button + 行内「前往」都接罗盘指引，整条横条任意处可点（同主界面 BindClick 口径）
        var goNode = row.Find("前往");
        if (goNode != null)
        {
            var b = goNode.GetComponent<Button>() ?? goNode.gameObject.AddComponent<Button>();
            b.onClick.AddListener(OnRowClicked);
        }
        var rowBtn = row.GetComponent<Button>() ?? row.gameObject.AddComponent<Button>();
        rowBtn.onClick.AddListener(OnRowClicked);
    }

    void BindFold(Transform bar)
    {
        var fold = FindDeep(bar, "折叠");
        if (fold == null) fold = FindDeep(bar, "收起");
        if (fold == null)
        {
            Debug.LogError("[GridMapQuestBar] 克隆的任务栏缺折叠按钮（不兜底）");
            return;
        }
        var btn = fold.GetComponent<Button>() ?? fold.gameObject.AddComponent<Button>();
        btn.onClick.AddListener(() =>
        {
            _collapsed = !_collapsed;
            ApplyLayout();
        });
    }

    void OnRowClicked()
    {
        var ui = GridMapUI.Instance;
        if (ui != null) ui.ShowGuideFromHud();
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
        if (SaveSystem.Instance == null || SaveSystem.Instance.Data == null) return;
        var snap = QuestBarData.Build();

        if (_mainText != null)
            _mainText.text = snap.main != null ? snap.main.Desc : "本章主线已完成";

        bool sideVisible = snap.side != null;
        if (_rowSide != null) _rowSide.gameObject.SetActive(!_collapsed && sideVisible);
        if (_sideText != null && sideVisible) _sideText.text = snap.side.Value.desc;

        if (_dailyText != null)
            _dailyText.text = SaveSystem.Instance.Data.DailyTasksUnlocked
                ? (snap.daily.HasValue ? snap.daily.Value.desc : "今日已完成")
                : "通关第 3 关后开启";

        ApplyLayout(sideVisible);
    }

    void ApplyLayout(bool? sideVisible = null)
    {
        bool side = sideVisible ?? (_rowSide != null && _rowSide.gameObject.activeSelf);
        if (_rowMain != null) _rowMain.gameObject.SetActive(!_collapsed);
        if (_rowDaily != null) _rowDaily.gameObject.SetActive(!_collapsed);
        if (_rowSide != null) _rowSide.gameObject.SetActive(!_collapsed && side);
        if (_dimRt != null) _dimRt.gameObject.SetActive(!_collapsed);

        if (_rowDaily != null)
            ((RectTransform)_rowDaily).anchoredPosition = new Vector2(
                ((RectTransform)_rowDaily).anchoredPosition.x,
                !side && _rowSide != null ? _sideBaseY : _dailyBaseY);
    }

    static Text ContentText(Transform row)
    {
        var info = row.Find("Info");
        if (info != null)
        {
            var t = info.GetComponent<Text>();
            if (t != null) return t;
        }
        var texts = row.GetComponentsInChildren<Text>(true);
        for (int i = 0; i < texts.Length; i++)
        {
            if (texts[i] != null && texts[i].text != row.name) return texts[i];
        }
        return null;
    }

    static Transform FindDeep(Transform root, string name)
    {
        if (root.name == name) return root;
        for (int i = 0; i < root.childCount; i++)
        {
            var r = FindDeep(root.GetChild(i), name);
            if (r != null) return r;
        }
        return null;
    }
}
