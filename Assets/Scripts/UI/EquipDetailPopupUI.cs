using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 点装备槽弹出的「单件属性详情框」（T4）。
///
/// <para>视觉对齐 <see cref="EquipReplaceConfirmUI"/> 的 Column 卡片口径（图标 + 名称 + 稀有度框 + 属性一条一行），
/// 同源复用 <see cref="EquipIcons"/> / <see cref="EquipUiText"/> / <see cref="EquipRarityFrame"/> /
/// <see cref="DraftPool.FormatEquipDescLines"/>，不另起一套。</para>
///
/// <para>🔴 与替换弹窗不同：本框<b>带全屏 Dim（raycastTarget=1）</b>，点击 Dim 任意处关闭（满足「点任意地方关闭」）；
/// 且<b>不含</b>换/不换按钮、不含战力行、不含「新」角标（单件纯展示）。</para>
///
/// <para>Canvas 走 <see cref="UICanvasSetup.ApplyPopup"/>（摄像机模式 + 模态），层级高于角色页装备栏
/// （<see cref="GameConfig.UiSort.TownConfirm"/>）。运行时建树，不碰预制体。</para>
/// </summary>
public class EquipDetailPopupUI : MonoBehaviour
{
    static EquipDetailPopupUI _inst;

    GameObject _root;
    Button _dimBtn;
    Image _iconbg;
    Image _icon;
    Text _name;
    Text _info;
    Text _desc;
    RectTransform _frameRt;
    RectTransform _cardRt;
    Image _setDivider;
    Text _setTitle;
    Text _setDesc;

    public static void Show(EquipInstance eq)
    {
        var ui = Ensure();
        if (ui == null || eq == null) return;
        ui.Fill(eq);
    }

    static EquipDetailPopupUI Ensure()
    {
        if (_inst != null) return _inst;

        var go = new GameObject("EquipDetailPopupUI", typeof(RectTransform));
        DontDestroyOnLoad(go);
        var canvas = go.AddComponent<Canvas>();
        UICanvasSetup.ApplyPopup(canvas, GameConfig.UiSort.TownConfirm);
        var ui = go.AddComponent<EquipDetailPopupUI>();
        ui.Build();
        _inst = ui;
        return ui;
    }

    void Build()
    {
        // 大框美术（2026-12-04 主人拍板「用现成资源做美术框」）：从撤离弹窗面板现拉 9-slice，不猜 guid。
        // 与 PetUIPrefabBuilder / ArenaPopupPrefabBuilder 同一口径。拉不到报 LogError，退化为纯色（不兜底造图）。
        Sprite panelSprite = null;
        var evac = Resources.Load<GameObject>("Prefabs/Battle/EvacuateConfirmPopup");
        if (evac != null)
        {
            var pt = UiFind.Deep(evac.transform, "Panel");
            if (pt != null) { var img = pt.GetComponent<Image>(); if (img != null) panelSprite = img.sprite; }
        }
        if (panelSprite == null) Debug.LogError("[EquipDetailPopup] 没拉到撤离弹窗面板图，大框退化为纯色（检查 Prefabs/Battle/EvacuateConfirmPopup 的 Panel 节点）");

        _root = new GameObject("Root", typeof(RectTransform));
        _root.transform.SetParent(transform, false);
        Stretch(_root.GetComponent<RectTransform>());

        // 全屏遮罩（点任意处关闭）
        var dim = UiFactory.NewImage(_root.transform, "Dim", new Color(0f, 0f, 0f, 0.7f));
        Stretch(dim.rectTransform);
        dim.raycastTarget = true;
        _dimBtn = dim.gameObject.AddComponent<Button>();
        _dimBtn.targetGraphic = dim;
        _dimBtn.onClick.AddListener(Hide);

        // 大框（2026-12-04 由纯色金框换成撤离弹窗同款 9-slice 美术面板；尺寸/位置一字未动）
        var frame = UiFactory.NewImage(_root.transform, "Frame", Color.white);
        if (panelSprite != null) { frame.sprite = panelSprite; frame.type = Image.Type.Sliced; }
        var frt = frame.rectTransform;
        frt.anchorMin = frt.anchorMax = new Vector2(0.5f, 0.5f);
        frt.sizeDelta = new Vector2(368f, 488f);
        frame.raycastTarget = false;
        _frameRt = frt;

        // 内容层（透明容器：美术大框直接透出，与 Arena/Pet 弹窗「单层美术面板放内容」同口径；
        // 纯色深卡会盖住美术只露 4px 边，故去掉底色。不挡射线 → 点卡片也透到 Dim 关闭）
        var card = UiFactory.NewImage(_root.transform, "Card", Color.clear);
        var crt = card.rectTransform;
        crt.anchorMin = crt.anchorMax = new Vector2(0.5f, 0.5f);
        crt.sizeDelta = new Vector2(360f, 480f);
        card.raycastTarget = false;
        _cardRt = crt;

        // 稀有度框（图标底）
        _iconbg = UiFactory.NewImage(crt, "Iconbg", Color.white);
        var ibRt = _iconbg.rectTransform;
        ibRt.anchorMin = ibRt.anchorMax = new Vector2(0.5f, 1f);
        ibRt.pivot = new Vector2(0.5f, 1f);
        ibRt.sizeDelta = new Vector2(150f, 150f);
        ibRt.anchoredPosition = new Vector2(0f, -50f);
        _iconbg.preserveAspect = true;
        _iconbg.raycastTarget = false;

        // 图标
        _icon = new GameObject("Icon", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image)).GetComponent<Image>();
        _icon.transform.SetParent(_iconbg.transform, false);
        var iRt = _icon.rectTransform;
        iRt.anchorMin = iRt.anchorMax = iRt.pivot = new Vector2(0.5f, 0.5f);
        iRt.sizeDelta = new Vector2(120f, 120f);
        _icon.preserveAspect = true;
        _icon.raycastTarget = false;

        // 名称（稀有度上色）
        _name = UiFactory.NewText(crt, "Name", "", 26, TextAnchor.MiddleCenter);
        var nRt = _name.rectTransform;
        nRt.anchorMin = nRt.anchorMax = new Vector2(0.5f, 1f);
        nRt.pivot = new Vector2(0.5f, 1f);
        nRt.sizeDelta = new Vector2(330f, 40f);
        nRt.anchoredPosition = new Vector2(0f, -8f);
        _name.raycastTarget = false;

        // 稀有度 / 星级
        _info = UiFactory.NewText(crt, "Info", "", 22, TextAnchor.MiddleCenter);
        var i2Rt = _info.rectTransform;
        i2Rt.anchorMin = i2Rt.anchorMax = new Vector2(0.5f, 1f);
        i2Rt.pivot = new Vector2(0.5f, 1f);
        i2Rt.sizeDelta = new Vector2(330f, 30f);
        i2Rt.anchoredPosition = new Vector2(0f, -204f);
        _info.raycastTarget = false;

        // 属性（一条一行）—— 顶部锚点统一定位，卡片拉高后不跟着底部漂
        _desc = UiFactory.NewText(crt, "Desc", "", 24, TextAnchor.UpperCenter);
        var dRt = _desc.rectTransform;
        dRt.anchorMin = dRt.anchorMax = new Vector2(0.5f, 1f);
        dRt.pivot = new Vector2(0.5f, 1f);
        dRt.sizeDelta = new Vector2(320f, 160f);
        dRt.anchoredPosition = new Vector2(0f, -300f);
        _desc.raycastTarget = false;

        // ── 套装区（2026-12-04 主人拍板「补上套装属性、已有几件」）────────────────────────
        // 只在本件属于某套装时显示；卡片/外框纵向拉高 132px 容纳，普通装备维持原尺寸。
        // 文案与件数全部读 EquipSetBonus 的单一出口，UI 不重复判定。
        // 属性区占 -300~-460；套装三行接在 -470 之后，卡片拉高到 612（原 480 +132）
        const float setTop = -472f;

        _setDivider = UiFactory.NewImage(crt, "SetDivider", new Color(0.42f, 0.42f, 0.48f, 1f));
        var dvRt = _setDivider.rectTransform;
        dvRt.anchorMin = dvRt.anchorMax = new Vector2(0.5f, 1f);
        dvRt.pivot = new Vector2(0.5f, 1f);
        dvRt.sizeDelta = new Vector2(300f, 2f);
        dvRt.anchoredPosition = new Vector2(0f, setTop);
        _setDivider.raycastTarget = false;

        _setTitle = UiFactory.NewText(crt, "SetTitle", "", 22, TextAnchor.MiddleLeft);
        var stRt = _setTitle.rectTransform;
        stRt.anchorMin = stRt.anchorMax = new Vector2(0.5f, 1f);
        stRt.pivot = new Vector2(0.5f, 1f);
        stRt.sizeDelta = new Vector2(320f, 30f);
        stRt.anchoredPosition = new Vector2(0f, setTop - 18f);
        _setTitle.raycastTarget = false;

        _setDesc = UiFactory.NewText(crt, "SetDesc", "", 20, TextAnchor.UpperLeft);
        var ssRt = _setDesc.rectTransform;
        ssRt.anchorMin = ssRt.anchorMax = new Vector2(0.5f, 1f);
        ssRt.pivot = new Vector2(0.5f, 1f);
        ssRt.sizeDelta = new Vector2(320f, 70f);
        ssRt.anchoredPosition = new Vector2(0f, setTop - 52f);
        _setDesc.raycastTarget = false;

        gameObject.SetActive(false);
    }

    void Fill(EquipInstance eq)
    {
        // 图标 / 框体
        var sp = EquipIcons.Resolve(eq);
        _icon.sprite = sp;
        _icon.enabled = sp != null;
        _iconbg.sprite = EquipRarityFrame.SpriteOf(eq.rarity);
        _iconbg.enabled = true;

        // 名称 + 稀有度上色
        _name.text = EquipUiText.EquipTitle(eq);
        EquipUiText.ApplyRarityColor(_name, eq.rarity);

        // 稀有度（2026-11-23 主人拍板「武器装备不要出现星级」：删 ★N，只留稀有度；强化 >0 才显示 +N）
        _info.text = eq.enhanceLevel > 0
            ? $"{EquipUiText.RarityName(eq.rarity)}　+{eq.enhanceLevel}"
            : EquipUiText.RarityName(eq.rarity);
        EquipUiText.ApplyRarityColor(_info, eq.rarity);

        // 属性一条一行（与替换弹窗同源）
        var lines = DraftPool.FormatEquipDescLines(eq);
        _desc.text = lines.Count > 0 ? string.Join("\n", lines.ToArray()) : "（无附加属性）";

        // 套装区（2026-12-04 主人点名「套装属性没写、已有几件没写」）：
        // 只在本件属于某套装时显示；文案/件数全部读 EquipSetBonus 单一出口，UI 不重复判定。
        string setName = EquipSetBonus.OwnerSetName(eq);
        bool isSet = !string.IsNullOrEmpty(setName);
        _setDivider.gameObject.SetActive(isSet);
        _setTitle.gameObject.SetActive(isSet);
        _setDesc.gameObject.SetActive(isSet);
        if (isSet)
        {
            int owned = EquipSetBonus.OwnedPieces(setName);
            int need = EquipSetBonus.RequiredPieces(setName);
            _setTitle.text = $"【套装】{setName}　{owned}/{need}";
            _setTitle.color = new Color(0.95f, 0.78f, 0.36f, 1f);
            _setDesc.text = EquipSetBonus.Describe();
            _setDesc.color = new Color(0.86f, 0.88f, 0.94f, 1f);

            // 卡片纵向拉高容纳套装区；普通装备维持原尺寸
            _cardRt.sizeDelta = new Vector2(360f, 612f);
            _frameRt.sizeDelta = new Vector2(368f, 620f);
        }
        else
        {
            _cardRt.sizeDelta = new Vector2(360f, 480f);
            _frameRt.sizeDelta = new Vector2(368f, 488f);
        }

        gameObject.SetActive(true);
        transform.SetAsLastSibling();
        GameFonts.ApplyToHierarchy(transform);
    }

    void Hide()
    {
        if (this == null) return;
        if (_root != null) _root.SetActive(false);
        gameObject.SetActive(false);
    }

    static void Stretch(RectTransform rt)
    {
        if (rt == null) return;
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;
    }
}
