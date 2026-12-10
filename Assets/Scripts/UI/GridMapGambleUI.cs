using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 格子地图赌坊弹窗（2026-12-06 主人拍板）：
/// 玩家选池（攻击/防御/幸运）→ 扣抽奖币 → 池内随机抽一个 buff + 随机品质 → 显示结果。
/// 底图只用 popup_panel_mid 一张完整弹窗图（Sliced + PPU×1.4，2026-12-06 主人拍板不再叠 Top/Bottom），按钮素材同目录。
/// 🔴 代码生成 UI，不依赖 prefab；图标走 Resources.Load 路径加载（铁律 16）。
/// </summary>
public static class GridMapGambleUI
{
    const string ArtDir = "UI/Art/格子地图/弹窗/";
    public const int DrawCost = 10;   // 每次抽奖消耗探索币（ResourceType.Mileage，2026-12-10 与挂机抽奖币分开）

    static GameObject _active;

    /// <summary>
    /// 打开赌坊。onDraw = 玩家选池后回调（GambitPool），由调用方扣币+结算+写 buff。
    /// onClose = 关闭回调。
    /// </summary>
    public static void Show(Action<GambitPool> onDraw, Action onClose = null)
    {
        if (_active != null) Destroy(_active);
        _active = BuildPanel(onDraw, onClose);
    }

    static GameObject BuildPanel(Action<GambitPool> onDraw, Action onClose)
    {
        var canvasGo = new GameObject("GridMapGamble", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        var canvas = canvasGo.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = GameConfig.UiSort.TownConfirm;
        var scaler = canvasGo.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(720, 1280);

        // 暗底
        var dimGo = new GameObject("Dim", typeof(RectTransform), typeof(Image), typeof(Button));
        dimGo.transform.SetParent(canvasGo.transform, false);
        var dimRt = (RectTransform)dimGo.transform;
        dimRt.anchorMin = Vector2.zero; dimRt.anchorMax = Vector2.one;
        dimRt.offsetMin = Vector2.zero; dimRt.offsetMax = Vector2.zero;
        var dimImg = dimGo.GetComponent<Image>();
        dimImg.color = new Color(0, 0, 0, 0.6f);
        dimGo.GetComponent<Button>().onClick.AddListener(() => { Destroy(canvasGo); onClose?.Invoke(); });

        // 面板容器（照 GridMapQuestCard 口径：Panel 520 宽、无 sprite，Mid 子节点拉伸）
        var panelGo = new GameObject("Panel", typeof(RectTransform), typeof(Image));
        panelGo.transform.SetParent(canvasGo.transform, false);
        var panelRt = (RectTransform)panelGo.transform;
        panelRt.anchorMin = new Vector2(0.5f, 0.5f); panelRt.anchorMax = new Vector2(0.5f, 0.5f);
        panelRt.pivot = new Vector2(0.5f, 0.5f);
        panelRt.sizeDelta = new Vector2(520, 520);
        panelRt.anchoredPosition = Vector2.zero;
        var panelImg = panelGo.GetComponent<Image>();
        panelImg.color = new Color(0, 0, 0, 0);   // 容器透明，底图全靠 Mid 子节点

        // Mid 子节点（照 QuestCard：Sliced + FillCenter + PPU×1.4，锚定拉伸、高自由）
        var midGo = new GameObject("Mid", typeof(RectTransform), typeof(Image));
        midGo.transform.SetParent(panelGo.transform, false);
        var midRt = (RectTransform)midGo.transform;
        midRt.anchorMin = new Vector2(0f, 1f); midRt.anchorMax = new Vector2(1f, 1f);
        midRt.pivot = new Vector2(0.5f, 1f);
        midRt.offsetMin = Vector2.zero; midRt.offsetMax = Vector2.zero;   // 拉伸填满 Panel
        var midImg = midGo.GetComponent<Image>();
        var midSprite = Resources.Load<Sprite>(ArtDir + "popup_panel_mid");
        if (midSprite == null) Debug.LogError("[GridMapGambleUI] 缺图: popup_panel_mid");
        else
        {
            midImg.sprite = midSprite;
            midImg.type = Image.Type.Sliced;
            midImg.pixelsPerUnitMultiplier = 1.4f;   // 铁律 23
            midImg.color = Color.white;
        }

        // 标题条（顶部徽章底沿约 -100，标题带下移到 -110 避开）
        var ribbonGo = new GameObject("Ribbon", typeof(RectTransform), typeof(Image));
        ribbonGo.transform.SetParent(panelGo.transform, false);
        var ribbonRt = (RectTransform)ribbonGo.transform;
        ribbonRt.anchorMin = new Vector2(0.5f, 1f); ribbonRt.anchorMax = new Vector2(0.5f, 1f);
        ribbonRt.pivot = new Vector2(0.5f, 1f);
        ribbonRt.sizeDelta = new Vector2(400, 50);
        ribbonRt.anchoredPosition = new Vector2(0, -110);
        ApplySprite(ribbonGo, "popup_title_ribbon", "Ribbon");
        var ribbonText = MakeText(ribbonGo.transform, "Title", "赌坊", 20, TextAnchor.MiddleCenter);
        ribbonText.color = new Color(0.98f, 0.92f, 0.55f, 1f);

        // 正文
        var bodyGo = new GameObject("Body", typeof(RectTransform), typeof(Text));
        bodyGo.transform.SetParent(panelGo.transform, false);
        var bodyRt = (RectTransform)bodyGo.transform;
        bodyRt.anchorMin = new Vector2(0.5f, 0.5f); bodyRt.anchorMax = new Vector2(0.5f, 0.5f);
        bodyRt.pivot = new Vector2(0.5f, 0.5f);
        bodyRt.sizeDelta = new Vector2(480, 60);
        bodyRt.anchoredPosition = new Vector2(0, 40);
        var bodyText = bodyGo.GetComponent<Text>();
        bodyText.text = "选一个池子，押 " + DrawCost + " 探索币抽 buff\n（品质随机：普通/稀有/史诗）";
        bodyText.fontSize = 16; bodyText.alignment = TextAnchor.MiddleCenter;
        bodyText.color = new Color(0.9f, 0.9f, 0.95f, 1f);

        // 三个池按钮
        string[] poolNames = { "攻击池", "防御池", "幸运池" };
        GambitPool[] pools = { GambitPool.Attack, GambitPool.Defense, GambitPool.Luck };
        float btnW = 150, btnH = 50, gap = 16;
        float totalW = btnW * 3 + gap * 2;
        float startX = -totalW / 2f + btnW / 2f;
        for (int i = 0; i < 3; i++)
        {
            var btnGo = new GameObject("BtnPool_" + poolNames[i], typeof(RectTransform), typeof(Image), typeof(Button));
            btnGo.transform.SetParent(panelGo.transform, false);
            var btnRt = (RectTransform)btnGo.transform;
            btnRt.anchorMin = new Vector2(0.5f, 0.5f); btnRt.anchorMax = new Vector2(0.5f, 0.5f);
            btnRt.pivot = new Vector2(0.5f, 0.5f);
            btnRt.sizeDelta = new Vector2(btnW, btnH);
            btnRt.anchoredPosition = new Vector2(startX + i * (btnW + gap), -30);
            ApplySprite(btnGo, i == 0 ? "popup_btn_orange" : i == 1 ? "popup_btn_green" : "popup_btn_gold", "BtnPool");
            var label = MakeText(btnGo.transform, "Label", poolNames[i], 16, TextAnchor.MiddleCenter);
            label.color = Color.white;
            var btn = btnGo.GetComponent<Button>();
            int captured = i;
            btn.onClick.AddListener(() => { Destroy(canvasGo); onDraw?.Invoke(pools[captured]); });
        }

        // 关闭按钮
        var closeGo = new GameObject("BtnClose", typeof(RectTransform), typeof(Image), typeof(Button));
        closeGo.transform.SetParent(panelGo.transform, false);
        var closeRt = (RectTransform)closeGo.transform;
        closeRt.anchorMin = new Vector2(1f, 0f); closeRt.anchorMax = new Vector2(1f, 0f);
        closeRt.pivot = new Vector2(1f, 0f);
        closeRt.sizeDelta = new Vector2(120, 44);
        closeRt.anchoredPosition = new Vector2(-20, 20);
        ApplySprite(closeGo, "popup_btn_gray", "BtnClose");
        var closeLabel = MakeText(closeGo.transform, "Label", "离开", 16, TextAnchor.MiddleCenter);
        closeLabel.color = Color.white;
        closeGo.GetComponent<Button>().onClick.AddListener(() => { Destroy(canvasGo); onClose?.Invoke(); });

        return canvasGo;
    }

    /// <summary>显示抽奖结果（翻牌后调用）。</summary>
    public static void ShowResult(GambitDef def, GambitQuality quality, Action onClose)
    {
        if (_active != null) Destroy(_active);
        _active = BuildResultPanel(def, quality, onClose);
    }

    static GameObject BuildResultPanel(GambitDef def, GambitQuality quality, Action onClose)
    {
        var canvasGo = new GameObject("GridMapGambleResult", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        var canvas = canvasGo.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = GameConfig.UiSort.TownConfirm;
        var scaler = canvasGo.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(720, 1280);

        var dimGo = new GameObject("Dim", typeof(RectTransform), typeof(Image), typeof(Button));
        dimGo.transform.SetParent(canvasGo.transform, false);
        var dimRt = (RectTransform)dimGo.transform;
        dimRt.anchorMin = Vector2.zero; dimRt.anchorMax = Vector2.one;
        dimRt.offsetMin = Vector2.zero; dimRt.offsetMax = Vector2.zero;
        dimGo.GetComponent<Image>().color = new Color(0, 0, 0, 0.6f);
        dimGo.GetComponent<Button>().onClick.AddListener(() => { Destroy(canvasGo); onClose?.Invoke(); });

        // 结果面板（同样照 QuestCard：Panel 520 宽容器 + Mid 子节点拉伸）
        var panelGo = new GameObject("Panel", typeof(RectTransform), typeof(Image));
        panelGo.transform.SetParent(canvasGo.transform, false);
        var panelRt = (RectTransform)panelGo.transform;
        panelRt.anchorMin = new Vector2(0.5f, 0.5f); panelRt.anchorMax = new Vector2(0.5f, 0.5f);
        panelRt.pivot = new Vector2(0.5f, 0.5f);
        panelRt.sizeDelta = new Vector2(520, 420);
        panelRt.anchoredPosition = Vector2.zero;
        panelGo.GetComponent<Image>().color = new Color(0, 0, 0, 0);

        var midGo = new GameObject("Mid", typeof(RectTransform), typeof(Image));
        midGo.transform.SetParent(panelGo.transform, false);
        var midRt = (RectTransform)midGo.transform;
        midRt.anchorMin = new Vector2(0f, 1f); midRt.anchorMax = new Vector2(1f, 1f);
        midRt.pivot = new Vector2(0.5f, 1f);
        midRt.offsetMin = Vector2.zero; midRt.offsetMax = Vector2.zero;
        var midImg = midGo.GetComponent<Image>();
        var midSprite = Resources.Load<Sprite>(ArtDir + "popup_panel_mid");
        if (midSprite == null) Debug.LogError("[GridMapGambleUI] 缺图: popup_panel_mid");
        else
        {
            midImg.sprite = midSprite;
            midImg.type = Image.Type.Sliced;
            midImg.pixelsPerUnitMultiplier = 1.4f;
            midImg.color = Color.white;
        }

        // 品质标签
        var qGo = new GameObject("Quality", typeof(RectTransform), typeof(Text));
        qGo.transform.SetParent(panelGo.transform, false);
        var qRt = (RectTransform)qGo.transform;
        qRt.anchorMin = new Vector2(0.5f, 1f); qRt.anchorMax = new Vector2(0.5f, 1f);
        qRt.pivot = new Vector2(0.5f, 1f);
        qRt.sizeDelta = new Vector2(200, 30);
        qRt.anchoredPosition = new Vector2(0, -60);
        var qText = qGo.GetComponent<Text>();
        qText.text = GambitDef.QualityName(quality) + "品质";
        qText.fontSize = 18; qText.alignment = TextAnchor.MiddleCenter;
        qText.font = GameFonts.GetChinese();
        qText.color = GambitDef.QualityColor(quality);

        // 图标
        var iconGo = new GameObject("Icon", typeof(RectTransform), typeof(Image));
        iconGo.transform.SetParent(panelGo.transform, false);
        var iconRt = (RectTransform)iconGo.transform;
        iconRt.anchorMin = new Vector2(0.5f, 0.5f); iconRt.anchorMax = new Vector2(0.5f, 0.5f);
        iconRt.pivot = new Vector2(0.5f, 0.5f);
        iconRt.sizeDelta = new Vector2(80, 80);
        iconRt.anchoredPosition = new Vector2(0, 40);
        var iconImg = iconGo.GetComponent<Image>();
        var sprite = Resources.Load<Sprite>(def.IconPath);
        if (sprite != null) { iconImg.sprite = sprite; iconImg.preserveAspect = true; }

        // 事件名
        var nameGo = new GameObject("Name", typeof(RectTransform), typeof(Text));
        nameGo.transform.SetParent(panelGo.transform, false);
        var nameRt = (RectTransform)nameGo.transform;
        nameRt.anchorMin = new Vector2(0.5f, 0.5f); nameRt.anchorMax = new Vector2(0.5f, 0.5f);
        nameRt.pivot = new Vector2(0.5f, 0.5f);
        nameRt.sizeDelta = new Vector2(400, 30);
        nameRt.anchoredPosition = new Vector2(0, -30);
        var nameText = nameGo.GetComponent<Text>();
        nameText.text = def.Name; nameText.fontSize = 22; nameText.alignment = TextAnchor.MiddleCenter;
        nameText.font = GameFonts.GetChinese();
        nameText.color = Color.white;

        // 增益
        var buffGo = new GameObject("Buff", typeof(RectTransform), typeof(Text));
        buffGo.transform.SetParent(panelGo.transform, false);
        var buffRt = (RectTransform)buffGo.transform;
        buffRt.anchorMin = new Vector2(0.5f, 0.5f); buffRt.anchorMax = new Vector2(0.5f, 0.5f);
        buffRt.pivot = new Vector2(0.5f, 0.5f);
        buffRt.sizeDelta = new Vector2(400, 28);
        buffRt.anchoredPosition = new Vector2(0, -70);
        var buffText = buffGo.GetComponent<Text>();
        buffText.text = "+ " + def.BuffText; buffText.fontSize = 16; buffText.alignment = TextAnchor.MiddleCenter;
        buffText.font = GameFonts.GetChinese();
        buffText.color = new Color(0.4f, 0.9f, 0.4f, 1f);

        // 代价
        var costGo = new GameObject("Cost", typeof(RectTransform), typeof(Text));
        costGo.transform.SetParent(panelGo.transform, false);
        var costRt = (RectTransform)costGo.transform;
        costRt.anchorMin = new Vector2(0.5f, 0.5f); costRt.anchorMax = new Vector2(0.5f, 0.5f);
        costRt.pivot = new Vector2(0.5f, 0.5f);
        costRt.sizeDelta = new Vector2(400, 28);
        costRt.anchoredPosition = new Vector2(0, -100);
        var costText = costGo.GetComponent<Text>();
        costText.text = "- " + def.CostText; costText.fontSize = 16; costText.alignment = TextAnchor.MiddleCenter;
        costText.font = GameFonts.GetChinese();
        costText.color = new Color(0.9f, 0.4f, 0.4f, 1f);

        // 确认按钮
        var okGo = new GameObject("BtnOk", typeof(RectTransform), typeof(Image), typeof(Button));
        okGo.transform.SetParent(panelGo.transform, false);
        var okRt = (RectTransform)okGo.transform;
        okRt.anchorMin = new Vector2(0.5f, 0f); okRt.anchorMax = new Vector2(0.5f, 0f);
        okRt.pivot = new Vector2(0.5f, 0f);
        okRt.sizeDelta = new Vector2(200, 44);
        // 【2026-12-06 只留 Mid】底边框视觉高≈114，确认钮上移避开：+20 → +105。
        okRt.anchoredPosition = new Vector2(0, 105);
        ApplySprite(okGo, "popup_btn_green", "BtnOk");
        var okLabel = MakeText(okGo.transform, "Label", "收下", 18, TextAnchor.MiddleCenter);
        okLabel.color = Color.white;
        okGo.GetComponent<Button>().onClick.AddListener(() => { Destroy(canvasGo); onClose?.Invoke(); });

        return canvasGo;
    }

    static void ApplySprite(GameObject go, string artFile, string nodeName)
    {
        var img = go.GetComponent<Image>();
        if (img == null) return;
        var sprite = Resources.Load<Sprite>(ArtDir + artFile);
        if (sprite == null)
        {
            Debug.LogError("[GridMapGambleUI] 找不到素材 Resources/" + ArtDir + artFile);
            return;
        }
        img.sprite = sprite;
        img.type = Image.Type.Sliced;
        // 【2026-12-06 主人规范】popup_panel_mid 这张图固定 Pixels Per Unit Multiple = 1.4（铁律 23），仅此图生效。
        if (artFile == "popup_panel_mid") img.pixelsPerUnitMultiplier = 1.4f;
    }

    static Text MakeText(Transform parent, string name, string content, int fontSize, TextAnchor anchor)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Text));
        go.transform.SetParent(parent, false);
        var rt = (RectTransform)go.transform;
        rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one;
        rt.offsetMin = Vector2.zero; rt.offsetMax = Vector2.zero;
        var text = go.GetComponent<Text>();
        text.text = content; text.fontSize = fontSize; text.alignment = anchor;
        text.font = GameFonts.GetChinese();
        text.horizontalOverflow = HorizontalWrapMode.Overflow;
        text.verticalOverflow = VerticalWrapMode.Overflow;
        return text;
    }

    static void Destroy(GameObject go)
    {
        if (go == null) return;
        if (_active == go) _active = null;
        UnityEngine.Object.Destroy(go);
    }
}
