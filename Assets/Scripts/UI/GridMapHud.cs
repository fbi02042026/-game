using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 格子地图页专属 HUD（2026-12-02 主人要求）：顶条玩家头像 + 等级 + 左侧任务条 + 设置按钮。
/// <para>· 不复用 QuestHudBar（它是单例、自带 Canvas sort 260，会跟主界面打架、被地图模态盖住）；</para>
/// <para>· 只读 QuestBarData.Build() 快照与 LevelSystem.CurrentLevel，纯显示不改存档；</para>
/// <para>· 挂在 GridMapUI 的 transform 下（不是 _content），拖拽地图时 HUD 不动。</para>
/// <para>· 【2026-12-03 主人拍板】金币/钻石/体力（含体力加号购买）不再在这里自画，
///   直接借主界面顶条 ResourceStrip（Mode.GoldDiaStamina 三列一排，见 GridMapUI.Show），
///   同图标同数值同加号；本 HUD 原先那份「体力 X/Y」文字随之删除，避免两处显示同一个数。</para>
/// <para>· 设置按钮 = 复用 SettingsPopupUI（城镇口径 SettingsHost.Town），DDOL 弹窗自会盖在地图之上。</para>
/// </summary>
public class GridMapHud : MonoBehaviour
{
    const float AvatarBox = 96f;      // 头像框边长（沿用头像节点 192×180 的量级，缩小到顶条）
    const float TopInset = 12f;
    const float LeftInset = 16f;
    const float BarW = 300f;
    const float BarH = 40f;
    const float RefreshInterval = 0.5f;
    /// <summary>设置按钮尺寸/落位：顶条（约 132 高）之下、地图视口之上，贴右缘。</summary>
    const float SettingsBtnW = 88f;
    const float SettingsBtnH = 44f;
    const float SettingsBtnRight = 16f;
    const float SettingsBtnTop = 112f;

    Text _level;
    Text _quest;
    GridMapChapterLabel _chapterLabel;
    GridMapSquadBar _squadBar;
    GridMapLegendBtn _legendBtn;
    float _nextRefresh;

    public static GridMapHud Create(Transform parent)
    {
        var go = new GameObject("GridMapHud", typeof(RectTransform));
        go.transform.SetParent(parent, false);
        var h = go.AddComponent<GridMapHud>();
        var root = go.GetComponent<RectTransform>();
        // 🔴 2026-12-03 修正：原来这里是「居中锚点 + 0 尺寸」，子节点用 (0,1) 锚点挂上去，
        // 结果头像/体力/任务条全挤在屏幕正中间，看起来就像"没有 HUD"。
        // HUD 必须先铺满整个 GridMapUI，子节点才能按屏幕左上角定位。
        root.anchorMin = Vector2.zero;
        root.anchorMax = Vector2.one;
        root.pivot = new Vector2(0.5f, 0.5f);
        root.offsetMin = Vector2.zero;
        root.offsetMax = Vector2.zero;

        // 头像：复用统一出口（mask + icon + kuang 三层），不另画一套。
        var av = new GameObject("Avatar", typeof(RectTransform), typeof(Image));
        av.transform.SetParent(go.transform, false);
        var avRt = av.GetComponent<RectTransform>();
        avRt.anchorMin = avRt.anchorMax = new Vector2(0f, 1f);
        avRt.pivot = new Vector2(0f, 1f);
        avRt.anchoredPosition = new Vector2(LeftInset, -TopInset);
        avRt.sizeDelta = new Vector2(AvatarBox, AvatarBox);
        var avImg = av.GetComponent<Image>();
        avImg.raycastTarget = false;
        AvatarNodeUI.Apply(avImg, "player");

        // 等级角标（2026-12-03 主人要求「玩家头像等级」）：半透黑底 + Lv.X，挂头像右下角，
        // 只新增垫底/文字节点，不动头像框本身。真源 = LevelSystem.CurrentLevel（存档唯一等级）。
        var lvBg = new GameObject("LevelBadge", typeof(RectTransform), typeof(Image));
        lvBg.transform.SetParent(av.transform, false);
        var lvRt = lvBg.GetComponent<RectTransform>();
        lvRt.anchorMin = lvRt.anchorMax = new Vector2(1f, 0f);
        lvRt.pivot = new Vector2(1f, 0.5f);
        lvRt.anchoredPosition = new Vector2(2f, 14f);
        lvRt.sizeDelta = new Vector2(64f, 28f);
        var lvBgImg = lvBg.GetComponent<Image>();
        lvBgImg.color = new Color(0f, 0f, 0f, 0.55f);
        lvBgImg.raycastTarget = false;
        var lvTxtGo = new GameObject("LevelText", typeof(RectTransform), typeof(Text));
        lvTxtGo.transform.SetParent(lvBg.transform, false);
        h._level = lvTxtGo.GetComponent<Text>();
        var lvTxtRt = h._level.rectTransform;
        lvTxtRt.anchorMin = Vector2.zero;
        lvTxtRt.anchorMax = Vector2.one;
        lvTxtRt.offsetMin = Vector2.zero;
        lvTxtRt.offsetMax = Vector2.zero;
        h._level.font = GameFonts.GetChinese();
        h._level.fontSize = 19;
        h._level.alignment = TextAnchor.MiddleCenter;
        h._level.color = new Color(1f, 0.95f, 0.75f);
        h._level.raycastTarget = false;

        // 左侧任务条：头像下方，只显示当前主线名（不重建整套任务栏）
        h._quest = MakeText(go.transform, "QuestLine", new Vector2(0f, 1f), new Vector2(0f, 1f),
            new Vector2(LeftInset, -TopInset - AvatarBox - 8f), new Vector2(BarW, 60f), 19,
            new Color(0.98f, 0.96f, 0.88f));

        // 章节名（2026-12-04 主人要求）：顶条居中，只显示「第X章」
        h._chapterLabel = GridMapChapterLabel.Create(go.transform);

        // 右侧佣兵队伍卡（2026-12-04 主人要求）：三张竖排，头像+名字+血条
        h._squadBar = GridMapSquadBar.Create(go.transform);

        // 左下角事件图标图例（2026-12-04 主人要求）：问号按钮 + 弹出面板
        h._legendBtn = GridMapLegendBtn.Create(go.transform);

        // 设置按钮（2026-12-03 主人要求）：复用 SettingsPopupUI（DDOL 弹窗自带 Canvas，自会盖在地图之上）。
        var btnGo = new GameObject("SettingsButton", typeof(RectTransform), typeof(Image), typeof(Button));
        btnGo.transform.SetParent(go.transform, false);
        var btnRt = btnGo.GetComponent<RectTransform>();
        btnRt.anchorMin = btnRt.anchorMax = new Vector2(1f, 1f);
        btnRt.pivot = new Vector2(1f, 1f);
        btnRt.anchoredPosition = new Vector2(-SettingsBtnRight, -SettingsBtnTop);
        btnRt.sizeDelta = new Vector2(SettingsBtnW, SettingsBtnH);
        var btnImg = btnGo.GetComponent<Image>();
        btnImg.color = new Color(0f, 0f, 0f, 0.5f);   // 半透黑底，压得住花花绿绿的地图背景
        var btn = btnGo.GetComponent<Button>();
        btn.onClick.AddListener(h.OnOpenSettings);
        var btnTxtGo = new GameObject("Text", typeof(RectTransform), typeof(Text));
        btnTxtGo.transform.SetParent(btnGo.transform, false);
        var btnTxt = btnTxtGo.GetComponent<Text>();
        var btnTxtRt = btnTxt.rectTransform;
        btnTxtRt.anchorMin = Vector2.zero;
        btnTxtRt.anchorMax = Vector2.one;
        btnTxtRt.offsetMin = Vector2.zero;
        btnTxtRt.offsetMax = Vector2.zero;
        btnTxt.font = GameFonts.GetChinese();
        btnTxt.fontSize = 22;
        btnTxt.alignment = TextAnchor.MiddleCenter;
        btnTxt.color = Color.white;
        btnTxt.raycastTarget = false;
        btnTxt.text = "设置";

        // 节日/活动入口（2026-12-04 主人要求）：资源条下方小图标，暂用文字按钮占位
        var festGo = new GameObject("FestivalBtn", typeof(RectTransform), typeof(Image), typeof(Button));
        festGo.transform.SetParent(go.transform, false);
        var festRt = festGo.GetComponent<RectTransform>();
        festRt.anchorMin = festRt.anchorMax = new Vector2(1f, 1f);
        festRt.pivot = new Vector2(1f, 1f);
        festRt.anchoredPosition = new Vector2(-SettingsBtnRight, -SettingsBtnTop - SettingsBtnH - 8f);
        festRt.sizeDelta = new Vector2(SettingsBtnW, SettingsBtnH);
        var festImg = festGo.GetComponent<Image>();
        festImg.color = new Color(0f, 0f, 0f, 0.5f);
        var festBtn = festGo.GetComponent<Button>();
        var festTxtGo = new GameObject("Text", typeof(RectTransform), typeof(Text));
        festTxtGo.transform.SetParent(festGo.transform, false);
        var festTxt = festTxtGo.GetComponent<Text>();
        var festTxtRt = festTxt.rectTransform;
        festTxtRt.anchorMin = Vector2.zero;
        festTxtRt.anchorMax = Vector2.one;
        festTxtRt.offsetMin = Vector2.zero;
        festTxtRt.offsetMax = Vector2.zero;
        festTxt.font = GameFonts.GetChinese();
        festTxt.fontSize = 18;
        festTxt.alignment = TextAnchor.MiddleCenter;
        festTxt.color = new Color(1f, 0.85f, 0.4f);
        festTxt.raycastTarget = false;
        festTxt.text = "活动";

        go.SetActive(false);
        return h;
    }

    void OnOpenSettings()
    {
        // 格子地图在城镇场景内开图 → 走城镇口径（显「确定」钮，不显战斗撤离）
        SettingsPopupUI.Ensure().Open(SettingsHost.Town);
    }

    static Text MakeText(Transform parent, string name, Vector2 anchor, Vector2 pivot,
        Vector2 pos, Vector2 size, int fontSize, Color color)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Text));
        go.transform.SetParent(parent, false);
        var rt = go.GetComponent<RectTransform>();
        rt.anchorMin = rt.anchorMax = anchor;
        rt.pivot = pivot;
        rt.anchoredPosition = pos;
        rt.sizeDelta = size;
        var t = go.GetComponent<Text>();
        // 团结 2022.3 已移除内建 Arial（GetBuiltinResource 会抛 ArgumentException），
        // 走项目唯一字体出口 GameFonts（fusion-pixel，2026-11-10 主人拍板全项目统一）。
        t.font = GameFonts.GetChinese();
        t.fontSize = fontSize;
        t.color = color;
        t.alignment = TextAnchor.UpperLeft;
        t.horizontalOverflow = HorizontalWrapMode.Wrap;
        t.verticalOverflow = VerticalWrapMode.Truncate;
        t.raycastTarget = false;
        return t;
    }

    public void Show() { gameObject.SetActive(true); Refresh();
        if (_chapterLabel != null) _chapterLabel.Show();
        if (_squadBar != null) _squadBar.Show();
        if (_legendBtn != null) _legendBtn.Show();
        Debug.Log("[GridMapHud] Show active=" + gameObject.activeSelf + " avatar=" + (transform.Find("Avatar") != null) + " quest=" + (_quest != null) + " chapter=" + (_chapterLabel != null) + " squad=" + (_squadBar != null) + " legend=" + (_legendBtn != null));
    }
    public void Hide()
    {
        if (_chapterLabel != null) _chapterLabel.Hide();
        if (_squadBar != null) _squadBar.Hide();
        if (_legendBtn != null) _legendBtn.Hide();
        gameObject.SetActive(false);
    }

    void Update()
    {
        if (!gameObject.activeSelf) return;
        if (Time.unscaledTime < _nextRefresh) return;
        _nextRefresh = Time.unscaledTime + RefreshInterval;
        Refresh();
    }

    void Refresh()
    {
        if (_level != null) _level.text = "Lv." + Mathf.Max(1, LevelSystem.CurrentLevel);

        if (_quest != null)
        {
            var snap = QuestBarData.Build();
            var main = snap.main;
            _quest.text = main != null && main.def.id != null ? "主线 · " + main.Desc : "主线 · 本章已完成";
        }
    }
}
