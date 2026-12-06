using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 格子地图「岔路口暗示 / 宝箱真开奖」分片（2026-12-03 主人口径）。
/// <para>· 路口借现有事件图标当暗示，点它弹传闻（只给方位，不代跑），玩家自己找过去；</para>
/// <para>🔴 奖励全走现有出口（ResourceWallet / RiftEquipGenerator / ItemGrantSystem），不新造道具与美术。</para>
/// </summary>
public partial class GridMapUI
{
    /// <summary>这一格该画哪种图标：值钱死胡同的路口借 Event 图提示"里面有东西"。</summary>
    internal static GridCellKind HintKindOf(GridMapData data, int idx, GridCell cell)
    {
        if (data == null || cell.consumed) return cell.kind;
        if (cell.kind != GridCellKind.Walkable && cell.kind != GridCellKind.BattleRequired) return cell.kind;
        int goal;
        if (!data.TryForkHintGoal(idx, out goal)) return cell.kind;
        if (goal < 0 || goal >= data.cells.Length || data.cells[goal].consumed) return cell.kind;
        return GridCellKind.Event;
    }

    /// <summary>
    /// 点路口：弹传闻式暗示，只按宝箱/精英相对路口的真实方位给线索（北/南/西/东），
    /// 🔴 不代跑、不给精确位置（2026-12-06 主人拍板）；4 种变体随机选，同 seed 同图同文案。
    /// </summary>
    void ShowForkHint(int goalIdx)
    {
        if (_run == null || goalIdx < 0 || goalIdx >= _run.Data.cells.Length) return;
        StopWalk();
        GridMapData data = _run.Data;
        int cols = data.cols;
        int forkIdx;
        if (!data.TryForkCellOfGoal(goalIdx, out forkIdx)) return;

        int goalRow = goalIdx / cols, goalCol = goalIdx % cols;
        int forkRow = forkIdx / cols, forkCol = forkIdx % cols;
        int dr = goalRow - forkRow, dc = goalCol - forkCol;   // row 小=北，col 小=西
        string dir;
        if (Mathf.Abs(dr) >= Mathf.Abs(dc)) dir = dr < 0 ? "北" : "南";
        else dir = dc < 0 ? "西" : "东";
        if (dr == 0 && dc == 0) dir = "附近";

        bool isChest = data.cells[goalIdx].kind == GridCellKind.Chest;
        var roll = new System.Random(unchecked(goalIdx * 31 ^ _run.Seed));
        string[] chestLines = {
            "{0}边有人埋了宝贝，听人说的，具体搁哪儿可没人肯细说。",
            "听说{0}边藏着好货，前阵子有人瞧见过一回。",
            "{0}边有宝藏，别声张——知道这事儿的人不多。",
            "{0}边埋着好东西，得自己找过去才捡得着。"
        };
        string[] eliteLines = {
            "{0}边有怪物出没，镇上的人最近都绕着走。",
            "{0}边闹怪物，小心点，没把握别往那边凑。",
            "听说{0}边有危险生物，最近有人吃了亏。",
            "{0}边有怪物，没把握别去，听人劝。"
        };
        string body = string.Format(isChest ? chestLines[roll.Next(chestLines.Length)] : eliteLines[roll.Next(eliteLines.Length)], dir);
        StaminaConfirmPopup.ShowNotice("岔路口的传闻", body, "知道了", null,
            icon: GetIcon(GridCellKind.Event));
    }

    /// <summary>
    /// 宝箱真开奖：金币走 ResourceWallet.Add（全项目唯一加钱出口），
    /// 深区按概率走 RiftEquipGenerator → ItemGrantSystem.GrantEquipInstance（现有掉落池）。
    /// 掷点源按格索引 + seed 派生，同 seed 同图同奖励，便于验收。
    /// </summary>
    void GrantChestReward(int idx)
    {
        if (_run == null) return;
        GridMapData data = _run.Data;
        int region = ClampRegion(GridMapDefs.RegionOf(data, idx));
        int[] goldByRegion = { 30, 50, 75, 110, 150 };
        int[] equipChance = { 0, 0, 25, 40, 60 };
        var roll = new System.Random(unchecked(idx * 397 ^ _run.Seed ^ _run.ChapterId * 7919));
        int gold = goldByRegion[region] + roll.Next(0, goldByRegion[region] / 2 + 1);

        bool gotEquip = false;
        if (roll.Next(100) < equipChance[region])
        {
            var inst = RiftEquipGenerator.GenerateOne(StageType.Normal, PlayerJobDefs.GetSelected(),
                chapter: _run.ChapterId, capToMilestone: true);
            if (inst != null) gotEquip = ItemGrantSystem.GrantEquipInstance(inst);
        }

        PlayChestOpen(idx);   // 【2026-12-03 宝箱效果】开箱播 8 帧开启动画（奖励照发不阻塞）
        ResourceWallet.Add(ResourceWallet.ResourceType.Gold, gold, save: true, notify: true);
        _run.ConsumeCell(idx);
        RebindTileAt(idx);   // 【2026-12-03】开箱图标立刻消失，不用等滚出视口
        int forkCell;
        if (data.TryForkCellOfGoal(idx, out forkCell)) RebindTileAt(forkCell);   // 路口暗示同步撤
        StaminaConfirmPopup.ShowNotice("开了只箱子",
            "金币 +" + gold + (gotEquip ? "，还摸出一件装备，已放进仓库。" : "。"),
            "收好", null, GetIcon(GridCellKind.Chest));
    }

    /// <summary>
    /// 歇脚地真回体力（2026-12-03 落地玩法 v2 §2.5）：+20~30 体力，一次性（ConsumeCell + 图标撤）。
    /// 文档口径的「回血」部分挂地图血量系统（HUD 壳在、全项目无人供数）——血先不做，只做体力。
    /// 掷点按格索引 + seed 派生，同 seed 同图同回复量。
    /// </summary>
    void GrantRestReward(int idx)
    {
        if (_run == null) return;
        var roll = new System.Random(unchecked(idx * 733 ^ _run.Seed * 31 ^ _run.ChapterId * 104729));
        int gain = 20 + roll.Next(0, 11);   // 20~30
        var r = ResourceWallet.Add(ResourceWallet.ResourceType.Stamina, gain, save: true, notify: false);
        _run.ConsumeCell(idx);
        RebindTileAt(idx);
        UIManager.Instance?.ShowToast(r.added > 0
            ? "背靠石头眯了一会儿，体力 +" + r.added
            : "体力已满，溢出已进邮件。");
    }

    /// <summary>
    /// 流浪商人真商店（2026-12-03 落地玩法 v2 §2.5 /《放大一倍》§五）：复用 StageShopPopupUI（临时商店界面），
    /// 3 件随机装备（部位不重复，与关卡商店同思路）+ 1 瓶体力药水；货币 = 城镇金币。
    /// 商品格不 consumed，可反复光顾。刷新按钮花 100 金币重新生成商品。
    /// </summary>
    void OpenWanderShop()
    {
        var data = SaveSystem.Instance != null ? SaveSystem.Instance.Data : null;
        if (data == null) { UIManager.Instance?.ShowToast("存档未就绪"); return; }

        var items = BuildWanderShopItems(data);
        if (items.Count == 0) return;
        long gold = ResourceWallet.Get(data, ResourceWallet.ResourceType.Gold);
        StageShopPopupUI.Show(items, (int)gold, null,
            parentOverride: transform, goldLabel: "金币",
            refreshItems: () => BuildWanderShopItems(data));
    }

    /// <summary>生成流浪商人商品列表（3 件随机装备 + 1 瓶体力药水），供首次开店与刷新共用。</summary>
    List<StageShopPopupUI.ShopItem> BuildWanderShopItems(SaveData data)
    {
        var items = new List<StageShopPopupUI.ShopItem>();

        // 3 件随机装备：多 roll 挑部位不重复（关卡商店 RollStageShopEquips 的简化版），入包走宝箱同款出口
        var usedSlots = new HashSet<EquipSlotType>();
        int chapter = _run != null ? _run.ChapterId
                    : ChapterManager.Instance != null ? ChapterManager.Instance.currentChapter : 1;
        for (int i = 0; i < 12 && items.Count < 3; i++)
        {
            var eq = RiftEquipGenerator.GenerateOne(StageType.Normal, PlayerJobDefs.GetSelected(),
                chapter: chapter, capToMilestone: true);
            if (eq == null || usedSlots.Contains(eq.slotType)) continue;
            usedSlots.Add(eq.slotType);
            EquipIcons.Resolve(eq);
            var captured = eq;
            items.Add(new StageShopPopupUI.ShopItem
            {
                title = EquipUiText.EquipTitleWithHand(captured) ?? "装备",
                info = "买下放进仓库，随时换上。",
                icon = captured.icon,
                price = WanderPriceOf(captured.rarity),
                rarity = captured.rarity,
                onBuy = () =>
                {
                    if (!ResourceWallet.TrySpend(ResourceWallet.ResourceType.Gold, WanderPriceOf(captured.rarity), save: true, notify: true))
                    {
                        UIManager.Instance?.ShowToast("金币不够，先攒一攒。");
                        return false;
                    }
                    ItemGrantSystem.GrantEquipInstance(captured);
                    return true;
                },
            });
        }

        // 体力药水 1 瓶：入背包（使用走背包既有口径，超上限浪费先确认）
        Sprite potionIcon = Resources.Load<Sprite>("UI/Art/Icons/Common/icon_stamina_potion");
        items.Add(new StageShopPopupUI.ShopItem
        {
            title = "体力药水",
            info = "背包里点开用，一瓶回 20 体力。",
            icon = potionIcon,
            price = 30,
            rarity = null,
            onBuy = () =>
            {
                if (!ResourceWallet.TrySpend(ResourceWallet.ResourceType.Gold, 30, save: true, notify: true))
                {
                    UIManager.Instance?.ShowToast("金币不够，先攒一攒。");
                    return false;
                }
                data.staminaPotions += 1;
                SaveSystem.Instance?.Save();
                return true;
            },
        });

        return items;
    }

    /// <summary>流浪商人定价：稀有度一档一价（白 40 / 绿 80 / 蓝 150 / 紫 260 / 橙 400）。</summary>
    static int WanderPriceOf(Rarity rarity)
    {
        switch (rarity)
        {
            case Rarity.Common:    return 40;
            case Rarity.Uncommon:  return 80;
            case Rarity.Rare:      return 150;
            case Rarity.Epic:      return 260;
            case Rarity.Legendary: return 400;
            default:               return 60;
        }
    }

    static int ClampRegion(int r) { return r < 0 ? 0 : (r > 4 ? 4 : r); }
}
