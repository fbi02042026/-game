using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 挂机奖励弹窗（2026-12-10 主人新摆 prefab：Resources/Prefabs/UI/挂机奖励Popup.prefab）。
/// <para>单一职责：展示挂机宝箱可领取的确定奖励（图标网格每行 5 个、数量自适应、面板宽高随内容伸缩），</para>
/// <para>点「收取」走 IdleChestSystem.Claim 唯一发放口（内部弹获得 toast），然后关闭弹窗。</para>
/// <para>不改 prefab：CellTemplate 只做模板克隆，布局全部运行时计算。</para>
/// </summary>
public class IdleRewardPopup : MonoBehaviour
{
    const string PrefabPath = "Prefabs/UI/挂机奖励Popup";
    const string PanelNode = "Panel";
    const string CellNode = "CellTemplate";
    const string ConfirmNode = "ConfirmBtn";
    const string TileNode = "Tile";
    const string StripNode = "装饰";
    const string IconNode = "Icon";
    const string LabelNode = "Label";

    // 图标（Resources 路径，取不到即报错，不兜底）
    const string IconGold = "UI/Icons/Common/icon_gold";
    const string IconExp = "UI/Art/Icons/Common/exp";
    const string IconStone = "UI/Icons/Common/icon_talent_stone";
    const string IconDiamond = "UI/Icons/Common/icon_diamond_blue";
    // 【2026-12-13 主人拍板】宝箱装备位改发抽奖币，弹窗要显示币（与顶栏/抽奖面板同图）
    const string IconSlotCoin = "UI/Icons/Common/icon_draft_coin";

    const int Cols = 5;                 // 每行 5 个（主人 12-10 口径）
    const float CellW = 109f;           // CellTemplate 宽（prefab 真值）
    const float CellH = 108f;           // CellTemplate 高
    const float Gap = 8f;               // 格间距
    const float SidePad = 12f;          // 面板左右留白
    const float TileH = 148f;           // 顶部 Tile 美术高
    const float StripH = 22f;           // 装饰文字条高
    const float BtnH = 74f;             // ConfirmBtn 363x123 x scale 0.6
    const float SectionGap = 12f;        // 各区块之间的间距

    RectTransform _panel;
    Transform _cellTemplate;
    Button _confirmBtn;

    /// <summary>实例化弹窗到 parent（页面根），展开根 RT，返回控制器；失败返回 null（已报错）。</summary>
    public static IdleRewardPopup Create(Transform parent)
    {
        var prefab = Resources.Load<GameObject>(PrefabPath);
        if (prefab == null)
        {
            Debug.LogError("[IdleRewardPopup] 找不到 prefab：" + PrefabPath + "（Resources/Prefabs/UI/）");
            return null;
        }

        var go = Instantiate(prefab, parent, false);
        go.name = "IdleRewardPopup";
        var rt = go.transform as RectTransform;
        if (rt == null)
        {
            Debug.LogError("[IdleRewardPopup] prefab 根节点不是 RectTransform，弹窗无效");
            Destroy(go);
            return null;
        }
        // prefab 根 RT 是 scale=0 归一态，运行时展开为铺满 Stretch（项目统一规范）
        rt.localScale = Vector3.one;
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.sizeDelta = Vector2.zero;

        var popup = go.GetComponent<IdleRewardPopup>();
        if (popup == null) popup = go.AddComponent<IdleRewardPopup>();
        popup.Build();
        go.SetActive(false);
        return popup;
    }

    void Build()
    {
        _panel = transform.Find(PanelNode) as RectTransform;
        _cellTemplate = transform.Find(CellNode);
        var confirmTf = transform.Find(ConfirmNode);
        var tileTf = transform.Find(TileNode);
        var stripTf = transform.Find(StripNode);

        if (_panel == null || _cellTemplate == null || confirmTf == null || tileTf == null || stripTf == null)
        {
            Debug.LogError("[IdleRewardPopup] 缺节点：Panel/CellTemplate/ConfirmBtn/Tile/装饰 未找到（不兜底）");
            return;
        }

        _confirmBtn = confirmTf.GetComponent<Button>() ?? confirmTf.gameObject.AddComponent<Button>();
        _confirmBtn.onClick.AddListener(OnConfirm);

        RenderCells();
        gameObject.SetActive(true);
    }

    /// <summary>
    /// 【2026-12-10 主人口径】点开宝箱那一刻，所有挂机所得都要出现：
    /// 固定三件（金币/经验/天赋石）+ 按挂机时间累积的概率项（钻石/装备/徽记）。
    /// </summary>
    void RenderCells()
    {
        var goldIcon = LoadIcon(IconGold);
        var expIcon = LoadIcon(IconExp);
        var stoneIcon = LoadIcon(IconStone);
        if (goldIcon == null || expIcon == null || stoneIcon == null) return;

        // 经验按人头预览（与 IdleChestSystem.GrantExpSplit 同口径：玩家 + 队列1在场佣兵）
        int heads = 1;
        var data = SaveSystem.Instance?.Data;
        if (data != null)
        {
            var queue = SquadPresetSystem.QueueOf(data, 0);
            heads += queue != null ? queue.Count : 0;
        }
        int expEach = IdleChestSystem.PendingExp / heads;

        var items = new System.Collections.Generic.List<RewardItem>
        {
            new RewardItem(goldIcon, "金币 ×" + IdleConfig.ChestGold),
            new RewardItem(expIcon, "经验 ×" + expEach + "/人"),
            new RewardItem(stoneIcon, "天赋石 ×" + IdleConfig.ChestTalentStone),
        };

        // 钻石（挂机时间累积的待领量）
        if (IdleChestSystem.PendingDiamond > 0)
        {
            var diaIcon = LoadIcon(IconDiamond);
            if (diaIcon != null)
                items.Add(new RewardItem(diaIcon, "钻石 ×" + IdleChestSystem.PendingDiamond));
        }

        // 抽奖币（2026-12-13 起：宝箱装备位改发币，弹窗先展示币）
        if (IdleChestSystem.PendingCoins > 0)
        {
            var coinIcon = LoadIcon(IconSlotCoin);
            if (coinIcon != null)
                items.Add(new RewardItem(coinIcon, "抽奖币 ×" + IdleChestSystem.PendingCoins));
        }

        // 装备（待领实例，图标走模板/唯一口径）
        // 2026-12-13：宝箱不再新增装备，循环保留仅为旧档残留能正常展示发放。
        var cfg = ConfigManager.Instance;
        for (int i = 0; i < IdleChestSystem.PendingEquips.Count; i++)
        {
            var inst = IdleChestSystem.PendingEquips[i];
            if (inst == null) continue;
            Sprite sp = cfg != null ? cfg.GetEquipTemplate(inst.templateId)?.icon : null;
            if (sp == null) sp = EquipIcons.Resolve(inst);
            string name = !string.IsNullOrEmpty(inst.equipName) ? inst.equipName : inst.templateId;
            items.Add(new RewardItem(sp, name));
        }

        // 徽记（待领，图标走 MercGrowSprites 唯一口径）
        foreach (var kv in IdleChestSystem.PendingBadges)
        {
            var sp = LoadBadgeIcon(kv.Key);
            if (sp == null) continue;
            string body = kv.Key.StartsWith(MercGrowInventory.BadgePrefix)
                ? kv.Key.Substring(MercGrowInventory.BadgePrefix.Length) : kv.Key;
            string job = body;
            int colon = body.IndexOf(':');
            if (colon > 0) job = body.Substring(0, colon);
            items.Add(new RewardItem(sp, job + "徽记 ×" + kv.Value));
        }

        BuildGrid(items);
    }

    /// <summary>徽记 id（badge:/u804C/u4E1A:/u6863/u4F4D/uFF09/u2192 图标；档位映射 MercRarity。</summary>
    static Sprite LoadBadgeIcon(string badgeId)
    {
        if (string.IsNullOrEmpty(badgeId)) return null;
        string body = badgeId.StartsWith(MercGrowInventory.BadgePrefix) ? badgeId.Substring(MercGrowInventory.BadgePrefix.Length) : badgeId;
        string[] parts = body.Split(':');
        if (parts.Length < 2) return null;
        string tier = parts[1];
        var rarity = tier == "稀有" ? MercRosterDefs.MercRarity.Rare
                   : tier == "传奇" ? MercRosterDefs.MercRarity.Legendary
                   : MercRosterDefs.MercRarity.Common;
        return MercGrowSprites.LoadJobBadge(parts[0], rarity);
    }

    void BuildGrid(System.Collections.Generic.List<RewardItem> items)
    {
        int count = items.Count;
        if (count <= 0) return;

        int rows = Mathf.CeilToInt(count / (float)Cols);
        float contentH = rows * CellH + (rows - 1) * Gap;
        float panelW = Mathf.Max(500f, Cols * CellW + (Cols - 1) * Gap + 2f * SidePad);
        float panelH = TileH + SectionGap + contentH + SectionGap + StripH + SectionGap + BtnH + SectionGap;

        // 面板随内容伸缩（锚点居中，改 sizeDelta 即整体居中放大）
        _panel.sizeDelta = new Vector2(panelW, panelH);

        // 顶部 Tile 贴面板上沿
        var tile = (RectTransform)_panel.Find(TileNode);
        tile.anchoredPosition = new Vector2(0f, panelH * 0.5f - TileH * 0.5f - SectionGap * 0.5f);
        // 装饰条在按钮上方
        var strip = (RectTransform)_panel.Find(StripNode);
        float stripY = tile.anchoredPosition.y - TileH * 0.5f - SectionGap - StripH * 0.5f;
        strip.anchoredPosition = new Vector2(0f, stripY);
        // 收取按钮贴面板下沿
        var btn = (RectTransform)_panel.Find(ConfirmNode);
        btn.anchoredPosition = new Vector2(0f, -panelH * 0.5f + BtnH * 0.5f + SectionGap * 0.5f);

        // 内容区：Tile 之下、装饰条之上，网格垂直居中
        float contentTop = tile.anchoredPosition.y - TileH * 0.5f - SectionGap;
        float contentBottom = stripY + StripH * 0.5f + SectionGap;
        float centerY = (contentTop + contentBottom) * 0.5f;

        // 模板隐藏，克隆格子挂面板
        _cellTemplate.gameObject.SetActive(false);
        for (int i = 0; i < count; i++)
        {
            int col = i % Cols;
            int row = i / Cols;
            var cell = Instantiate(_cellTemplate, _panel, false);
            cell.name = "Cell_" + i;
            cell.localScale = Vector3.one;
            var cellRt = cell as RectTransform;
            cellRt.anchorMin = cellRt.anchorMax = new Vector2(0.5f, 0.5f);
            cellRt.pivot = new Vector2(0.5f, 0.5f);
            cellRt.sizeDelta = new Vector2(CellW, CellH);
            cellRt.anchoredPosition = new Vector2(
                (col - (Cols - 1) * 0.5f) * (CellW + Gap),
                centerY - (row - (rows - 1) * 0.5f) * (CellH + Gap));

            var icon = cell.Find(IconNode);
            if (icon != null)
            {
                var img = icon.GetComponent<Image>();
                if (img != null) img.sprite = items[i].icon;
            }
            var label = cell.Find(LabelNode);
            if (label != null)
            {
                var txt = label.GetComponent<Text>();
                if (txt != null) txt.text = items[i].label;
            }
            cell.gameObject.SetActive(true);
        }
    }

    /// <summary>点「收取」：走 Claim 唯一发放口（内部弹获得 toast），成功即关窗。</summary>
    void OnConfirm()
    {
        var result = IdleChestSystem.Claim();
        if (result == null)
        {
            UIManager.Instance?.ShowToast("宝箱还没满，再等等", true);
            return;
        }
        Close();
    }

    /// <summary>关闭并销毁（按钮再次点击也走这里）。</summary>
    public void Close()
    {
        gameObject.SetActive(false);
        Destroy(gameObject);
    }

    static Sprite LoadIcon(string path)
    {
        var sp = Resources.Load<Sprite>(path);
        if (sp == null)
            Debug.LogError("[IdleRewardPopup] 图标取不到：" + path + "（Resources/ 下）");
        return sp;
    }

    class RewardItem
    {
        public Sprite icon;
        public string label;
        public RewardItem(Sprite icon, string label) { this.icon = icon; this.label = label; }
    }
}
