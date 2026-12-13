using UnityEngine;

/// <summary>
/// 挂机系统参数表（2026-12-08 定，2026-12-09 主人修正宝箱口径）。
/// 静态常量类，改数值只改这里。
/// 宝箱口径（12-09 拍板）：满 15 分钟即可领、不分级、只显示金箱；
/// 经验进宝箱，领取后平均分给玩家 + 队列1在场佣兵；掉落六类资源。
/// </summary>
public static class IdleConfig
{
    // ── 经验倍率（12-08 拍板）──
    /// <summary>佣兵挂机经验倍率（主人拍板 ×0.2）</summary>
    public const float MercExpMul = 0.2f;
    /// <summary>玩家挂机经验倍率（主人拍板 ×1.0）</summary>
    public const float PlayerExpMul = 1.0f;

    // ── 宝箱累积 ──
    /// <summary>宝箱可领取时长（分钟，12-09 拍板：满 15 分钟即可领，不强制满 100）。</summary>
    public const float ChestReadyMin = 15f;

    // ── 宝箱掉落：金币 / 经验 / 钻石 ──
    /// <summary>每次领取的基础金币</summary>
    public const int ChestGold = 200;
    /// <summary>每次领取进宝箱的总经验（领取时按人头平分给玩家+队列佣兵）</summary>
    public const int ChestExp = 120;
    /// <summary>钻石掉落概率</summary>
    public const float ChestDiamondChance = 0.4f;
    /// <summary>钻石掉落数量上限（1~Max，最多几十）</summary>
    public const int ChestDiamondMax = 30;

    // ── 宝箱掉落：装备 / 徽记 / 天赋石 ──
    /// <summary>装备掉落概率</summary>
    public const float ChestEquipChance = 0.5f;
    /// <summary>
    /// 【2026-12-13 主人拍板】装备位改为发抽奖币：命中一次发多少币（一箱期望 40 币 ≈ 1 抽，日补定位）。
    /// 掷点仍沿用 <see cref="ChestEquipChance"/>（0.5），只是产物从装备换成币。
    /// </summary>
    public const int ChestCoinOnHit = 80;
    /// <summary>徽记掉落概率</summary>
    public const float ChestBadgeChance = 0.5f;
    /// <summary>天赋石掉落数量（每次固定）</summary>
    public const int ChestTalentStone = 2;

    // ── 挂机金币（每分钟，实时入账）──
    public const int GoldPerMin = 10;

    // ── 离线累积 ──
    /// <summary>离线累积上限（秒，8 小时）</summary>
    public const long OfflineCapSeconds = 8 * 3600;

    // ── 挂机 tick ──
    public const float TickInterval = 1f;
    // 【2026-12-09 任务1】普通怪击杀发抽奖币概率（主人拍板 0.4）；精英/Boss 固定发，不读此概率。
    public const float KillCoinChance = 0.4f;

    // ── 宝箱进度标尺（0~100，15 分钟满）──
    public const float ChestProgressMax = 100f;

    /// <summary>宝箱满进度所需秒数（唯一真源，供 tick 与离线补算共用）。</summary>
    public const float ChestReadySeconds = ChestReadyMin * 60f;
}
