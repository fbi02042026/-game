using NUnit.Framework;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 竞技场离线榜单结算回归（2026-12-03 主人拍板）：
/// · 机器人积分只在玩家离线期间变化（在线跨天 / 关弹窗都不动）；
/// · 变化随机但幅度小：每天 0/10/20，纯 10 倍数，无「积分越高涨越猛」的段位加成；
/// · 玩家积分只因防守败局下降，不被机器人涨幅改写。
/// </summary>
public class ArenaLadderDriftTests
{
    const long Day = 86400;

    static SaveData NewSave()
    {
        var data = new SaveData();
        ArenaRules.EnsureDay(data);   // 首进：RegenerateBots + InitLadder
        return data;
    }

    /// <summary>赛季中段（离最后 1 小时冻结期很远；2 天前仍在本赛季内）。</summary>
    static long SeasonMidNow() => ArenaSeasonClock.SeasonStartUnix() + 4 * Day;

    static Dictionary<string, int> Snap(SaveData data)
    {
        var m = new Dictionary<string, int>();
        foreach (var b in data.arenaBots) if (b != null) m[b.name] = b.points;
        return m;
    }

    static void RequireLongSeason()
    {
        if (ArenaSeasonClock.SeasonPeriodSeconds < 5 * Day)
            Assert.Ignore("赛季周期短于 5 天时构造不出 2 天离线窗口，跳过本组用例");
    }

    [Test]
    public void SettleOffline_BotGrowthSmallRandomAndQuantized()
    {
        RequireLongSeason();
        var data = NewSave();
        long now = SeasonMidNow();
        data.arenaLadderSettleAt = now - 2 * Day;
        data.lastSaveTime = data.arenaLadderSettleAt;
        var before = Snap(data);

        Assert.IsTrue(ArenaLadderDrift.SettleIfDue(data, now), "离线满 2 天应结算");

        int maxAllowed = 2 * ArenaLadderDrift.BotDailyGrowthMaxSteps * ArenaLadderDrift.PointsQuantize;
        var deltas = new HashSet<int>();
        foreach (var b in data.arenaBots)
        {
            int delta = b.points - before[b.name];
            Assert.IsTrue(b.points % ArenaLadderDrift.PointsQuantize == 0,
                $"机器人 {b.name} 分数 {b.points} 应为 10 的倍数");
            Assert.IsTrue(delta >= 0, "机器人离线积分只涨不跌");
            Assert.IsTrue(delta <= maxAllowed,
                $"机器人 {b.name} 两天涨了 {delta}，超过小步上限 {maxAllowed}");
            deltas.Add(delta);
        }
        Assert.IsTrue(deltas.Count > 1, "离线涨幅应随机（存在不同涨幅档），不是全体统一涨同一数值");
    }

    [Test]
    public void SettleOffline_ShortGap_NoBotChange()
    {
        var data = NewSave();
        long now = SeasonMidNow();
        data.arenaLadderSettleAt = now - 1800;   // 30 分钟 < 1 小时闸门
        data.lastSaveTime = data.arenaLadderSettleAt;
        var before = Snap(data);

        Assert.IsFalse(ArenaLadderDrift.SettleIfDue(data, now), "离线不足 1 小时不结算");
        foreach (var b in data.arenaBots)
            Assert.AreEqual(before[b.name], b.points, $"不足 1 小时机器人 {b.name} 积分不应变化");
    }

    [Test]
    public void SettleOffline_SameWindowIdempotent()
    {
        RequireLongSeason();
        var data = NewSave();
        long now = SeasonMidNow();
        data.arenaLadderSettleAt = now - 2 * Day;
        data.lastSaveTime = data.arenaLadderSettleAt;

        Assert.IsTrue(ArenaLadderDrift.SettleIfDue(data, now));
        var afterFirst = Snap(data);

        Assert.IsFalse(ArenaLadderDrift.SettleIfDue(data, now), "同一离线时间窗不能结算第二次");
        foreach (var b in data.arenaBots)
            Assert.AreEqual(afterFirst[b.name], b.points, "重复结算不应二次涨分（防开关刷分）");
    }

    [Test]
    public void SettleOffline_PlayerPointsOnlyMoveByDefense()
    {
        RequireLongSeason();
        var data = NewSave();
        long now = SeasonMidNow();
        data.arenaLadderSettleAt = now - 2 * Day;
        data.lastSaveTime = data.arenaLadderSettleAt;
        int playerBefore = data.arenaPoints;

        ArenaLadderDrift.SettleIfDue(data, now);

        // 玩家积分只因「被机器人挑战」的防守败局下降（-10 倍数），绝不被机器人涨幅改写
        Assert.IsTrue(data.arenaPoints <= playerBefore, "离线玩家积分只会因防守失败下降");
        Assert.IsTrue((playerBefore - data.arenaPoints) % ArenaLadderDrift.PointsQuantize == 0,
            "玩家离线扣分必须是 10 的倍数");
    }
}
