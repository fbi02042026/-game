using UnityEngine;

/// <summary>
/// 挂机后台模拟（2026-12-08 建，2026-12-09 修正经验与存档口径）。
/// 静态类：按时间累积击杀数、产出金币（实时）+ 宝箱进度与经验（进池，领取才分）。
/// 不碰 BattleManager，不跑真实战斗，不实例化 Hero/Monster。
/// 由 IdleDriver MonoBehaviour 每秒驱动 Tick()。
/// </summary>
public static class IdleBattleSimulator
{
    /// <summary>累计击杀数（展示用，独立字段，不再塞进 idleOnlineTime）。</summary>
    public static long TotalKills { get; private set; }

    /// <summary>累计在线时长（秒，真实语义，写 idleOnlineTime）。</summary>
    public static long OnlineSeconds { get; private set; }

    /// <summary>上次 tick 时间（Unix 秒）。</summary>
    public static long LastTickUtc { get; private set; }

    static bool _initialized;

    /// <summary>由 IdleDriver.Awake 调用一次：恢复状态 + 离线补算。</summary>
    public static void Init(long savedOnlineTime, int savedPendingExp, float savedChestProgress, long savedLastTick, int savedStage)
    {
        if (_initialized) return;
        _initialized = true;

        IdleChestSystem.LoadFromSave(savedChestProgress, savedPendingExp, savedLastTick, savedStage);
        OnlineSeconds = savedOnlineTime;
        LastTickUtc = savedLastTick > 0 ? savedLastTick : System.DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        long now = System.DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        long offline = now - LastTickUtc;
        if (offline > 0) CatchUpOffline(offline);
    }

    /// <summary>每秒 tick：击杀 +1、在线 +1s、金币实时入账、宝箱进度与经验进池。</summary>
    public static void Tick()
    {
        TotalKills++;
        OnlineSeconds++;

        // 金币实时入账（每分钟 IdleConfig.GoldPerMin → 每秒 /60，至少 1）
        int goldPerSec = Mathf.Max(1, IdleConfig.GoldPerMin / 60);

        // 【2026-12-09 任务链】击杀按当前章累计（kill_monsters 进度源；金币计数走 ResourceWallet 唯一发放口）
        int chapter = MainQuestSystem.CurrentChapter();
        MainQuestSystem.NotifyKill(chapter);

        ResourceWallet.Add(ResourceWallet.ResourceType.Gold, goldPerSec, save: true, notify: false);

        // 宝箱进度 + 经验进池（不直接发给角色，12-09 口径领取时才平分）
        float chestPerSec = IdleConfig.ChestProgressMax / IdleConfig.ChestReadySeconds;
        int expPerSec = Mathf.Max(1, IdleConfig.ChestExp / (int)IdleConfig.ChestReadySeconds);
        IdleChestSystem.AddProgress(chestPerSec, expPerSec);

        LastTickUtc = System.DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    }

    /// <summary>离线补算（封顶 8h）：金币按分钟、击杀按秒、进度与经验按 tick 同口径。</summary>
    static void CatchUpOffline(long offlineSeconds)
    {
        long capped = System.Math.Min(offlineSeconds, IdleConfig.OfflineCapSeconds);
        if (capped <= 0) return;

        OnlineSeconds += capped;
        TotalKills += capped;

        // 【2026-12-09 任务链】离线击杀/金币同样按当前章累计
        int chapter = MainQuestSystem.CurrentChapter();
        for (long s = 0; s < capped; s++)
            MainQuestSystem.NotifyKill(chapter);

        int offlineGold = IdleConfig.GoldPerMin * (int)(capped / 60);
        if (offlineGold > 0)
            ResourceWallet.Add(ResourceWallet.ResourceType.Gold, offlineGold, save: true, notify: false);  // 金币计数在 Add 内按章累计

        IdleChestSystem.CatchUpOffline(capped);
        LastTickUtc = System.DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    }

    /// <summary>存档写入：onlineTime 用真实在线秒数（12-09 修正，不再塞击杀数）。</summary>
    public static void SaveToSave(out long onlineTime, out int pendingExp, out float chestProgress, out long lastTick, out int chestStage)
    {
        onlineTime = OnlineSeconds;
        IdleChestSystem.SaveToSave(out chestProgress, out pendingExp, out lastTick, out chestStage);
        lastTick = LastTickUtc;
    }
}
