using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 精英/Boss 战前三选一事件界面（2026-12-06 主人拍板）：
/// 从 8 个事件中随机抽 3 张、玩家必选 1 张、选中后写战斗 buff。
/// 可刷新：看广告免费刷一次 / 花 50 钻石刷一次。
/// 复用 GridMapPopupUI 的弹窗底图素材与按钮素材；图标走 Resources.Load 路径加载（铁律 16）。
/// </summary>
public static class GridMapEventChoiceUI
{
    const string ArtDir = "UI/Art/格子地图/弹窗/";
    const int RefreshDiamondCost = 50;   // 钻石刷新一次消耗

    static GameObject _active;
    static List<GambitDef> _currentEvents;
    static Action<GambitDef> _onPick;
    static int _seed;

    /// <summary>
    /// 显示三选一。events = 3 个事件定义；onPick = 玩家选中后回调。
    /// seed = 随机种子（刷新时 +1 以取不同组合）。
    /// </summary>
    public static void Show(List<GambitDef> events, Action<GambitDef> onPick, int seed = 0)
    {
        if (_active != null) Destroy(_active);
        _currentEvents = events;
        _onPick = onPick;
        _seed = seed;
        _active = BuildPanel(events, onPick, seed);
    }

    static GameObject BuildPanel(List<GambitDef> events, Action<GambitDef> onPick, int seed)
    {
        var canvasGo = new GameObject("GridMapEventChoice", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        var canvas = canvasGo.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = GameConfig.UiSort.TownConfirm;
        var scaler = canvasGo.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(720, 1280);

        // 暗底（不可点——必须选一个）
        var dimGo = new GameObject("Dim", typeof(RectTransform), typeof(Image));
        dimGo.transform.SetParent(canvasGo.transform, false);
        var dimRt = (RectTransform)dimGo.transform;
        dimRt.anchorMin = Vector2.zero; dimRt.anchorMax = Vector2.one;
        dimRt.offsetMin = Vector2.zero; dimRt.offsetMax = Vector2.zero;
        dimGo.GetComponent<Image>().color = new Color(0, 0, 0, 0.7f);

        // 面板容器（照 GridMapQuestCard 口径：Panel 520 宽、无 sprite，Mid 子节点拉伸）
        var panelGo = new GameObject("Panel", typeof(RectTransform), typeof(Image));
        panelGo.transform.SetParent(canvasGo.transform, false);
        var panelRt = (RectTransform)panelGo.transform;
        panelRt.anchorMin = new Vector2(0.5f, 0.5f); panelRt.anchorMax = new Vector2(0.5f, 0.5f);
        panelRt.pivot = new Vector2(0.5f, 0.5f);
        panelRt.sizeDelta = new Vector2(520, 560);
        panelRt.anchoredPosition = Vector2.zero;
        panelGo.GetComponent<Image>().color = new Color(0, 0, 0, 0);

        // Mid 子节点（Sliced + FillCenter + PPU×1.4，锚定拉伸、高自由）
        var midGo = new GameObject("Mid", typeof(RectTransform), typeof(Image));
        midGo.transform.SetParent(panelGo.transform, false);
        var midRt = (RectTransform)midGo.transform;
        midRt.anchorMin = new Vector2(0f, 1f); midRt.anchorMax = new Vector2(1f, 1f);
        midRt.pivot = new Vector2(0.5f, 1f);
        midRt.offsetMin = Vector2.zero; midRt.offsetMax = Vector2.zero;
        var midImg = midGo.GetComponent<Image>();
        var midSprite = Resources.Load<Sprite>(ArtDir + "popup_panel_mid");
        if (midSprite == null) Debug.LogError("[GridMapEventChoiceUI] 缺图: popup_panel_mid");
        else
        {
            midImg.sprite = midSprite;
            midImg.type = Image.Type.Sliced;
            midImg.pixelsPerUnitMultiplier = 1.4f;
            midImg.color = Color.white;
        }

        // 标题（顶部徽章底沿约 -100，标题下移到 -145 避开）
        var titleGo = new GameObject("Title", typeof(RectTransform), typeof(Text));
        titleGo.transform.SetParent(panelGo.transform, false);
        var titleRt = (RectTransform)titleGo.transform;
        titleRt.anchorMin = new Vector2(0.5f, 1f); titleRt.anchorMax = new Vector2(0.5f, 1f);
        titleRt.pivot = new Vector2(0.5f, 1f);
        titleRt.sizeDelta = new Vector2(400, 40);
        titleRt.anchoredPosition = new Vector2(0, -145);
        var titleText = titleGo.GetComponent<Text>();
        titleText.text = "战前抉择 · 三选一"; titleText.fontSize = 20; titleText.alignment = TextAnchor.MiddleCenter;
        titleText.font = GameFonts.GetChinese();
        titleText.color = new Color(0.98f, 0.92f, 0.55f, 1f);

        // 三张卡（面板 520 宽，卡片收窄到 155 容得下：3×155+2×15=495）
        float cardW = 155, cardH = 280, gap = 15;
        float totalW = cardW * 3 + gap * 2;
        float startX = -totalW / 2f + cardW / 2f;
        for (int i = 0; i < events.Count && i < 3; i++)
        {
            var def = events[i];
            BuildCard(panelGo.transform, def, i, startX + i * (cardW + gap), cardW, cardH, onPick, canvasGo);
        }

        // 刷新按钮行（广告 + 钻石）
        BuildRefreshRow(panelGo.transform, canvasGo);

        return canvasGo;
    }

    static void BuildRefreshRow(Transform parent, GameObject canvasGo)
    {
        // 刷新行容器
        var rowGo = new GameObject("RefreshRow", typeof(RectTransform));
        rowGo.transform.SetParent(parent, false);
        var rowRt = rowGo.GetComponent<RectTransform>();
        rowRt.anchorMin = new Vector2(0.5f, 0f); rowRt.anchorMax = new Vector2(0.5f, 0f);
        rowRt.pivot = new Vector2(0.5f, 0f);
        rowRt.sizeDelta = new Vector2(500, 44);
        // 【2026-12-06 只留 Mid】底边框视觉高≈114，刷新行上移避开：+12 → +70。
        rowRt.anchoredPosition = new Vector2(0, 70);

        // 看广告刷新
        var adGo = new GameObject("BtnRefreshAd", typeof(RectTransform), typeof(Image), typeof(Button));
        adGo.transform.SetParent(rowGo.transform, false);
        var adRt = adGo.GetComponent<RectTransform>();
        adRt.anchorMin = new Vector2(0f, 0.5f); adRt.anchorMax = new Vector2(0f, 0.5f);
        adRt.pivot = new Vector2(0f, 0.5f);
        adRt.sizeDelta = new Vector2(230, 40);
        adRt.anchoredPosition = new Vector2(0, 0);
        ApplySprite(adGo, "popup_btn_green", "BtnRefreshAd");
        var adLabel = MakeText(adGo.transform, "Label", "看广告刷新", 15, TextAnchor.MiddleCenter);
        adLabel.color = Color.white;
        adLabel.font = GameFonts.GetChinese();
        adGo.GetComponent<Button>().onClick.AddListener(() =>
        {
            RewardedAdBridge.ShowRewarded("grid_event_refresh", ok =>
            {
                if (ok) RefreshCards(canvasGo);
                else UIManager.Instance?.ShowToast("广告未看完，刷新失败");
            });
        });

        // 钻石刷新
        var diaGo = new GameObject("BtnRefreshDia", typeof(RectTransform), typeof(Image), typeof(Button));
        diaGo.transform.SetParent(rowGo.transform, false);
        var diaRt = diaGo.GetComponent<RectTransform>();
        diaRt.anchorMin = new Vector2(1f, 0.5f); diaRt.anchorMax = new Vector2(1f, 0.5f);
        diaRt.pivot = new Vector2(1f, 0.5f);
        diaRt.sizeDelta = new Vector2(230, 40);
        diaRt.anchoredPosition = new Vector2(0, 0);
        ApplySprite(diaGo, "popup_btn_gold", "BtnRefreshDia");
        var diaLabel = MakeText(diaGo.transform, "Label", "钻石 ×" + RefreshDiamondCost + " 刷新", 15, TextAnchor.MiddleCenter);
        diaLabel.color = Color.white;
        diaLabel.font = GameFonts.GetChinese();
        diaGo.GetComponent<Button>().onClick.AddListener(() =>
        {
            if (!ResourceWallet.TrySpendDiamond(RefreshDiamondCost, "战前事件刷新", save: true, notify: false))
            {
                UIManager.Instance?.ShowToast("钻石不足");
                return;
            }
            RefreshCards(canvasGo);
        });
    }

    /// <summary>刷新：销毁旧卡，用新 seed 重新抽 3 张重建。</summary>
    static void RefreshCards(GameObject canvasGo)
    {
        // 销毁旧卡（保留面板/标题/刷新行）
        var panel = canvasGo.transform.Find("Panel");
        if (panel == null) return;
        for (int i = panel.childCount - 1; i >= 0; i--)
        {
            var child = panel.GetChild(i);
            if (child.name.StartsWith("Card_")) Destroy(child.gameObject);
        }

        // 新 seed 重抽
        _seed++;
        var newEvents = GridMapGambleDefs.RollPickAll(3, _seed);
        _currentEvents = newEvents;
        float cardW = 155, cardH = 280, gap = 15;
        float totalW = cardW * 3 + gap * 2;
        float startX = -totalW / 2f + cardW / 2f;
        for (int i = 0; i < newEvents.Count && i < 3; i++)
        {
            var def = newEvents[i];
            BuildCard(panel, def, i, startX + i * (cardW + gap), cardW, cardH, _onPick, canvasGo);
        }
        Debug.Log("[GridMapEventChoiceUI] 刷新三选一，新组合 seed=" + _seed);
    }

    static void BuildCard(Transform parent, GambitDef def, int index, float x, float w, float h,
        Action<GambitDef> onPick, GameObject canvasGo)
    {
        var cardGo = new GameObject("Card_" + def.Id, typeof(RectTransform), typeof(Image), typeof(Button));
        cardGo.transform.SetParent(parent, false);
        var cardRt = (RectTransform)cardGo.transform;
        cardRt.anchorMin = new Vector2(0.5f, 0.5f); cardRt.anchorMax = new Vector2(0.5f, 0.5f);
        cardRt.pivot = new Vector2(0.5f, 0.5f);
        cardRt.sizeDelta = new Vector2(w, h);
        cardRt.anchoredPosition = new Vector2(x, -20);
        var cardImg = cardGo.GetComponent<Image>();
        cardImg.color = new Color(0.15f, 0.12f, 0.2f, 0.9f);
        cardImg.type = Image.Type.Sliced;

        // 卡片边框（用 event_frame 当装饰框）
        var frameImg = cardGo.GetComponent<Image>();
        var frameSprite = Resources.Load<Sprite>(ArtDir + "popup_event_frame");
        if (frameSprite != null) { frameImg.sprite = frameSprite; frameImg.type = Image.Type.Sliced; }

        // 图标
        var iconGo = new GameObject("Icon", typeof(RectTransform), typeof(Image));
        iconGo.transform.SetParent(cardGo.transform, false);
        var iconRt = (RectTransform)iconGo.transform;
        iconRt.anchorMin = new Vector2(0.5f, 1f); iconRt.anchorMax = new Vector2(0.5f, 1f);
        iconRt.pivot = new Vector2(0.5f, 1f);
        iconRt.sizeDelta = new Vector2(64, 64);
        iconRt.anchoredPosition = new Vector2(0, -20);
        var iconImg = iconGo.GetComponent<Image>();
        var sprite = Resources.Load<Sprite>(def.IconPath);
        if (sprite != null) { iconImg.sprite = sprite; iconImg.preserveAspect = true; }

        // 名称
        var nameGo = new GameObject("Name", typeof(RectTransform), typeof(Text));
        nameGo.transform.SetParent(cardGo.transform, false);
        var nameRt = (RectTransform)nameGo.transform;
        nameRt.anchorMin = new Vector2(0.5f, 0.5f); nameRt.anchorMax = new Vector2(0.5f, 0.5f);
        nameRt.pivot = new Vector2(0.5f, 0.5f);
        nameRt.sizeDelta = new Vector2(w - 16, 28);
        nameRt.anchoredPosition = new Vector2(0, 50);
        var nameText = nameGo.GetComponent<Text>();
        nameText.text = def.Name; nameText.fontSize = 18; nameText.alignment = TextAnchor.MiddleCenter;
        nameText.font = GameFonts.GetChinese();
        nameText.color = Color.white;

        // 增益
        var buffGo = new GameObject("Buff", typeof(RectTransform), typeof(Text));
        buffGo.transform.SetParent(cardGo.transform, false);
        var buffRt = (RectTransform)buffGo.transform;
        buffRt.anchorMin = new Vector2(0.5f, 0.5f); buffRt.anchorMax = new Vector2(0.5f, 0.5f);
        buffRt.pivot = new Vector2(0.5f, 0.5f);
        buffRt.sizeDelta = new Vector2(w - 16, 40);
        buffRt.anchoredPosition = new Vector2(0, 15);
        var buffText = buffGo.GetComponent<Text>();
        buffText.text = "+ " + def.BuffText; buffText.fontSize = 13; buffText.alignment = TextAnchor.MiddleCenter;
        buffText.font = GameFonts.GetChinese();
        buffText.color = new Color(0.4f, 0.9f, 0.4f, 1f);

        // 代价
        var costGo = new GameObject("Cost", typeof(RectTransform), typeof(Text));
        costGo.transform.SetParent(cardGo.transform, false);
        var costRt = (RectTransform)costGo.transform;
        costRt.anchorMin = new Vector2(0.5f, 0.5f); costRt.anchorMax = new Vector2(0.5f, 0.5f);
        costRt.pivot = new Vector2(0.5f, 0.5f);
        costRt.sizeDelta = new Vector2(w - 16, 40);
        costRt.anchoredPosition = new Vector2(0, -25);
        var costText = costGo.GetComponent<Text>();
        costText.text = "- " + def.CostText; costText.fontSize = 13; costText.alignment = TextAnchor.MiddleCenter;
        costText.font = GameFonts.GetChinese();
        costText.color = new Color(0.9f, 0.4f, 0.4f, 1f);

        // 整卡可点
        var btn = cardGo.GetComponent<Button>();
        btn.onClick.AddListener(() => { Destroy(canvasGo); onPick?.Invoke(def); });
    }

    static void ApplySprite(GameObject go, string artFile, string nodeName)
    {
        var img = go.GetComponent<Image>();
        if (img == null) return;
        var sprite = Resources.Load<Sprite>(ArtDir + artFile);
        if (sprite == null)
        {
            Debug.LogError("[GridMapEventChoiceUI] 找不到素材 Resources/" + ArtDir + artFile);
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
