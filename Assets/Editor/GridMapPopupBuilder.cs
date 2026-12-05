#if UNITY_EDITOR
using UnityEngine;
using UnityEngine.UI;
using UnityEditor;
using System.IO;

/// <summary>
/// 格子地图三套弹窗预制体生成器（2026-12-05 主人拍板走「方式 B · Editor 生成 prefab」）：
/// <para>· 任务卡 GridMapQuestCard——Story/SideQuest 点击弹（标题条+正文+奖励行+绿「前往」+右上 X）；</para>
/// <para>· 首领确认窗 GridMapLeaderConfirm——精英/Boss/可选/必打战斗确认（头像槽+战力行+灰「关闭」+橙「过去打」）；</para>
/// <para>· 卷轴告知窗 GridMapScrollNotice——事件/商店/休息等踩上告知（叹号徽章+事件图槽+金对勾钮）。</para>
///
/// 菜单：Tools/格子地图/生成弹窗预制体 → 产出 3 个 prefab 到 Assets/Resources/Prefabs/Town/。
/// 运行时由 GridMapPopupUI 按路径 Instantiate，节点名与本文件**必须完全一致**。
/// ⚠️ 弹窗素材 guid 为团结签发的 56 字符串，prefab 里序列化的 sprite 引用**必然 Missing**——
/// 运行时由 GridMapPopupUI.ApplyArt 按节点名 Resources.Load 路径赋图（铁律 16），prefab 引用仅作 Inspector 预览。
///
/// 版面口径（Docs/格子地图弹窗-接入方案.md §2 + UI拆分规格.md §17 三次校正后定稿）：
/// <para>· 底框三段式：Top 520×106（Simple 定宽）/ Mid 纵向拉伸（Sliced，左右各护 24px@2×）/ Bottom 520×48；</para>
/// <para>· 面板宽恒 520 逻辑，只随内容长高；按钮端头走 Sliced 横切保菱形；</para>
/// <para>· 一切居中元素按面板中心对齐；右上 X 用素材原图（紫八边形+白叉），不抠不改色。</para>
///
/// 🔴 一次性脚手架（铁律 15）：prefab 已存在则**拒绝覆盖**——主人手工调过排版后禁止再跑本菜单；
/// 之后要调直接改 prefab。缺美术资源则整体取消生成（铁律 14：不拿白块凑数）。
/// </summary>
public class GridMapPopupBuilder
{
    public const string QuestCardPath = "Assets/Resources/Prefabs/Town/GridMapQuestCard.prefab";
    public const string LeaderPath = "Assets/Resources/Prefabs/Town/GridMapLeaderConfirm.prefab";
    public const string ScrollPath = "Assets/Resources/Prefabs/Town/GridMapScrollNotice.prefab";

    const int SORT_ORDER = 910;   // GameConfig.UiSort.TownConfirm（运行时 RefreshPopup 再套一次同值）

    // ---- 美术（Resources 路径加载口径的磁盘路径；缺一张整体取消）----
    const string ART_TOP      = "Assets/Resources/UI/Art/格子地图/弹窗/popup_panel_top.png";
    const string ART_MID      = "Assets/Resources/UI/Art/格子地图/弹窗/popup_panel_mid.png";
    const string ART_BOTTOM  = "Assets/Resources/UI/Art/格子地图/弹窗/popup_panel_bottom.png";
    const string ART_CLOSE_X = "Assets/Resources/UI/Art/格子地图/弹窗/popup_close_x.png";
    const string ART_RIBBON  = "Assets/Resources/UI/Art/格子地图/弹窗/popup_title_ribbon.png";
    const string ART_DIV     = "Assets/Resources/UI/Art/格子地图/弹窗/popup_divider_line.png";
    const string ART_BTN_GRN = "Assets/Resources/UI/Art/格子地图/弹窗/popup_btn_green.png";
    const string ART_BTN_GRY = "Assets/Resources/UI/Art/格子地图/弹窗/popup_btn_gray.png";
    const string ART_BTN_ORG = "Assets/Resources/UI/Art/格子地图/弹窗/popup_btn_orange.png";
    const string ART_SCROLL  = "Assets/Resources/UI/Art/格子地图/弹窗/popup_scroll_body.png";
    const string ART_BADGE   = "Assets/Resources/UI/Art/格子地图/弹窗/popup_badge_alert.png";
    const string ART_EVTFRM  = "Assets/Resources/UI/Art/格子地图/弹窗/popup_event_frame.png";
    const string ART_BTN_GLD = "Assets/Resources/UI/Art/格子地图/弹窗/popup_btn_gold.png";
    const string ART_CHECK   = "Assets/Resources/UI/Art/格子地图/弹窗/popup_check.png";

    // ---- 文字色（UI拆分规格.md §13 实测采样）----
    static readonly Color GoldTitle = Hex("#F9D878");   // 弹窗标题 暖金
    static readonly Color BodyWhite = Hex("#E7E4EF");   // 正文 微冷白
    static readonly Color ScrollTitle = Hex("#6B4A1F"); // 卷轴标题 深棕
    static readonly Color ScrollBody = Hex("#4A3520");  // 卷轴正文 深棕
    static readonly Color BtnLabel = Hex("#F2EAD9");    // 按钮文字

    [MenuItem("Tools/格子地图/生成弹窗预制体")]
    public static void Generate()
    {
        string[] required =
        {
            ART_TOP, ART_MID, ART_BOTTOM, ART_CLOSE_X, ART_RIBBON, ART_DIV,
            ART_BTN_GRN, ART_BTN_GRY, ART_BTN_ORG,
            ART_SCROLL, ART_BADGE, ART_EVTFRM, ART_BTN_GLD, ART_CHECK
        };
        foreach (var p in required)
        {
            if (AssetDatabase.LoadAssetAtPath<Sprite>(p) == null)
            {
                Debug.LogError("[GridMapPopupBuilder] 缺少美术：" + p + "，已取消生成。");
                EditorUtility.DisplayDialog("生成取消", "缺少美术资源：\n" + p + "\n\n请先补图再生成。", "确定");
                return;
            }
        }

        // 铁律 15：已生成过的一律不覆盖（手工排版会被打回旧版）
        if (File.Exists(QuestCardPath) || File.Exists(LeaderPath) || File.Exists(ScrollPath))
        {
            Debug.LogError("[GridMapPopupBuilder] 弹窗预制体已存在，拒绝覆盖生成（铁律 15：生成后禁重跑）。"
                           + "要重生成请先手工删除旧 prefab。");
            EditorUtility.DisplayDialog("生成取消",
                "三个弹窗预制体已存在，拒绝覆盖（铁律 15）。\n\n要重生成请先删除旧 prefab 再跑菜单。", "确定");
            return;
        }

        EnsureFolders();
        ApplyNineSliceBorders();   // 九宫格边界写进 sprite（一次性资产配置，随 meta 入库）

        BuildQuestCard();
        BuildLeaderConfirm();
        BuildScrollNotice();

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Debug.Log("[GridMapPopupBuilder] 三个弹窗预制体已生成：\n" + QuestCardPath + "\n" + LeaderPath + "\n" + ScrollPath);
        EditorUtility.DisplayDialog("生成完成",
            "三个弹窗预制体已生成！\n\n" + QuestCardPath + "\n" + LeaderPath + "\n" + ScrollPath +
            "\n\n节点名已与 GridMapPopupUI 绑定路径对齐；进游戏点格子即可验收。", "确定");
    }

    // ================================================================
    // A · 任务卡（Story/SideQuest 点击弹）
    // Root
    // ├─ Dim
    // └─ Panel 520×500
    //    ├─ Top / Mid / Bottom      三段式底框
    //    ├─ CloseX 81×74            右上（pivot 右上角，内收 14）
    //    ├─ Ribbon 310×58           标题条（顶距 120）
    //    ├─ Title 34#F9D878         压在标题条中段
    //    ├─ Body 26#E7E4EF          换行宽 440，默认 2 行
    //    ├─ Divider 310×33
    //    ├─ Reward 24 富文本         奖励行（运行时填）
    //    └─ BtnGo 绿 230×73「前往」  底锚 y=26
    // ================================================================
    static void BuildQuestCard()
    {
        var root = Root("GridMapQuestCard");
        var panel = Panel(root.transform, 520f, 500f);

        Frame3(panel, 346f);   // 中段内容高 = 500-106-48
        CloseX(panel);
        Img(panel, "Ribbon", Load(ART_RIBBON), true, TopA(0.5f, 120f, new Vector2(310f, 58f)));
        Txt(panel, "Title", "任务标题", 34, GoldTitle, TopA(0.5f, 132f, new Vector2(300f, 34f)));
        Txt(panel, "Body", "正文一句话。", 26, BodyWhite, TopA(0.5f, 196f, new Vector2(440f, 68f)));
        Img(panel, "Divider", Load(ART_DIV), false, TopA(0.5f, 286f, new Vector2(310f, 33f)));
        Txt(panel, "Reward", "奖励：随章节里程碑里程序释放", 24, GoldTitle, TopA(0.5f, 337f, new Vector2(440f, 44f)));
        Button(panel, "BtnGo", Load(ART_BTN_GRN), "前往", 0.5f, 26f, new Vector2(230f, 73f));

        Save(root, QuestCardPath);
    }

    // ================================================================
    // B · 首领确认窗（精英/Boss/可选/必打共用）
    // Root
    // ├─ Dim
    // └─ Panel 520×610
    //    ├─ Top / Mid / Bottom
    //    ├─ CloseX
    //    ├─ AvatarFrame 136×125     首领头像槽（顶距 126）
    //    │   └─ Avatar              运行时换立绘
    //    ├─ Ribbon 310×58           顶距 269
    //    ├─ Title
    //    ├─ Body 440 宽
    //    ├─ Divider
    //    ├─ Power 22 富文本          战力行（运行时填，缺省隐藏）
    //    ├─ BtnClose 灰 155×68「关闭」  锚 0.32
    //    └─ BtnFight 橙 153×67「过去打」 锚 0.68
    // ================================================================
    static void BuildLeaderConfirm()
    {
        var root = Root("GridMapLeaderConfirm");
        var panel = Panel(root.transform, 520f, 610f);

        Frame3(panel, 456f);
        CloseX(panel);
        var frame = Img(panel, "AvatarFrame", Load(ART_EVTFRM), false, TopA(0.5f, 126f, new Vector2(136f, 125f)));
        var avatar = Img(frame.transform, "Avatar", null, false, CenterA(new Vector2(120f, 109f)));
        avatar.preserveAspect = true;
        avatar.raycastTarget = false;
        Img(panel, "Ribbon", Load(ART_RIBBON), true, TopA(0.5f, 269f, new Vector2(310f, 58f)));
        Txt(panel, "Title", "首领盘踞", 34, GoldTitle, TopA(0.5f, 281f, new Vector2(300f, 34f)));
        Txt(panel, "Body", "这一章的大家伙就在前面，准备好了再过去。", 26, BodyWhite,
            TopA(0.5f, 345f, new Vector2(440f, 68f)));
        Img(panel, "Divider", Load(ART_DIV), false, TopA(0.5f, 413f, new Vector2(310f, 33f)));
        Txt(panel, "Power", "当前战力 0", 22, BodyWhite, TopA(0.5f, 452f, new Vector2(440f, 30f)));
        Button(panel, "BtnClose", Load(ART_BTN_GRY), "关闭", 0.32f, 26f, new Vector2(155f, 68f));
        Button(panel, "BtnFight", Load(ART_BTN_ORG), "过去打", 0.68f, 26f, new Vector2(153f, 67f));

        Save(root, LeaderPath);
    }

    // ================================================================
    // C · 卷轴告知窗（事件/商店/休息等踩上告知）
    // Root
    // ├─ Dim
    // └─ Scroll 498×334（高度随内容长，ScrollBody Sliced 纵切）
    //    ├─ ScrollBody              卷轴底（上下卷头固定）
    //    ├─ BadgeAlert 268×115      感叹徽章，顶中压边
    //    ├─ EventFrame 136×125      事件图槽（左侧）
    //    │   └─ EventIcon           运行时换事件图
    //    ├─ Title 34#6B4A1F         右侧（中心 x=90）
    //    ├─ Body 26#4A3520
    //    └─ BtnCheck 金 270×76      底锚 y=22
    //       └─ Check 82×42          对勾（按钮水平居中）
    // ================================================================
    static void BuildScrollNotice()
    {
        var root = Root("GridMapScrollNotice");
        var scroll = Panel(root.transform, 498f, 334f);
        scroll.name = "Scroll";

        var body = Img(scroll, "ScrollBody", Load(ART_SCROLL), true, StretchA());
        var frame = Img(scroll, "EventFrame", Load(ART_EVTFRM), false,
            TopA(0.5f, -140f, 70f, new Vector2(136f, 125f)));    // 左移居中，避免压到右侧标题
        var icon = Img(frame.transform, "EventIcon", null, false, CenterA(new Vector2(120f, 109f)));
        icon.preserveAspect = true;
        icon.raycastTarget = false;
        Img(scroll, "BadgeAlert", Load(ART_BADGE), false, TopA(0.5f, -8f, new Vector2(268f, 115f)));
        Txt(scroll, "Title", "事件标题", 34, ScrollTitle, TopA(0.5f, 90f, 132f, new Vector2(300f, 34f)));
        Txt(scroll, "Body", "一句话说明。", 26, ScrollBody, TopA(0.5f, 90f, 170f, new Vector2(300f, 62f)));
        var btn = Button(scroll, "BtnCheck", Load(ART_BTN_GLD), "", 0.5f, 22f, new Vector2(270f, 76f));
        var check = Img(btn.transform, "Check", Load(ART_CHECK), false, CenterA(new Vector2(82f, 42f)));
        check.rectTransform.anchoredPosition = new Vector2(0f, 38f);   // 按钮（76 高）垂直中心
        check.raycastTarget = false;

        Save(root, ScrollPath);
    }

    // ================================================================
    // 通用件
    // ================================================================

    /// <summary>根：Canvas(ScreenSpaceCamera + 910) + Scaler(720 参考, Match Height) + GraphicRaycaster + 铺满 + Dim。</summary>
    static GameObject Root(string name)
    {
        var go = new GameObject(name,
            typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        var canvas = go.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceCamera;
        canvas.overrideSorting = true;
        canvas.sortingOrder = SORT_ORDER;
        var scaler = go.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        scaler.referenceResolution = new Vector2(GameConfig.DESIGN_WIDTH, GameConfig.DESIGN_HEIGHT);
        scaler.matchWidthOrHeight = 1f;   // 弹窗族统一 Match Height（与 MutexChoicePopup 同口径）
        Stretch(go.transform as RectTransform);

        var dim = Img(go.transform, "Dim", null, false, StretchA());
        dim.color = new Color(0f, 0f, 0f, 0.62f);
        dim.gameObject.AddComponent<Button>();   // 点暗底 = 关窗（运行时接线）
        return go;
    }

    /// <summary>面板：中心锚定、宽 520（或卷轴 498）、给定默认高。</summary>
    static RectTransform Panel(Transform parent, float w, float h)
    {
        var p = Img(parent, "Panel", null, false, CenterA(new Vector2(w, h)));
        p.raycastTarget = true;   // 面板本体挡射线（点面板空白处不穿透）
        return p.rectTransform;
    }

    /// <summary>三段式底框：Top 定宽定高 / Mid 纵向拉伸（顶锚 y=-106-中段半高）/ Bottom 定宽定高。</summary>
    static void Frame3(RectTransform panel, float midH)
    {
        Img(panel, "Top", Load(ART_TOP), false,
            BandA(new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -53f), new Vector2(0f, 106f)));
        Img(panel, "Mid", Load(ART_MID), true,
            BandA(new Vector2(0f, 1f), new Vector2(1f, 1f),
                  new Vector2(0f, -(106f + midH * 0.5f)), new Vector2(0f, midH)));
        Img(panel, "Bottom", Load(ART_BOTTOM), false,
            BandA(new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0f, 24f), new Vector2(0f, 48f)));
    }

    /// <summary>右上关闭钮：素材原图（紫八边形+白叉），pivot 右上角、内收 14。</summary>
    static void CloseX(RectTransform panel)
    {
        var x = Img(panel, "CloseX", Load(ART_CLOSE_X), false,
            new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-14f, -14f), new Vector2(81f, 74f));
        var btn = x.gameObject.AddComponent<Button>();
        btn.targetGraphic = x;
    }

    /// <summary>按钮：Sliced 端头保菱形 + Button + 拉伸 Label（文案运行时改）。</summary>
    static Button Button(Transform parent, string name, Sprite sprite, string caption, float anchorX, float y, Vector2 size)
    {
        var img = Img(parent, name, sprite, true,
            new Vector2(anchorX, 0f), new Vector2(anchorX, 0f), new Vector2(0.5f, 0f),
            new Vector2(0f, y), size);
        var btn = img.gameObject.AddComponent<Button>();
        btn.targetGraphic = img;
        Txt(img.transform, "Label", caption, 32, BtnLabel, StretchA());
        return btn;
    }

    // ---- 几何小工具（全部直写，不搞隐式状态）----

    /// <summary>顶锚居中：anchor=(x,1)，pivot 顶中，pos.y = 距面板顶的距离；posX≠0.5 时水平偏移。</summary>
    static Geometry TopA(float anchorX, float topDist, Vector2 size)
        => new Geometry(new Vector2(anchorX, 1f), new Vector2(anchorX, 1f), new Vector2(0.5f, 1f),
                        new Vector2(0f, -topDist), size);

    /// <summary>顶锚居中 + 水平偏移（卷轴标题/正文在事件图右侧用）。</summary>
    static Geometry TopA(float anchorX, float posX, float topDist, Vector2 size)
        => new Geometry(new Vector2(anchorX, 1f), new Vector2(anchorX, 1f), new Vector2(0.5f, 1f),
                        new Vector2(posX, -topDist), size);

    /// <summary>中锚居中。</summary>
    static Geometry CenterA(Vector2 size)
        => new Geometry(new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                        Vector2.zero, size);

    /// <summary>横向铺满带：anchorMin=(0,ay) anchorMax=(1,ay)。</summary>
    static Geometry BandA(Vector2 amin, Vector2 amax, Vector2 pos, Vector2 size)
        => new Geometry(amin, amax, new Vector2(0.5f, 0.5f), pos, size);

    /// <summary>铺满父节点。</summary>
    static Geometry StretchA()
        => new Geometry(Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);

    /// <summary>几何四元组（anchorMin/anchorMax/pivot/pos/size）。</summary>
    struct Geometry
    {
        public Vector2 Amn, Amx, Pivot, Pos, Size;
        public Geometry(Vector2 amn, Vector2 amx, Vector2 pivot, Vector2 pos, Vector2 size)
        { Amn = amn; Amx = amx; Pivot = pivot; Pos = pos; Size = size; }
    }

    static Image Img(Transform parent, string name, Sprite sprite, bool sliced, Geometry g)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        go.transform.SetParent(parent, false);
        var img = go.GetComponent<Image>();
        img.sprite = sprite;
        if (sprite != null && sliced) img.type = Image.Type.Sliced;
        img.color = sprite != null ? Color.white : new Color(0f, 0f, 0f, 0.62f);
        img.raycastTarget = true;
        Apply(img.rectTransform, g);
        return img;
    }

    /// <summary>几何直写重载（关闭钮/按钮用）。</summary>
    static Image Img(Transform parent, string name, Sprite sprite, bool sliced,
        Vector2 amin, Vector2 amax, Vector2 pivot, Vector2 pos, Vector2 size)
    {
        var img = Img(parent, name, sprite, sliced,
            new Geometry(amin, amax, pivot, pos, size));
        return img;
    }

    static void Apply(RectTransform rt, Geometry g)
    {
        rt.anchorMin = g.Amn;
        rt.anchorMax = g.Amx;
        rt.pivot = g.Pivot;
        rt.anchoredPosition = g.Pos;
        rt.sizeDelta = g.Size;
    }

    static Text Txt(Transform parent, string name, string content, int size, Color color, Geometry g)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Text));
        go.transform.SetParent(parent, false);
        var t = go.GetComponent<Text>();
        t.font = GameFonts.GetChinese();
        t.text = content;
        t.fontSize = size;
        t.color = color;
        t.alignment = TextAnchor.MiddleCenter;
        t.raycastTarget = false;
        t.horizontalOverflow = HorizontalWrapMode.Wrap;
        t.verticalOverflow = VerticalWrapMode.Overflow;
        Apply(t.rectTransform, g);
        return t;
    }

    static Sprite Load(string path) => AssetDatabase.LoadAssetAtPath<Sprite>(path);

    static void Stretch(RectTransform rt)
    {
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;
        rt.pivot = new Vector2(0.5f, 0.5f);
    }

    static void EnsureFolders()
    {
        if (AssetDatabase.IsValidFolder("Assets/Resources/Prefabs/Town")) return;
        if (!AssetDatabase.IsValidFolder("Assets/Resources/Prefabs"))
            AssetDatabase.CreateFolder("Assets/Resources", "Prefabs");
        AssetDatabase.CreateFolder("Assets/Resources/Prefabs", "Town");
    }

    static void Save(GameObject root, string path)
    {
        PrefabUtility.SaveAsPrefabAsset(root, path);
        Object.DestroyImmediate(root);
    }

    /// <summary>
    /// 九宫格边界写入 sprite.meta（一次性资产配置；Sprite.border 在 API 层只读，
    /// 改导入设置唯一途径 = 改 .meta 的 spriteBorder 行再重导入，与 EnsureMeta 同口径）：
    /// <para>· Mid  (24, 0, 24, 0)      左右护描边，纵向自由拉伸；</para>
    /// <para>· Ribbon (56,16,56,16)   两端金菱形固定；</para>
    /// <para>· 绿钮 (48,8,48,8) / 灰钮 (44,8,44,8) / 橙钮 (48,8,48,8) / 金钮 (48,8,48,8)：端头菱形固定、中段横切；</para>
    /// <para>· ScrollBody (128,56,128,56)：上下卷头固定、中段羊皮纸纵拉。</para>
    /// </summary>
    static void ApplyNineSliceBorders()
    {
        SetBorder(ART_MID, 24f, 0f, 24f, 0f);
        SetBorder(ART_RIBBON, 56f, 16f, 56f, 16f);
        SetBorder(ART_BTN_GRN, 48f, 8f, 48f, 8f);
        SetBorder(ART_BTN_GRY, 44f, 8f, 44f, 8f);
        SetBorder(ART_BTN_ORG, 48f, 8f, 48f, 8f);
        SetBorder(ART_BTN_GLD, 48f, 8f, 48f, 8f);
        SetBorder(ART_SCROLL, 128f, 56f, 128f, 56f);
    }

    /// <summary>改 .meta 的 spriteBorder 行（不存在则插到 spriteMode 后），随后 ForceUpdate 重导入。</summary>
    static void SetBorder(string assetPath, float left, float bottom, float right, float top)
    {
        var metaPath = assetPath + ".meta";
        if (!File.Exists(metaPath)) return;
        var text = File.ReadAllText(metaPath);
        var line = "spriteBorder: {x: " + left + ", y: " + bottom + ", z: " + right + ", w: " + top + "}";
        if (System.Text.RegularExpressions.Regex.IsMatch(text, @"^\s*spriteBorder:.*$", System.Text.RegularExpressions.RegexOptions.Multiline))
        {
            text = System.Text.RegularExpressions.Regex.Replace(text,
                @"^(\s*)spriteBorder: \{.*\}$", "$1" + line,
                System.Text.RegularExpressions.RegexOptions.Multiline);
        }
        else
        {
            text = System.Text.RegularExpressions.Regex.Replace(text,
                @"^(\s*spriteMode: .*)$", "$1\n  " + line,
                System.Text.RegularExpressions.RegexOptions.Multiline);
        }
        File.WriteAllText(metaPath, text);
        AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceUpdate);
    }

    static Color Hex(string hex)
    {
        var c = Color.white;
        ColorUtility.TryParseHtmlString(hex, out c);
        return c;
    }
}
#endif
