using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 格子地图左下角「地图说明」按钮 + 图例面板。
/// <para>· 图标 2026-12-06 换为主人给的「奇幻RPG像素图标组」卷轴问号图（UI/Art/设置/地图说明）；</para>
/// <para>· 【2026-12-06 二次修】面板原先是运行时画的纯色黑底 + 纯文字、贴在按钮旁边，
///   看着就是个临时框。现改用项目现成的格子地图弹窗素材，并挂到全屏 HUD root 居中展示；
///   文案/图标一律引擎内渲染，不画进图里。</para>
/// <para>· 【2026-12-06 三次修】主人把 popup_panel_mid 换成自带完整上下装饰的弹窗图
///   （750×900，border 左180/下160/右182/上190）。原 top/bottom 两层与 mid 自带边框重复，
///   顶部三层装饰挤成一坨、底部两套菱形叠着。现删净 top/bottom，只留 mid + ribbon 标题带，
///   并按新九宫格内容区重排版式。</para>
/// </summary>
public class GridMapLegendBtn : MonoBehaviour
{
    /// <summary>与 GridMapPopupUI 同一素材目录，不另起一套。</summary>
    const string ArtDir = "UI/Art/格子地图/弹窗/";

    // 【2026-12-06 主人「地图规则按钮有点小」】48 → 72。
    const float BtnSize = 72f;
    const float LeftInset = 16f;
    // 【2026-12-06 主人「撤离按钮放到左下角、规则按钮下面」】
    // 按钮本体锚点 (0,0)：bottom=120 = 撤离石门 96 高 + 8 间距 + 16 底边，Rule 在其正上方。
    const float BottomInset = 120f;

    // 【2026-12-06 三次修】新 mid 图 750×900，border 左180/下160/右182/上190。
    // 面板 640×680 → 中间干净区 278×330，标题带 58 高 + 4 行(52) + 底部提示，刚好不挤。
    const float PanelW = 640f;
    const float PanelH = 680f;

    GameObject _btnGo;
    Button _btn;
    GameObject _panel;
    bool _open;

    /// <summary>在 parent 下创建左下角问号按钮。</summary>
    public static GridMapLegendBtn Create(Transform parent)
    {
        var go = new GameObject("GridMapLegendBtn", typeof(RectTransform));
        go.transform.SetParent(parent, false);
        var rt = go.GetComponent<RectTransform>();
        rt.anchorMin = rt.anchorMax = new Vector2(0f, 0f);
        rt.pivot = new Vector2(0f, 0f);
        rt.anchoredPosition = new Vector2(LeftInset, BottomInset);
        rt.sizeDelta = new Vector2(BtnSize, BtnSize);
        var btn = go.AddComponent<GridMapLegendBtn>();
        btn.Build();
        go.SetActive(false);
        return btn;
    }

    void Build()
    {
        // 问号按钮底
        _btnGo = new GameObject("Btn", typeof(RectTransform), typeof(Image));
        _btnGo.transform.SetParent(transform, false);
        var brt = (RectTransform)_btnGo.transform;
        brt.anchorMin = Vector2.zero;
        brt.anchorMax = Vector2.one;
        brt.offsetMin = Vector2.zero;
        brt.offsetMax = Vector2.zero;
        var bImg = _btnGo.GetComponent<Image>();
        bImg.sprite = Resources.Load<Sprite>("UI/Art/设置/地图说明");
        if (bImg.sprite == null) Debug.LogError("[GridMapLegendBtn] 缺图: UI/Art/设置/地图说明（不兜底）");
        bImg.color = new Color(1f, 0.96f, 0.85f);
        bImg.raycastTarget = true;
        bImg.preserveAspect = true;

        _btn = _btnGo.AddComponent<Button>();
        _btn.onClick.AddListener(TogglePanel);

        // 【2026-12-06 主人「弹窗用项目里的资源 / 居中展示」】
        // 面板挂到 HUD 的全屏 root（不是按钮节点），anchor/pivot 居中 → 位置真值在锚点，
        // 不写死屏幕坐标；底图/标题带走项目格子地图弹窗素材（顶条/底条已删，见下）。
        _panel = new GameObject("LegendPanel", typeof(RectTransform), typeof(Image));
        _panel.transform.SetParent(transform.parent, false);
        var prt = (RectTransform)_panel.transform;
        prt.anchorMin = prt.anchorMax = new Vector2(0.5f, 0.5f);
        prt.pivot = new Vector2(0.5f, 0.5f);
        prt.anchoredPosition = Vector2.zero;
        prt.sizeDelta = new Vector2(PanelW, PanelH);
        var pImg = _panel.GetComponent<Image>();
        pImg.sprite = LoadArt("popup_panel_mid");
        pImg.type = Image.Type.Sliced;
        // 【2026-12-06 主人规范】popup_panel_mid 这张图所有使用点固定：
        // Sliced + Fill Center 勾（默认 true）+ Pixels Per Unit Multiple = 1.4。
        // 不按 1.4 设边框显示比例会偏（1.4 时四角/边框按 1/1.4 缩放，内容区更大）。
        pImg.pixelsPerUnitMultiplier = 1.4f;
        pImg.color = Color.white;
        pImg.raycastTarget = true;   // 面板本体挡射线，点面板不穿透到地图

        // 【2026-12-06 六次修】主人「点击任意地方关闭该弹窗」：面板本体接 Button，
        // 点面板任意处即关（文案与行为一致，避免「写了点任意地方、点了没反应」）。
        _panel.AddComponent<Button>().onClick.AddListener(TogglePanel);

        // 【2026-12-06 三次修】新 mid 图自带完整上下装饰（顶部徽章+翅膀、底部菱形），
        // 原 popup_panel_top / popup_panel_bottom 两层与之中重复，已删除，不再加载。

        // 【2026-12-06 四次修】主人「地图说明不要底」：去掉 popup_title_ribbon 横条，
        // 标题只留纯文字；文案一律引擎内渲染。
        // 【2026-12-06 七次修】主人「地图说明4个字要往上」：-200 → -160（顶部徽章底沿约 -100，留 60 不压）。
        MakeTextAt(_panel.transform, "Title", "地图说明", 36,
            new Color(0.98f, 0.92f, 0.55f), TextAnchor.MiddleCenter,
            new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
            new Vector2(0f, -160f), new Vector2(278f, 46f));

        BuildPanelContent();
        // 【2026-12-04 主人拍板「左下角那个标识不要默认打开」】
        _panel.SetActive(false);
    }

    void BuildPanelContent()
    {
        string[] entries =
        {
            "宝箱格：打开获奖励",
            "遭遇格：进入战斗",
            "商店格：购买装备道具",
            "NPC格：对话推进任务",
        };

        // 【2026-12-06 四次修】内容区 = 640×680 去掉九宫格固定边（左180/右182/上190/下160）→ 278×330。
        // 主人「字太小、周边还有大空隙」→ 文字放大、铺满内容区：
        // 标题 -160..-206（七次修上移）；正文 4 行从 -258 起、行距 54、行高 46，末行底 -418；
        // 提示 -478..-508（贴下边框内侧）。末行与提示留 60，提示离内容区底留 12，不挤。
        float startY = 258f;
        float rowH = 54f;
        for (int i = 0; i < entries.Length; i++)
        {
            var row = new GameObject("Row" + i, typeof(RectTransform), typeof(Text));
            row.transform.SetParent(_panel.transform, false);
            var rrt = (RectTransform)row.transform;
            rrt.anchorMin = rrt.anchorMax = new Vector2(0.5f, 1f);
            rrt.pivot = new Vector2(0.5f, 1f);
            rrt.anchoredPosition = new Vector2(0f, -(startY + i * rowH));
            rrt.sizeDelta = new Vector2(272f, 46f);
            var t = row.GetComponent<Text>();
            t.font = GameFonts.GetChinese();
            t.fontSize = 28;
            t.alignment = TextAnchor.MiddleLeft;
            t.color = new Color(0.98f, 0.96f, 0.88f);
            t.text = entries[i];
            t.raycastTarget = false;
        }

        // 【2026-12-06 五次修】主人「这行字需要再往下」：172 → 146。
        // multiplier=1.4 时底边框视觉高≈114，提示贴到 146 才像页脚（原 172 悬空偏高）。
        var hint = new GameObject("Hint", typeof(RectTransform), typeof(Text));
        hint.transform.SetParent(_panel.transform, false);
        var hrt = (RectTransform)hint.transform;
        hrt.anchorMin = hrt.anchorMax = new Vector2(0.5f, 0f);
        hrt.pivot = new Vector2(0.5f, 0f);
        hrt.anchoredPosition = new Vector2(0f, 146f);
        hrt.sizeDelta = new Vector2(272f, 30f);
        var ht = hint.GetComponent<Text>();
        ht.font = GameFonts.GetChinese();
        ht.fontSize = 20;
        ht.alignment = TextAnchor.MiddleCenter;
        ht.color = new Color(0.78f, 0.78f, 0.82f);
        // 【2026-12-06 六次修】主人定稿文案：「点击任意地方关闭该弹窗」。
        ht.text = "点击任意地方关闭该弹窗";
        ht.raycastTarget = false;
    }

    static Sprite LoadArt(string file)
    {
        var sp = Resources.Load<Sprite>(ArtDir + file);
        if (sp == null) Debug.LogError("[GridMapLegendBtn] 缺图: " + ArtDir + file + "（不兜底）");
        return sp;
    }

    static Image MakeArtImage(Transform parent, string name, string file)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Image));
        go.transform.SetParent(parent, false);
        var img = go.GetComponent<Image>();
        img.sprite = LoadArt(file);
        img.type = Image.Type.Sliced;
        img.preserveAspect = false;
        img.raycastTarget = false;
        return img;
    }

    static Text MakeTextAt(Transform parent, string name, string content, int fontSize, Color color,
        TextAnchor align, Vector2 anchor, Vector2 pivot, Vector2 pos, Vector2 size)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Text));
        go.transform.SetParent(parent, false);
        var rt = (RectTransform)go.transform;
        rt.anchorMin = rt.anchorMax = anchor;
        rt.pivot = pivot;
        rt.anchoredPosition = pos;
        rt.sizeDelta = size;
        var t = go.GetComponent<Text>();
        t.text = content;
        t.font = GameFonts.GetChinese();
        t.fontSize = fontSize;
        t.color = color;
        t.alignment = align;
        t.raycastTarget = false;
        return t;
    }

    public void Show()
    {
        gameObject.SetActive(true);
    }

    public void Hide()
    {
        _open = false;
        if (_panel != null) _panel.SetActive(false);
        gameObject.SetActive(false);
    }

    void TogglePanel()
    {
        _open = !_open;
        if (_panel != null) _panel.SetActive(_open);
    }
}
