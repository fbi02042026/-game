using System;
using System.Collections.Generic;

/// <summary>
/// 骰子抽奖奖品池（2026-12-08 主人拍板）：踩骰子格开弹窗，消耗抽奖币掷一次。
/// 🔴 只做数据与枚举，不碰 UI、不碰存档、不碰战斗逻辑（照 GridMapGambleDefs 口径）。
/// 奖品全走现有发放出口（ResourceWallet / MercGrowInventory / MercFavorSystem / ItemGrantSystem），
/// 不新造发放链；抽奖币（SlotCoin）只在格子地图获取与使用。
/// </summary>
public enum LuckyPrize
{
    Gold = 0,        // 金币：按区额度
    Stamina = 1,     // 体力：区间
    Badge = 2,       // 徽记：6 职业等权，档位见 BadgeTierWeights（高级为主）
    Fragment = 3,    // 本命碎片：本章主产职业普通档
    Gift = 4,        // 好感礼物：普通品质
    Diamond = 5,     // 钻石：少量 1 颗
    Equip = 6,       // 装备：本章档，进随身仓库
}

/// <summary>骰子抽奖唯一数据真源。概率/区间都在这里，代码只读不算。</summary>
public static class GridMapLuckyDrawDefs
{
    /// <summary>单抽消耗抽奖币（十连 = ×10）。</summary>
    public const int DrawCost = 1;
    public const int TenPullCost = 10;

    /// <summary>各奖品权重（合计 100；主人 2026-12-08 拍板：钻石/碎片调低，徽记走高级档）。</summary>
    public static readonly int[] PrizeWeights =
    {
        45,   // 金币
        20,   // 体力
        15,   // 徽记
        5,    // 本命碎片
        8,    // 礼物
        2,    // 钻石
        5,    // 装备
    };

    /// <summary>金币数量：按章节固定（2026-12-08 主人「掉落的区间按章节走 一章固定一个数值」）：
    /// 索引 0 = 第一章 … 7 = 第八章；超出范围钳到边界章。</summary>
    public static readonly int[] GoldByChapter =
    {
        150, 180, 220, 260, 300, 350, 400, 450,
    };

    /// <summary>体力数量：按章节固定（同上口径，索引 0 = 第一章）。</summary>
    public static readonly int[] StaminaByChapter =
    {
        10, 12, 14, 16, 18, 20, 22, 25,
    };

    /// <summary>徽记档位权重：普通 30 / 稀有 50 / 传奇 20（主人「品质高的徽记」口径：高级为主）。</summary>
    public static readonly string[] BadgeTiers = { "普通", "稀有", "传奇" };
    public static readonly int[] BadgeTierWeights = { 30, 50, 20 };

    /// <summary>
    /// 掷一次奖品：返回奖品类型（确定性掷点由调用方用 seed 派生，同 seed 同结果）。
    /// 权重表合计不到 100 时钳到最大项，不静默吞。
    /// </summary>
    public static LuckyPrize RollPrize(int roll)
    {
        int total = 0;
        for (int i = 0; i < PrizeWeights.Length; i++) total += PrizeWeights[i];
        if (total <= 0) return LuckyPrize.Gold;
        int r = Math.Abs(roll) % total;
        for (int i = 0; i < PrizeWeights.Length; i++)
        {
            r -= PrizeWeights[i];
            if (r < 0) return (LuckyPrize)i;
        }
        return LuckyPrize.Gold;
    }

    /// <summary>掷徽记档位（0=普通 1=稀有 2=传奇）。</summary>
    public static int RollBadgeTier(int roll)
    {
        int total = 0;
        for (int i = 0; i < BadgeTierWeights.Length; i++) total += BadgeTierWeights[i];
        if (total <= 0) return 1;
        int r = Math.Abs(roll) % total;
        for (int i = 0; i < BadgeTierWeights.Length; i++)
        {
            r -= BadgeTierWeights[i];
            if (r < 0) return i;
        }
        return 1;
    }
}
