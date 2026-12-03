using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 格子地图页专属 HUD（2026-12-02 主人要求）：顶条玩家头像 + 左侧任务条 + 体力值。
/// <para>· 不复用 QuestHudBar（它是单例、自带 Canvas sort 260，会跟主界面打架、被地图模态盖住）；</para>
/// <para>· 只读 QuestBarData.Build() 快照与 StaminaSystem.Current/Max，纯显示不改存档；</para>
/// <para>· 挂在 GridMapUI 的 transform 下（不是 _content），拖拽地图时 HUD 不动。</para>
/// </summary>
public class GridMapHud : MonoBehaviour
{
    const float AvatarBox = 96f;      // 头像框边长（沿用头像节点 192×180 的量级，缩小到顶条）
    const float TopInset = 12f;
    const float LeftInset = 16f;
    const float BarW = 300f;
    const float BarH = 40f;
    const float RefreshInterval = 0.5f;

    Text _stamina;
    Text _quest;
    float _nextRefresh;

    public static GridMapHud Create(Transform parent)
    {
        var go = new GameObject("GridMapHud", typeof(RectTransform));
        go.transform.SetParent(parent, false);
        var h = go.AddComponent<GridMapHud>();
        var root = go.GetComponent<RectTransform>();
        root.anchorMin = root.anchorMax = new Vector2(0.5f, 0.5f);
        root.pivot = new Vector2(0.5f, 0.5f);
        root.sizeDelta = Vector2.zero;
        root.anchoredPosition = Vector2.zero;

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

        // 体力：头像右侧
        h._stamina = MakeText(go.transform, "Stamina", new Vector2(0f, 1f), new Vector2(0f, 1f),
            new Vector2(LeftInset + AvatarBox + 12f, -TopInset - 8f), new Vector2(200f, 36f), 22,
            new Color(1f, 0.92f, 0.7f));

        // 左侧任务条：头像下方，只显示当前主线名（不重建整套任务栏）
        h._quest = MakeText(go.transform, "QuestLine", new Vector2(0f, 1f), new Vector2(0f, 1f),
            new Vector2(LeftInset, -TopInset - AvatarBox - 8f), new Vector2(BarW, 60f), 19,
            new Color(0.98f, 0.96f, 0.88f));

        go.SetActive(false);
        return h;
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
        t.font = Resources.GetBuiltinResource<Font>("Arial.ttf");
        t.fontSize = fontSize;
        t.color = color;
        t.alignment = TextAnchor.UpperLeft;
        t.horizontalOverflow = HorizontalWrapMode.Wrap;
        t.verticalOverflow = VerticalWrapMode.Truncate;
        t.raycastTarget = false;
        return t;
    }

    public void Show() { gameObject.SetActive(true); Refresh(); }
    public void Hide() { gameObject.SetActive(false); }

    void Update()
    {
        if (!gameObject.activeSelf) return;
        if (Time.unscaledTime < _nextRefresh) return;
        _nextRefresh = Time.unscaledTime + RefreshInterval;
        Refresh();
    }

    void Refresh()
    {
        int cur = StaminaSystem.Current;
        int max = StaminaSystem.Max;
        if (_stamina != null) _stamina.text = "体力 " + cur + " / " + max;

        if (_quest != null)
        {
            var snap = QuestBarData.Build();
            var main = snap.main;
            _quest.text = main != null && main.def.id != null ? "主线 · " + main.Desc : "主线 · 本章已完成";
        }
    }
}
