using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 格子地图左下角事件图标图例（2026-12-04 主人要求）：问号按钮 + 弹出半透面板。
/// <para>· 图标复用 Art/UI/Common/问题.png（运行时 Resources 加载）；</para>
/// <para>· 面板运行时生成，不新增美术文件；列出四类事件图标含义。</para>
/// </summary>
public class GridMapLegendBtn : MonoBehaviour
{
    const float BtnSize = 48f;
    const float LeftInset = 16f;
    const float BottomInset = 16f;
    const float PanelW = 280f;
    const float PanelH = 360f;
    const float PanelAlpha = 0.85f;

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
        bImg.sprite = Resources.Load<Sprite>("UI/Art/Common/提示");
        bImg.color = new Color(1f, 0.96f, 0.85f);
        bImg.raycastTarget = true;
        bImg.preserveAspect = true;

        _btn = _btnGo.AddComponent<Button>();
        _btn.onClick.AddListener(TogglePanel);

        // 面板（默认收起）
        _panel = new GameObject("LegendPanel", typeof(RectTransform), typeof(Image));
        _panel.transform.SetParent(transform, false);
        var prt = (RectTransform)_panel.transform;
        prt.anchorMin = prt.anchorMax = new Vector2(0f, 0f);
        prt.pivot = new Vector2(0f, 0f);
        prt.anchoredPosition = new Vector2(LeftInset + BtnSize + 8f, BottomInset);
        prt.sizeDelta = new Vector2(PanelW, PanelH);
        var pImg = _panel.GetComponent<Image>();
        pImg.color = new Color(0.05f, 0.05f, 0.08f, PanelAlpha);
        pImg.raycastTarget = true;

        BuildPanelContent();
        // 【2026-12-04 主人拍板「左下角那个标识不要默认打开」】
        // 面板默认收起，只有点问号才展开（Hide 里也走同一出口）。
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

        float startY = PanelH - 40f;
        float rowH = 60f;
        for (int i = 0; i < entries.Length; i++)
        {
            var row = new GameObject("Row" + i, typeof(RectTransform), typeof(Text));
            row.transform.SetParent(_panel.transform, false);
            var rrt = (RectTransform)row.transform;
            rrt.anchorMin = rrt.anchorMax = new Vector2(0f, 1f);
            rrt.pivot = new Vector2(0f, 1f);
            rrt.anchoredPosition = new Vector2(16f, -(i * rowH + 40f));
            rrt.sizeDelta = new Vector2(PanelW - 32f, 40f);
            var t = row.GetComponent<Text>();
            t.font = GameFonts.GetChinese();
            t.fontSize = 18;
            t.alignment = TextAnchor.MiddleLeft;
            t.color = new Color(0.98f, 0.96f, 0.88f);
            t.text = entries[i];
            t.raycastTarget = false;
        }

        // 关闭提示
        var hint = new GameObject("Hint", typeof(RectTransform), typeof(Text));
        hint.transform.SetParent(_panel.transform, false);
        var hrt = (RectTransform)hint.transform;
        hrt.anchorMin = hrt.anchorMax = new Vector2(0f, 0f);
        hrt.pivot = new Vector2(0.5f, 0f);
        hrt.anchoredPosition = new Vector2(PanelW * 0.5f, 12f);
        hrt.sizeDelta = new Vector2(PanelW - 32f, 24f);
        var ht = hint.GetComponent<Text>();
        ht.font = GameFonts.GetChinese();
        ht.fontSize = 14;
        ht.alignment = TextAnchor.MiddleCenter;
        ht.color = new Color(0.7f, 0.7f, 0.75f);
        ht.text = "再次点击问号关闭";
        ht.raycastTarget = false;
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
