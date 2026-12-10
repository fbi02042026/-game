using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 资源条探索币格（2026-12-10 主人拍板「探索地图上只有钻石和探索币两个资源条」）。
/// 单一职责：运行时从金币列克隆出同款一格，换探索币图标 + 绑 ResourceWallet.Mileage 真源。
/// 不改 prefab / 不动美术排版；克隆只为复用主人摆的样式，位置沿用金币→钻石的 prefab 间距。
/// 只在 <see cref="ResourceStrip.Mode.DiamondMileage"/>（格子地图）显示。
/// 图标取不到按项目口径 LogError，不兜底。
/// 注意：icon_mileage 目前同时被「里程点数」（CommonIconSprites.Mileage）使用，
/// 两处共用同一张图；要区分就把其中一处换成同目录的 icon_mileage1。
/// </summary>
public static class MileageStripColumn
{
    const string PanelName = "探索币Panel";
    const string CoinIconName = "CoinIcon";
    const string TextOldName = "GoldText";
    const string TextNewName = "探索币Text";
    const string IconName = "icon_mileage";

    /// <summary>条内列根（与金币/钻石同属 ResourceStrip 根）。</summary>
    public static Transform Column { get; private set; }
    /// <summary>主人 prefab 基线推算的 home 位：金币左一格，供 ResourceStrip.ApplyRightAlign 贴右缘。</summary>
    public static Vector2 HomePos { get; private set; }
    /// <summary>可视底框偏移（克隆金币列，与金币同值）。</summary>
    public static float BgOffsetX { get; private set; }

    /// <summary>只刷这一格数字：真源 ResourceWallet.Mileage，变了才写，与 Host 同口径。</summary>
    class Poller : MonoBehaviour
    {
        public Text text;
        long _last = -1;

        void Update()
        {
            var data = SaveSystem.Instance?.Data;
            if (data == null) return;
            long v = ResourceWallet.Get(data, ResourceWallet.ResourceType.Mileage);
            if (v == _last) return;
            _last = v;
            if (text != null) text.text = GuildHallUI.FormatResource(v);
        }
    }

    public static void Build(Transform root, RectTransform goldTemplate, Vector2 goldHomePos, float goldBgOffsetX, float columnSpacing)
    {
        if (Column != null && Column.parent != root) Column = null;
        if (Column != null) return;
        if (root == null || goldTemplate == null)
        {
            Debug.LogError("[MileageStripColumn] 金币列/条根缺失 —— 探索币格不创建");
            return;
        }

        var go = Object.Instantiate(goldTemplate.gameObject, root, false);
        go.name = PanelName;
        var plus = FindDeep(go.transform, "PlusButton");
        if (plus != null) Object.Destroy(plus.gameObject);

        var textTf = FindDeep(go.transform, TextOldName);
        if (textTf == null)
        {
            Debug.LogError("[MileageStripColumn] 克隆的金币列缺 " + TextOldName + " —— 探索币格不创建");
            Object.Destroy(go);
            return;
        }
        textTf.name = TextNewName;
        var text = textTf.GetComponent<Text>();
        if (text == null)
        {
            Debug.LogError("[MileageStripColumn] " + TextNewName + " 没有 Text 组件 —— 探索币格不创建");
            Object.Destroy(go);
            return;
        }
        text.text = "0";

        var iconTf = FindDeep(go.transform, CoinIconName);
        var icon = iconTf != null ? iconTf.GetComponent<Image>() : null;
        var sp = CommonIconSprites.Load(IconName);
        if (sp == null)
            Debug.LogError("[MileageStripColumn] 探索币图标取不到：" + IconName + "（图标隐藏，不兜底）");
        else if (icon == null)
            Debug.LogError("[MileageStripColumn] 克隆的金币列缺 " + CoinIconName + " —— 图标不显示（不兜底）");
        else
            icon.sprite = sp;

        go.AddComponent<Poller>().text = text;
        Column = go.transform;
        HomePos = new Vector2(goldHomePos.x - columnSpacing, goldHomePos.y);
        BgOffsetX = goldBgOffsetX;
        go.SetActive(false);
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
