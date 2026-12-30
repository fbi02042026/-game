using System;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 骰子抽奖弹窗（2026-12-08 主人拍板）：顶部骰子图标 + 标题「神秘骰子」+ 一行说明 +
/// 「抽奖 / 十连」两按钮。照 GridMapGambleUI 同款代码生成模式（不依赖 prefab），
/// 底图同目录 popup_panel_mid（Sliced + PPU×1.4）。🔴 图标走 Resources.Load 路径加载（铁律 16）。
/// </summary>
public static class GridMapLuckyDrawUI
{
    const string ArtDir = "UI/Art/格子地图/弹窗/";
    const string DicePath = "UI/PlayerNaming/dice";

    static GameObject _active;
    static Text _bodyText;   // BuildPanel 时绑定，RefreshBody 更新（弹窗重建自动重绑）

    /// <summary>打开骰子抽奖弹窗。onDraw = 玩家点按钮回调（true = 十连）。</summary>
    public static void Show(Action<bool> onDraw)
    {
        if (_active != null) Destroy(_active);
        _active = BuildPanel(onDraw);
    }

    /// <summary>抽奖后刷新正文（余额）；弹窗开着才刷。</summary>
    public static void RefreshBody(long coins)
    {
        if (_bodyText == null) return;
        _bodyText.text = "掷一次 " + GridMapLuckyDrawDefs.DrawCost + " 枚抽奖币，"
            + "奖品：金币 / 区间体力 / 徽记 / 佣兵碎片 / 礼物 / 少量钻石 / 装备\n"
            + "当前抽奖币：" + coins + "（只在格子地图获取与使用）";
    }

    static GameObject BuildPanel(Action<bool> onDraw)
    {
        var canvasGo = new GameObject("GridMapLuckyDraw", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        var canvas = canvasGo.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = GameConfig.UiSort.TownConfirm;
        var scaler = canvasGo.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(720, 1280);

        // 暗底（点暗底 = 关窗）
        var dimGo = new GameObject("Dim", typeof(RectTransform), typeof(Image), typeof(Button));
        dimGo.transform.SetParent(canvasGo.transform, false);
        var dimRt = (RectTransform)dimGo.transform;
        dimRt.anchorMin = Vector2.zero; dimRt.anchorMax = Vector2.one;
        dimRt.offsetMin = Vector2.zero; dimRt.offsetMax = Vector2.zero;
        var dimImg = dimGo.GetComponent<Image>();
        dimImg.color = new Color(0, 0, 0, 0.6f);
        dimGo.GetComponent<Button>().onClick.AddListener(() => { Destroy(canvasGo); });

        // 面板容器（照 GridMapGambleUI：Panel 520 宽透明容器 + Mid 子节点拉伸）
        var panelGo = new GameObject("Panel", typeof(RectTransform), typeof(Image));
        panelGo.transform.SetParent(canvasGo.transform, false);
        var panelRt = (RectTransform)panelGo.transform;
        panelRt.anchorMin = new Vector2(0.5f, 0.5f); panelRt.anchorMax = new Vector2(0.5f, 0.5f);
        panelRt.pivot = new Vector2(0.5f, 0.5f);
        panelRt.sizeDelta = new Vector2(520, 560);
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
        if (midSprite == null) Debug.LogError("[GridMapLuckyDrawUI] 缺图: popup_panel_mid");
        else
        {
            midImg.sprite = midSprite;
            midImg.type = Image.Type.Sliced;
            midImg.pixelsPerUnitMultiplier = 1.4f;   // 铁律 23
            midImg.color = Color.white;
        }

        // 顶部骰子图标（弹窗顶部，主人「弹窗的顶部可以是筛子的图标」）
        var diceGo = new GameObject("DiceIcon", typeof(RectTransform), typeof(Image));
        diceGo.transform.SetParent(panelGo.transform, false);
        var diceRt = (RectTransform)diceGo.transform;
        diceRt.anchorMin = new Vector2(0.5f, 1f); diceRt.anchorMax = new Vector2(0.5f, 1f);
        diceRt.pivot = new Vector2(0.5f, 1f);
        diceRt.sizeDelta = new Vector2(90, 90);
        diceRt.anchoredPosition = new Vector2(0, -70);
        var diceImg = diceGo.GetComponent<Image>();
        var diceSprite = Resources.Load<Sprite>(DicePath);
        if (diceSprite == null) Debug.LogError("[GridMapLuckyDrawUI] 缺骰子图: Resources/" + DicePath);
        else { diceImg.sprite = diceSprite; diceImg.preserveAspect = true; }
        diceImg.raycastTarget = false;

        // 标题条
        var ribbonGo = new GameObject("Ribbon", typeof(RectTransform), typeof(Image));
        ribbonGo.transform.SetParent(panelGo.transform, false);
        var ribbonRt = (RectTransform)ribbonGo.transform;
        ribbonRt.anchorMin = new Vector2(0.5f, 1f); ribbonRt.anchorMax = new Vector2(0.5f, 1f);
        ribbonRt.pivot = new Vector2(0.5f, 1f);
        ribbonRt.sizeDelta = new Vector2(400, 50);
        ribbonRt.anchoredPosition = new Vector2(0, -170);
        ApplySprite(ribbonGo, "popup_title_ribbon", "Ribbon");
        var ribbonText = MakeText(ribbonGo.transform, "Title", "神秘骰子", 20, TextAnchor.MiddleCenter);
        ribbonText.color = new Color(0.98f, 0.92f, 0.55f, 1f);

        // 说明正文（余额 + 上次结果由 RefreshBody 刷新）
        var bodyGo = new GameObject("Body", typeof(RectTransform), typeof(Text));
        bodyGo.transform.SetParent(panelGo.transform, false);
        var bodyRt = (RectTransform)bodyGo.transform;
        bodyRt.anchorMin = new Vector2(0.5f, 0.5f); bodyRt.anchorMax = new Vector2(0.5f, 0.5f);
        bodyRt.pivot = new Vector2(0.5f, 0.5f);
        bodyRt.sizeDelta = new Vector2(460, 90);
        bodyRt.anchoredPosition = new Vector2(0, 20);
        var bodyText = bodyGo.GetComponent<Text>();
        bodyText.fontSize = 16; bodyText.alignment = TextAnchor.MiddleCenter;
        bodyText.color = new Color(0.9f, 0.9f, 0.95f, 1f);
        _bodyText = bodyText;

        // 两按钮：抽奖 / 十连（照主人「两个按钮 一个抽奖 一个十连」）
        MakeDrawButton(panelGo.transform, "BtnDraw", "抽奖",
            GridMapLuckyDrawDefs.DrawCost, new Vector2(-110, -110), "popup_btn_gold", () => onDraw?.Invoke(false));
        MakeDrawButton(panelGo.transform, "BtnTen", "十连",
            GridMapLuckyDrawDefs.TenPullCost, new Vector2(110, -110), "popup_btn_orange", () => onDraw?.Invoke(true));

        RefreshBody(0);
        return canvasGo;
    }

    static void MakeDrawButton(Transform panel, string name, string label, int cost, Vector2 pos, string art, Action onClick)
    {
        var btnGo = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(Button));
        btnGo.transform.SetParent(panel, false);
        var btnRt = (RectTransform)btnGo.transform;
        btnRt.anchorMin = new Vector2(0.5f, 0.5f); btnRt.anchorMax = new Vector2(0.5f, 0.5f);
        btnRt.pivot = new Vector2(0.5f, 0.5f);
        btnRt.sizeDelta = new Vector2(190, 56);
        btnRt.anchoredPosition = pos;
        ApplySprite(btnGo, art, name);
        var lab = MakeText(btnGo.transform, "Label", label + "\n" + cost + " 币", 15, TextAnchor.MiddleCenter);
        lab.color = Color.white;
        btnGo.GetComponent<Button>().onClick.AddListener(() => onClick());
    }

    static void ApplySprite(GameObject go, string artFile, string nodeName)
    {
        var img = go.GetComponent<Image>();
        if (img == null) return;
        var sprite = Resources.Load<Sprite>(ArtDir + artFile);
        if (sprite == null)
        {
            Debug.LogError("[GridMapLuckyDrawUI] 找不到素材 Resources/" + ArtDir + artFile);
            return;
        }
        img.sprite = sprite;
        img.type = Image.Type.Sliced;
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
