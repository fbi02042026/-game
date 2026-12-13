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
    /// <summary>【2026-12-11 改口径】最近一次「波结算」发放的抽奖币数（挂机飘字读它）。
    /// 每秒 tick 不再发币，只有 OnWaveCleared() 写它 —— 抽奖币的结算单位从「秒」变成「波」。</summary>
    public static long LastKillCoinAmount { get; private set; }

    /// <summary>【2026-12-11】波结算版本号：每走完一波 +1。挂机飘字靠它检测「该弹一次 +N」，
    /// 不再靠 TotalKills 变化（击杀累计仍按秒推进，与发币节奏已经脱钩）。</summary>
    public static int WaveSettledVersion { get; private set; }

    /// <summary>累计在线时长（秒，真实语义，写 idleOnlineTime）。</summary>
    public static long OnlineSeconds { get; private set; }

    /// <summary>上次 tick 时间（Unix 秒）。</summary>
    public static long LastTickUtc { get; private set; }

    static bool _initialized;

    /// <summary>由 IdleDriver.Awake 调用一次：恢复状态 + 离线补算。savedLayer = 存档层数（12-09 任务5）。</summary>
    public static void Init(long savedOnlineTime, int savedPendingExp, float savedChestProgress, long savedLastTick, int savedStage, long savedLayer)
    {
        if (_initialized) return;
        _initialized = true;
        var data = SaveSystem.Instance?.Data;

        IdleChestSystem.LoadFromSave(savedChestProgress, savedPendingExp, savedLastTick, savedStage,
            data != null ? data.idleChestPendingDiamond : 0,
            data != null ? data.idleChestPendingEquips : null,
            data != null ? data.idleChestPendingBadges : null,
            data != null ? data.idleChestPendingCoins : 0);
        OnlineSeconds = savedOnlineTime;
        LastTickUtc = savedLastTick > 0 ? savedLastTick : System.DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        // 【2026-12-09 任务5】层数轴：从存档层数恢复击杀基数（层数 = 总击杀 / 每层击杀数）
        TotalKills = savedLayer * IdleLayerDefs.KillsPerLayer;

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
        // 【2026-12-11 主人拍板「打一波抽一次」】抽奖币的结算单位从「秒」改为「波」：
        // 本 tick 只推进金币 / 击杀累计 / 宝箱进度 / 经验，<b>不再发抽奖币</b>，发币统一走 OnWaveCleared()。
        // 12-10 的「每次 tick 固定发 1 币」口径作废：每秒 1 币 = 一小时约 90 抽，玩家对自己的产出一无所感。
        // 退役说明：IdleConfig.KillCoinChance 与 GameConfig.KillGold* 仍在正式关战斗链使用，仅挂机链不再读取。

        // 宝箱进度 + 经验进池（不直接发给角色，12-09 口径领取时才平分）
        float chestPerSec = IdleConfig.ChestProgressMax / IdleConfig.ChestReadySeconds;
        int expPerSec = Mathf.Max(1, IdleConfig.ChestExp / (int)IdleConfig.ChestReadySeconds);
        IdleChestSystem.AddProgress(chestPerSec, expPerSec);
        // 【2026-12-10 主人口径】概率项（钻石/装备/徽记）按挂机时间累积进宝箱，点开宝箱弹窗即可见
        IdleChestSystem.AccumulateProbabilistic();

        LastTickUtc = System.DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        SyncLayerToSave();
    }

    /// <summary>
    /// 【2026-12-11 主人拍板「打一波抽一次」】一波走完的结算口：发 IdleWaveDefs.CoinsPerWave 枚抽奖币（= 单抽价，一波正好一抽）。
    /// 只由 IdleDriver 在 IdleWaveClock.Advance 返回 true 时调用，别处不要调。
    /// 金币 / 宝箱进度 / 经验 / 击杀累计仍按每秒 Tick 走，不进这里 —— 本方法只改变抽奖币的结算节奏。
    /// </summary>
    public static void OnWaveCleared()
    {
        int coins = IdleWaveDefs.CoinsPerWave;
        LastKillCoinAmount = coins;
        WaveSettledVersion++;
        ResourceWallet.Add(ResourceWallet.ResourceType.SlotCoin, coins, save: true, notify: false);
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
        {
            MainQuestSystem.NotifyKill(chapter);
            IdleChestSystem.AccumulateProbabilistic();
        }

        int offlineGold = IdleConfig.GoldPerMin * (int)(capped / 60);
        if (offlineGold > 0)
            ResourceWallet.Add(ResourceWallet.ResourceType.Gold, offlineGold, save: true, notify: false);  // 金币计数在 Add 内按章累计

        IdleChestSystem.CatchUpOffline(capped);
        LastTickUtc = System.DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        SyncLayerToSave();
    }

    /// <summary>
    /// 【2026-12-09 任务5】层数变化时写回存档（每层一次写盘，不逐击杀写）。
    /// 层数 = 总击杀 / 每层击杀数；存档字段 SaveData.idleLayer 与击杀真源 TotalKills 同源。
    /// </summary>
    static void SyncLayerToSave()
    {
        var data = SaveSystem.Instance?.Data;
        if (data == null) return;
        int layer = IdleLayerDefs.LayerOf(TotalKills);
        if (data.idleLayer == layer) return;
        data.idleLayer = layer;
        SaveSystem.Instance.Save();
    }

    /// <summary>存档写入：onlineTime 用真实在线秒数（12-09 修正，不再塞击杀数）。</summary>
    public static void SaveToSave(out long onlineTime, out int pendingExp, out float chestProgress, out long lastTick, out int chestStage)
    {
        onlineTime = OnlineSeconds;
        IdleChestSystem.SaveToSave(out chestProgress, out pendingExp, out lastTick, out chestStage);
        lastTick = LastTickUtc;
    }
}
