using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 挂机抽奖入口 UI（2026-12-09 任务4）：纯代码生成，不改 prefab。
/// <para>显示抽奖币余额、两档保底剩余次数、概率公示（直接读 SlotMachineDefs.IdleDrawOddsText）；</para>
/// <para>【2026-12-09 主人拍板】挂机层数「第 N 层」已移除展示（层数仍驱动怪池取参，只是不显示）；</para>
/// <para>点击走 IdleDrawSystem.Draw() 单一出口，结果用 GlobalToastUI 反馈。</para>
/// </summary>
public class IdleDrawUI : MonoBehaviour
{
    const float RefreshInterval = 0.2f;
    const float PanelW = 300f;
    const float PanelH = 246f;

    Canvas _canvas;
    RectTransform _canvasRect;
    Text _layerText;
    Text _coinText;
    Text _pityText;
    Text _oddsText;
    Button _drawBtn;
    Text _drawLabel;
    float _timer;

    /// <summary>代码生成抽奖面板到 host（运行时挂载，不落 prefab）。</summary>
    public static IdleDrawUI Create(Transform host)
    {
        var go = new GameObject("IdleDrawUI", typeof(RectTransform));
        go.transform.SetParent(host, false);
        var ui = go.AddComponent<IdleDrawUI>();
        ui.Build();
        return ui;
    }

    void Awake()
    {
        Build();
    }

    void Build()
    {
        if (_canvas != null) return;
        var canvasGo = new GameObject("IdleDrawCanvas", typeof(RectTransform), typeof(Canvas));
        canvasGo.transform.SetParent(transform, false);
        _canvas = canvasGo.GetComponent<Canvas>();

        // 透明底防止瘦屏自动垫黑底（2026-12-09 任务4）
        var bg = new GameObject("Backdrop", typeof(RectTransform), typeof(Image));
        bg.transform.SetParent(canvasGo.transform, false);
        var bgRt = bg.GetComponent<RectTransform>();
        bgRt.anchorMin = Vector2.zero;
        bgRt.anchorMax = Vector2.one;
        bgRt.offsetMin = Vector2.zero;
        bgRt.offsetMax = Vector2.zero;
        var bgImg = bg.GetComponent<Image>();
        bgImg.color = new Color(0f, 0f, 0f, 0f);
        bgImg.raycastTarget = false;

        UICanvasSetup.ApplyPopup(_canvas, GameConfig.UiSort.TownPopup);
        _canvasRect = _canvas.transform as RectTransform;

        var panel = new GameObject("Panel", typeof(RectTransform), typeof(Image));
        panel.transform.SetParent(canvasGo.transform, false);
        var prt = panel.GetComponent<RectTransform>();
        prt.anchorMin = prt.anchorMax = new Vector2(1f, 0.5f);
        prt.pivot = new Vector2(1f, 0.5f);
        prt.anchoredPosition = new Vector2(-18f, 90f);
        prt.sizeDelta = new Vector2(PanelW, PanelH);
        var panelImg = panel.GetComponent<Image>();
        panelImg.color = new Color(0.12f, 0.10f, 0.07f, 0.92f);
        panelImg.raycastTarget = true;

        // 【2026-12-09 主人「那个23层是什么玩意 为什么要显示」】移除挂机页的「第 N 层」展示。
        // 层数轴本身仍驱动怪物池取参，只是不再给玩家看；关卡展示改由 IdlePageButtonBinder 的全局关号承担。
        _layerText = MakeText(panel.transform, "Layer", new Vector2(0f, 1f), new Vector2(1f, 1f),
            new Vector2(10f, -32f), new Vector2(-10f, -12f), 18, TextAnchor.MiddleLeft);
        _layerText.gameObject.SetActive(false);
        _coinText = MakeText(panel.transform, "Coin", new Vector2(0f, 1f), new Vector2(1f, 1f),
            new Vector2(10f, -58f), new Vector2(-10f, -30f), 20, TextAnchor.MiddleLeft);
        _pityText = MakeText(panel.transform, "Pity", new Vector2(0f, 1f), new Vector2(1f, 1f),
            new Vector2(10f, -90f), new Vector2(-10f, -60f), 16, TextAnchor.MiddleLeft);
        _oddsText = MakeText(panel.transform, "Odds", new Vector2(0f, 1f), new Vector2(1f, 1f),
            new Vector2(10f, -172f), new Vector2(-10f, -92f), 14, TextAnchor.UpperLeft);
        _oddsText.horizontalOverflow = HorizontalWrapMode.Wrap;
        _oddsText.verticalOverflow = VerticalWrapMode.Overflow;
        _oddsText.text = SlotMachineDefs.IdleDrawOddsText;

        var btnGo = new GameObject("DrawButton", typeof(RectTransform), typeof(Image), typeof(Button));
        btnGo.transform.SetParent(panel.transform, false);
        var btnRt = btnGo.GetComponent<RectTransform>();
        btnRt.anchorMin = new Vector2(0f, 0f);
        btnRt.anchorMax = new Vector2(1f, 0f);
        btnRt.pivot = new Vector2(0.5f, 0f);
        btnRt.anchoredPosition = new Vector2(0f, 10f);
        btnRt.sizeDelta = new Vector2(-20f, 42f);
        var btnImg = btnGo.GetComponent<Image>();
        btnImg.color = new Color(0.55f, 0.36f, 0.12f, 1f);
        _drawBtn = btnGo.GetComponent<Button>();
        _drawBtn.onClick.AddListener(OnDrawClicked);
        _drawLabel = MakeText(btnGo.transform, "Label", Vector2.zero, Vector2.one,
            Vector2.zero, Vector2.zero, 18, TextAnchor.MiddleCenter);
        _drawLabel.text = "挂机抽奖 -" + IdleDrawSystem.DrawCost;
        _timer = 0f;
        Refresh();
    }

    static Text MakeText(Transform parent, string name, Vector2 min, Vector2 max, Vector2 offsetMin, Vector2 offsetMax, int size, TextAnchor align)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Text));
        go.transform.SetParent(parent, false);
        var rt = go.GetComponent<RectTransform>();
        rt.anchorMin = min;
        rt.anchorMax = max;
        rt.offsetMin = offsetMin;
        rt.offsetMax = offsetMax;
        var t = go.GetComponent<Text>();
        t.font = GameFonts.GetChinese();
        t.fontSize = size;
        t.color = new Color(1f, 0.92f, 0.72f, 1f);
        t.alignment = align;
        t.raycastTarget = false;
        return t;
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
        if (_coinText == null || _pityText == null) return;
        // 【2026-12-09 任务5】「第 N 层」：层数只驱动展示，不喂主线进度
        if (_layerText != null)
            _layerText.text = "第 " + IdleLayerDefs.LayerOf(IdleBattleSimulator.TotalKills) + " 层";
        var data = SaveSystem.Instance?.Data;
        long coins = data == null ? 0 : ResourceWallet.Get(data, ResourceWallet.ResourceType.SlotCoin);
        _coinText.text = "抽奖币：" + coins;
        _pityText.text = "再抽 " + IdleDrawSystem.GoodRemaining + " 次必出「好」　再抽 "
                       + IdleDrawSystem.BetterRemaining + " 次必出「更好」";
        if (_drawBtn != null) _drawBtn.interactable = coins >= IdleDrawSystem.DrawCost;
        if (_oddsText != null) _oddsText.text = SlotMachineDefs.IdleDrawOddsText;
    }

    void OnDrawClicked()
    {
        var result = IdleDrawSystem.Draw();
        GlobalToastUI.Show(result.message, true);
        Refresh();
    }
}
