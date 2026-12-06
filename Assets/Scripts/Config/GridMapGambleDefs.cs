using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 格子地图赌坊 + 精英/Boss 战前三选一事件的纯数据定义（2026-12-06 主人拍板）。
/// 🔴 只做数据与枚举，不碰 UI、不碰存档、不碰战斗逻辑。
/// 赌坊与战前三选一共用同一份效果定义（单一真源），禁两处各写一套数值。
/// </summary>

/// <summary>事件池分类：玩家选池后池内随机抽。</summary>
public enum GambitPool
{
    Attack = 0,   // 攻击池：血怒 / 狂暴 / 精准
    Defense = 1,  // 防御池：铁壁 / 再生 / 疾风
    Luck = 2,     // 幸运池：贪婪 / 幸运
}

/// <summary>品质档位：影响效果倍率与颜色。</summary>
public enum GambitQuality
{
    Normal = 0,   // 普通 ×1.0（白色）
    Rare = 1,     // 稀有 ×1.5（蓝色）
    Epic = 2,     // 史诗 ×2.0（紫色）
}

/// <summary>单个赌坊/事件 buff 的定义。</summary>
public sealed class GambitDef
{
    public string Id;
    public string Name;
    public GambitPool Pool;
    public string IconPath;       // Resources 路径（不含扩展名）
    public string BuffText;       // 增益描述（显示用）
    public string CostText;       // 代价描述（显示用）
    public float BuffMul;         // 增益倍率（品质 × 此值 = 最终倍率）
    public float CostMul;         // 代价倍率（品质 × 此值 = 最终代价倍率，越大越狠）

    /// <summary>按品质算最终增益倍率。</summary>
    public float BuffMulOf(GambitQuality q)
        => q == GambitQuality.Epic ? BuffMul * 2f
         : q == GambitQuality.Rare ? BuffMul * 1.5f
         : BuffMul;

    /// <summary>按品质算最终代价倍率。</summary>
    public float CostMulOf(GambitQuality q)
        => q == GambitQuality.Epic ? CostMul * 2f
         : q == GambitQuality.Rare ? CostMul * 1.5f
         : CostMul;

    /// <summary>品质显示名。</summary>
    public static string QualityName(GambitQuality q)
        => q == GambitQuality.Epic ? "史诗"
         : q == GambitQuality.Rare ? "稀有"
         : "普通";

    /// <summary>品质颜色（Unity Color）。</summary>
    public static Color QualityColor(GambitQuality q)
        => q == GambitQuality.Epic ? new Color(0.75f, 0.45f, 1f, 1f)
         : q == GambitQuality.Rare ? new Color(0.35f, 0.55f, 1f, 1f)
         : new Color(0.8f, 0.8f, 0.8f, 1f);
}

/// <summary>
/// 8 个事件定义（赌坊 + 精英/Boss 三选一共用）。
/// 池分布：攻击 3 / 防御 3 / 幸运 2。
/// </summary>
public static class GridMapGambleDefs
{
    public const string IconDir = "UI/Art/格子地图/事件图标/";

    public static readonly GambitDef[] All =
    {
        new GambitDef
        {
            Id = "blood_rage", Name = "血怒", Pool = GambitPool.Attack,
            IconPath = IconDir + "event_blood_rage",
            BuffText = "近战血量 +30%", CostText = "远程攻击 -10%",
            BuffMul = 0.30f, CostMul = 0.10f,
        },
        new GambitDef
        {
            Id = "frenzy", Name = "狂暴", Pool = GambitPool.Attack,
            IconPath = IconDir + "event_frenzy",
            BuffText = "攻速 +25%", CostText = "防御 -20%",
            BuffMul = 0.25f, CostMul = 0.20f,
        },
        new GambitDef
        {
            Id = "precision", Name = "精准", Pool = GambitPool.Attack,
            IconPath = IconDir + "event_precision",
            BuffText = "暴击 +20%", CostText = "生命上限 -15%",
            BuffMul = 0.20f, CostMul = 0.15f,
        },
        new GambitDef
        {
            Id = "bulwark", Name = "铁壁", Pool = GambitPool.Defense,
            IconPath = IconDir + "event_bulwark",
            BuffText = "护盾 +40%", CostText = "输出 -15%",
            BuffMul = 0.40f, CostMul = 0.15f,
        },
        new GambitDef
        {
            Id = "regen", Name = "再生", Pool = GambitPool.Defense,
            IconPath = IconDir + "event_regen",
            BuffText = "每秒回血 +2%", CostText = "受暴击伤害 +25%",
            BuffMul = 0.02f, CostMul = 0.25f,
        },
        new GambitDef
        {
            Id = "gale", Name = "疾风", Pool = GambitPool.Defense,
            IconPath = IconDir + "event_gale",
            BuffText = "移速 +30%", CostText = "技能CD +20%",
            BuffMul = 0.30f, CostMul = 0.20f,
        },
        new GambitDef
        {
            Id = "greed", Name = "贪婪", Pool = GambitPool.Luck,
            IconPath = IconDir + "event_greed",
            BuffText = "金币掉落 +50%", CostText = "受伤 +15%",
            BuffMul = 0.50f, CostMul = 0.15f,
        },
        new GambitDef
        {
            Id = "luck", Name = "幸运", Pool = GambitPool.Luck,
            IconPath = IconDir + "event_luck",
            BuffText = "抽奖币掉落 +2", CostText = "敌人数量 +1",
            BuffMul = 2f, CostMul = 1f,
        },
    };

    /// <summary>按池取该池所有事件。</summary>
    public static List<GambitDef> OfPool(GambitPool pool)
    {
        var list = new List<GambitDef>();
        foreach (var d in All)
            if (d.Pool == pool) list.Add(d);
        return list;
    }

    /// <summary>按 id 取事件定义（找不到返回 null，不造数）。</summary>
    public static GambitDef ById(string id)
    {
        foreach (var d in All)
            if (d.Id == id) return d;
        return null;
    }

    /// <summary>从指定池随机取 N 个不重复的事件（用于三选一）。</summary>
    public static List<GambitDef> RollPick(GambitPool pool, int count, int seed)
    {
        var pool_ = OfPool(pool);
        var rng = new System.Random(seed);
        // Fisher-Yates 洗牌取前 count 个
        for (int i = pool_.Count - 1; i > 0; i--)
        {
            int j = rng.Next(i + 1);
            var tmp = pool_[i]; pool_[i] = pool_[j]; pool_[j] = tmp;
        }
        var result = new List<GambitDef>();
        for (int i = 0; i < count && i < pool_.Count; i++)
            result.Add(pool_[i]);
        return result;
    }

    /// <summary>从全部 8 个事件随机取 N 个不重复（三选一用全池）。</summary>
    public static List<GambitDef> RollPickAll(int count, int seed)
    {
        var rng = new System.Random(seed);
        var shuffled = new List<GambitDef>(All);
        for (int i = shuffled.Count - 1; i > 0; i--)
        {
            int j = rng.Next(i + 1);
            var tmp = shuffled[i]; shuffled[i] = shuffled[j]; shuffled[j] = tmp;
        }
        var result = new List<GambitDef>();
        for (int i = 0; i < count && i < shuffled.Count; i++)
            result.Add(shuffled[i]);
        return result;
    }

    /// <summary>随机品质（普通 60% / 稀有 30% / 史诗 10%）。</summary>
    public static GambitQuality RollQuality(int seed)
    {
        var rng = new System.Random(seed);
        int r = rng.Next(100);
        if (r < 10) return GambitQuality.Epic;
        if (r < 40) return GambitQuality.Rare;
        return GambitQuality.Normal;
    }
}
