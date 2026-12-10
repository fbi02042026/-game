using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// GridMapUI「骰子抽奖点」分片（2026-12-08 主人拍板）：
/// 踩骰子格开抽奖弹窗（GridMapLuckyDrawUI），消耗探索币（ResourceType.Mileage）掷物资奖池，
/// 结果走通用获得弹窗 RewardPopupUI（单抽一格原样；十连 >4 条自动多行 + 框体上下拉伸自适应）。
/// <para>· 抽奖币双闭环：骰子格每日每格送 3 枚（跨天清零）；采集点 8% 掉 1~2 枚（见 GrantSpotReward）。</para>
/// <para>· 奖品池数据真源 = GridMapLuckyDrawDefs；发放全走现有出口，不新造发放链；
///    掉落数值按章节固定（GoldByChapter / StaminaByChapter，主人「一章固定一个数值」）。</para>
/// <para>· 🔴 骰子格恒不 consumed：可反复开，送币靠每日限流防刷（存档 diceClaimDayKey + diceClaimedToday）。</para>
/// </summary>
public partial class GridMapUI
{
    /// <summary>骰子格每日送币数（每格每天限一次）。</summary>
    const int DiceDailyBonus = 3;

    /// <summary>踩骰子格：每日送币检查 + 开抽奖弹窗。</summary>
    void OpenLuckyDraw(int idx)
    {
        if (_run == null) return;
        var data = SaveSystem.Instance?.Data;
        if (data != null)
        {
            string today = MercFavorSystem.TodayKey().ToString();
            if (data.diceClaimDayKey != today)
            {
                data.diceClaimDayKey = today;
                data.diceClaimedToday?.Clear();
            }
            string cellKey = _run.ChapterId + ":" + idx;
            if (data.diceClaimedToday != null && data.diceClaimedToday.Add(cellKey))
            {
                ResourceWallet.Add(ResourceWallet.ResourceType.Mileage, DiceDailyBonus, save: true, notify: true);
                UIManager.Instance?.ShowToast("骰子送你 " + DiceDailyBonus + " 枚探索币！");
            }
        }
        GridMapLuckyDrawUI.Show(OnLuckyDraw);
    }

    /// <summary>弹窗回调：tenPull = true 走十连。余额不足 toast 不扣。</summary>
    void OnLuckyDraw(bool tenPull)
    {
        if (_run == null) return;
        int cost = tenPull ? GridMapLuckyDrawDefs.TenPullCost : GridMapLuckyDrawDefs.DrawCost;
        var data = SaveSystem.Instance?.Data;
        long have = data != null ? ResourceWallet.Get(data, ResourceWallet.ResourceType.Mileage) : 0;
        if (have < cost)
        {
            UIManager.Instance?.ShowToast("探索币不足（持有 " + have + "，需要 " + cost + "）");
            return;
        }
        if (!ResourceWallet.TrySpend(ResourceWallet.ResourceType.Mileage, cost)) return;

        int chapter = Mathf.Clamp(_run.ChapterId, 1, 8);
        var roll = new System.Random();
        int pulls = tenPull ? 10 : 1;
        var entries = new List<RewardPopupUI.Entry>();
        for (int i = 0; i < pulls; i++)
        {
            var entry = GrantLuckyPrize(roll, chapter);
            if (entry != null) entries.Add(entry.Value);
        }
        if (entries.Count == 0) return;
        // 通用获得弹窗：单抽 1 格原样；十连传 perRow=5 → 5+5 两行，框体上下拉伸自适应（RewardPopupUI.Layout 自带）。
        RewardPopupUI.Show(entries, 5);
        GridMapLuckyDrawUI.RefreshBody(have - cost);
    }

    /// <summary>发一次奖品（唯一落地出口）：发奖 + 回一条获得弹窗条目，null = 没发出去。</summary>
    RewardPopupUI.Entry? GrantLuckyPrize(System.Random roll, int chapter)
    {
        var prize = GridMapLuckyDrawDefs.RollPrize(roll.Next(1000));
        switch (prize)
        {
            case LuckyPrize.Gold:
            {
                int n = GridMapLuckyDrawDefs.GoldByChapter[chapter - 1];
                ResourceWallet.Add(ResourceWallet.ResourceType.Gold, n, save: true, notify: false);
                return new RewardPopupUI.Entry(CommonIconSprites.Load("icon_gold"), "金币 ×" + n);
            }
            case LuckyPrize.Stamina:
            {
                int n = GridMapLuckyDrawDefs.StaminaByChapter[chapter - 1];
                ResourceWallet.Add(ResourceWallet.ResourceType.Stamina, n, save: true, notify: false);
                return new RewardPopupUI.Entry(Resources.Load<Sprite>("UI/Art/Icons/Common/icon_stamina_potion"), "体力 ×" + n);
            }
            case LuckyPrize.Badge:
            {
                string jobKey = MercGrowInventory.BadgeJobKeys[roll.Next(MercGrowInventory.BadgeJobKeys.Length)];
                string tier = GridMapLuckyDrawDefs.BadgeTiers[GridMapLuckyDrawDefs.RollBadgeTier(roll.Next(1000))];
                MercGrowInventory.Add(MercGrowInventory.BadgeId(jobKey, tier), 1);
                SaveSystem.Instance?.Save();
                var rarity = tier == "传奇" ? MercRosterDefs.MercRarity.Legendary
                           : tier == "稀有" ? MercRosterDefs.MercRarity.Rare
                           : MercRosterDefs.MercRarity.Common;
                return new RewardPopupUI.Entry(MercGrowSprites.LoadJobBadge(jobKey, rarity), jobKey + "徽记 ×1");
            }
            case LuckyPrize.Fragment:
            {
                string hireId = ResolveLuckyFragmentHireId(roll);
                if (string.IsNullOrEmpty(hireId)) return null;
                MercGrowInventory.GrantFragments(hireId, 1, "map-lucky-draw");
                var fragRarity = MercRosterDefs.TryGetByHireId(hireId, out var fd) ? fd.Rarity : MercRosterDefs.MercRarity.Common;
                return RewardPopupUI.Entry.Fragment(fragRarity, hireId, "碎片 ×1");
            }
            case LuckyPrize.Gift:
            {
                string giftId = MercFavorSystem.GrantRandomGift(commonOnly: true);   // 发放 + toast 自带
                Sprite giftIcon = null;
                if (!string.IsNullOrEmpty(giftId) && MercFavorDefs.TryGetGift(giftId, out var gd))
                    giftIcon = Resources.Load<Sprite>(gd.IconPath);
                return new RewardPopupUI.Entry(giftIcon, "礼物 ×1");
            }
            case LuckyPrize.Diamond:
            {
                ResourceWallet.Add(ResourceWallet.ResourceType.Diamond, 1, save: true, notify: false);
                return new RewardPopupUI.Entry(CommonIconSprites.Load("icon_diamond_blue"), "钻石 ×1");
            }
            case LuckyPrize.Equip:
            {
                var inst = RiftEquipGenerator.GenerateOne(StageType.Normal,
                    PlayerJobDefs.GetSelected(), chapter: chapter);
                if (inst == null || !ItemGrantSystem.GrantEquipInstance(inst)) return null;
                var e = new RewardPopupUI.Entry(null, "装备「" + inst.equipName + "」");
                e.nameColor = RarityPalette.Get(inst.rarity);
                e.frameSprite = EquipRarityFrame.SpriteOf(inst.rarity);
                return e;
            }
            default:
                return null;
        }
    }

    /// <summary>碎片归属：6 职业等权选职业 → 该职业花名册随机一个佣兵（照 StageDropTable.ResolveFragmentHireId 同口径）。</summary>
    static string ResolveLuckyFragmentHireId(System.Random roll)
    {
        string jobKey = MercGrowInventory.BadgeJobKeys[roll.Next(MercGrowInventory.BadgeJobKeys.Length)];
        string jobName = jobKey == "剑盾" ? "剑盾卫士" : jobKey == "狂战" ? "狂战士"
                       : jobKey == "游侠" ? "游侠" : jobKey == "法师" ? "法师"
                       : jobKey == "牧师" ? "牧师" : "重武者";
        var hireIds = new List<string>();
        var all = MercRosterDefs.All;
        for (int i = 0; i < all.Count; i++)
            if (all[i].JobName == jobName) hireIds.Add(all[i].HireId);
        if (hireIds.Count == 0) return null;
        return hireIds[roll.Next(hireIds.Count)];
    }
}
