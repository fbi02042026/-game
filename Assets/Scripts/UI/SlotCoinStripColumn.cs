using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 资源条抽奖币格（2026-12-10 主人拍板「冒险页顶条要 钻石/金币/体力/抽奖币」）。
/// 单一职责：运行时从金币列克隆出同款一格，换抽奖币图标 + 绑 ResourceWallet.SlotCoin 真源。
/// 🔴 不改 prefab / 不动美术排版；克隆仅为复用主人摆的样式，位置沿用金币→钻石的 prefab 间距。
/// 抽奖币格只在 ResourceStrip.Mode.Adventure 显示，格子地图自带的抽奖币计数不受影响。
/// 图标取不到按项目口径 LogError，不兜底。
/// </summary>
public static class SlotCoinStripColumn
{
    const string PanelName = "抽奖币Panel";
    const string CoinIconName = "CoinIcon";
    const string TextOldName = "GoldText";
    const string TextNewName = "抽奖币Text";
    const string IconName = "icon_draft_coin";

    /// <summary>条内列根（与金币/钻石同属 ResourceStrip 根）。</summary>
    public static Transform Column { get; private set; }
    /// <summary>主人 prefab 基线推算的 home 位：金币左一格，供 ResourceStrip.ApplyRightAlign 贴右缘。</summary>
    public static Vector2 HomePos { get; private set; }
    /// <summary>可视底框偏移（克隆金币列，与金币同值）。</summary>
    public static float BgOffsetX { get; private set; }

    /// <summary>只刷这一格数字：真源 ResourceWallet.SlotCoin，变了才写，与 Host 同口径。</summary>
    class Poller : MonoBehaviour
    {
        public Text text;
        long _last = -1;

        void Update()
        {
            var data = SaveSystem.Instance?.Data;
            if (data == null) return;
            long v = ResourceWallet.Get(data, ResourceWallet.ResourceType.SlotCoin);
            if (v == _last) return;
            _last = v;
            if (text != null) text.text = GuildHallUI.FormatResource(v);
        }
    }

    public static void Build(Transform root, RectTransform goldTemplate, Vector2 homePos, float bgOffsetX)
    {
        // 场景重建后旧根连同列一起销毁（Unity 假 null）→ 重新建，绝不在旧列上缝补
        if (Column != null && Column.parent != root) Column = null;
        if (Column != null) return;
        if (root == null || goldTemplate == null)
        {
            Debug.LogError("[SlotCoinStripColumn] 金币列/条根缺失 —— 抽奖币格不创建");
            return;
        }

        var go = Object.Instantiate(goldTemplate.gameObject, root, false);
        go.name = PanelName;
        // 金币列的加号是每日补给入口，抽奖币没有这个玩法，直接去掉（不动 prefab）
        var plus = FindDeep(go.transform, "PlusButton");
        if (plus != null) Object.Destroy(plus.gameObject);

        var textTf = FindDeep(go.transform, TextOldName);
        if (textTf == null)
        {
            Debug.LogError("[SlotCoinStripColumn] 克隆的金币列缺 " + TextOldName + " —— 抽奖币格不创建");
            Object.Destroy(go);
            return;
        }
        textTf.name = TextNewName;
        var text = textTf.GetComponent<Text>();
        if (text == null)
        {
            Debug.LogError("[SlotCoinStripColumn] " + TextNewName + " 没有 Text 组件 —— 抽奖币格不创建");
            Object.Destroy(go);
            return;
        }
        text.text = "0";

        var icon = FindDeep(go.transform, CoinIconName) != null
            ? FindDeep(go.transform, CoinIconName).GetComponent<Image>() : null;
        var sp = CommonIconSprites.Load(IconName);
        if (sp == null)
            Debug.LogError("[SlotCoinStripColumn] 抽奖币图标取不到：" + IconName + "（图标隐藏，不兜底）");
        else if (icon == null)
            Debug.LogError("[SlotCoinStripColumn] 克隆的金币列缺 " + CoinIconName + " —— 图标不显示（不兜底）");
        else
            icon.sprite = sp;

        go.AddComponent<Poller>().text = text;
        Column = go.transform;
        // 【2026-12-10 主人拍板「抽奖币替换到天赋石那个位置」】直接占天赋石 prefab 原位，不再按金币间距推算。
        HomePos = homePos;
        BgOffsetX = bgOffsetX;
        go.SetActive(false);   // 由 SetMode 决定显隐，默认不露头
    }

    public static void SetVisible(bool visible)
    {
        if (Column == null) return;
        if (Column.gameObject.activeSelf != visible) Column.gameObject.SetActive(visible);
    }

    static Transform FindDeep(Transform parent, string name)
    {
        if (parent == null || string.IsNullOrEmpty(name)) return null;
        if (parent.name == name) return parent;
        for (int i = 0; i < parent.childCount; i++)
        {
            var hit = FindDeep(parent.GetChild(i), name);
            if (hit != null) return hit;
        }
        return null;
    }
}
