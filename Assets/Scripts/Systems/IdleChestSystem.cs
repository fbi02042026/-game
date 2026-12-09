using System;
using UnityEngine;

/// <summary>
/// 挂机宝箱系统（2026-12-08 建，2026-12-09 主人修正口径 + 三段标志流转）。
/// <para>职责只有一件：累积挂机时长 → 满 15 分钟可领 → 领取发六类资源。</para>
/// <para>12-09 口径：宝箱不分级、只显示金箱；经验进宝箱，领取后平均分给玩家 +
/// 队列1（SquadPresetSystem.QueueOf(data,0)）在场佣兵。</para>
/// <para>12-09 三段标志流转：每轮 免费 → 广告 → 钻石 → 回免费；加速 1 次 = 挂机 4 小时收集量（进度直接拉满）。</para>
/// 不碰 BattleManager，不进战斗场景。
/// </summary>
public static class IdleChestSystem
{
    /// <summary>宝箱领取轮内标志流转（每轮固定序：免费 → 广告 → 钻石 → 回免费）。</summary>
    public enum ChestClaimStage { Free, Ad, Diamond }

    /// <summary>当前轮内标志（0=免费 / 1=广告 / 2=钻石；领取后推进，钻石领完回 0）。</summary>
    public static ChestClaimStage CurrentStage { get; private set; } = ChestClaimStage.Free;

    /// <summary>宝箱进度 0~100（15 分钟满，满即可领，不分级）。</summary>
    public static float Progress { get; private set; }

    /// <summary>宝箱累积的经验池（领取时按人头平分，12-09 口径）。</summary>
    public static int PendingExp { get; private set; }

    /// <summary>是否可领取（进度满即可，不强制额外条件）。</summary>
    public static bool CanClaim => Progress >= IdleConfig.ChestProgressMax;

    /// <summary>上次累积时间（Unix 秒），用于离线补算。</summary>
    public static long LastTickUtc { get; private set; }

    /// <summary>每秒进度增量（0~100 标尺 / 15 分钟）。</summary>
    static float PerSecond => IdleConfig.ChestProgressMax / IdleConfig.ChestReadySeconds;

    /// <summary>
    /// 累积宝箱进度与经验（由 IdleBattleSimulator 每秒调用）。
    /// 经验只进池，不直接发给角色——12-09 拍板领取时才平分。
    /// </summary>
    public static void AddProgress(float progressDelta, int expDelta)
    {
        if (progressDelta <= 0f) return;
        Progress = Mathf.Min(Progress + progressDelta, IdleConfig.ChestProgressMax);
        if (expDelta > 0) PendingExp += expDelta;
        LastTickUtc = System.DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    }

    /// <summary>兼容旧调用：只推进度不带经验。</summary>
    public static void AddProgress(float progressDelta) => AddProgress(progressDelta, 0);

    /// <summary>
    /// 离线补算：按离线秒数累积进度与经验（封顶 8h）。
    /// </summary>
    public static void CatchUpOffline(long offlineSeconds)
    {
        if (offlineSeconds <= 0) return;
        long capped = System.Math.Min(offlineSeconds, IdleConfig.OfflineCapSeconds);
        float delta = PerSecond * capped;
        Progress = Mathf.Min(Progress + delta, IdleConfig.ChestProgressMax);
        // 离线经验 = 每秒挂机经验 × capped（与在线 tick 同口径，见 IdleBattleSimulator）
        int expPerSec = Mathf.Max(1, IdleConfig.ChestExp / (int)IdleConfig.ChestReadySeconds);
        PendingExp += expPerSec * (int)capped;
        LastTickUtc = System.DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    }

    /// <summary>
    /// 领取宝箱：发六类资源（金币/经验/钻石/装备/徽记/天赋石），清空进度与经验池。
    /// 返回本次领取摘要（UI 展示用）；不可领取返回 null。
    /// </summary>
    public static ClaimResult Claim()
    {
        if (!CanClaim) return null;

        // 【2026-12-09 任务链】idle_chest 主线任务：领取成功即计数（Persist 由 Notify 内部处理）
        MainQuestSystem.NotifyIdleChestClaim();

        var result = new ClaimResult();

        // 1) 金币
        result.gold = IdleConfig.ChestGold;
        ResourceWallet.Add(ResourceWallet.ResourceType.Gold, result.gold, save: true, notify: false);

        // 2) 经验：按「玩家 + 队列1在场佣兵」人头平分
        result.expEach = GrantExpSplit(PendingExp);

        // 3) 钻石（概率掉落，最多几十）
        if (UnityEngine.Random.value < IdleConfig.ChestDiamondChance)
        {
            result.diamond = UnityEngine.Random.Range(1, IdleConfig.ChestDiamondMax + 1);
            ResourceWallet.Add(ResourceWallet.ResourceType.Diamond, result.diamond, save: true, notify: false);
        }

        // 4) 装备（概率掉落，走唯一发放出口）
        if (UnityEngine.Random.value < IdleConfig.ChestEquipChance)
            result.equip = GrantOneEquip();

        // 5) 徽记（概率掉落，6 职业等权 + 普通/稀有档）
        if (UnityEngine.Random.value < IdleConfig.ChestBadgeChance)
            result.badge = GrantOneBadge();

        // 6) 天赋石（固定数量）
        result.talentStone = IdleConfig.ChestTalentStone;
        ResourceWallet.Add(ResourceWallet.ResourceType.TalentPoint, result.talentStone, save: true, notify: false);

        // 统一一条 Toast（各资源 notify:false 避免刷屏）
        UIManager.Instance?.ShowToast(BuildToast(result), true);

        // 清空
        Progress = 0f;
        PendingExp = 0;
        LastTickUtc = System.DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        return result;
    }

    /// <summary>
    /// 经验平分：人头 = 1（玩家）+ 队列1在场佣兵数。
    /// 玩家走 LevelSystem.AddDirectExp（城镇经验出口，不弹窗）；佣兵走 MercLevelSystem.AddExp。
    /// 返回每人分到的经验（整除，余数归玩家）。
    /// </summary>
    static int GrantExpSplit(int totalExp)
    {
        if (totalExp <= 0) return 0;
        var data = SaveSystem.Instance != null ? SaveSystem.Instance.Data : null;
        if (data == null)
        {
            Debug.LogError("[IdleChest] 经验平分失败：SaveData 为空，经验不发（不兜底）");
            return 0;
        }

        var queue = SquadPresetSystem.QueueOf(data, 0);
        int mercCount = queue != null ? queue.Count : 0;
        int heads = 1 + mercCount;                 // 玩家也算一个人头
        int each = totalExp / heads;
        int playerExp = totalExp - each * mercCount; // 余数归玩家，经验不丢

        LevelSystem.AddDirectExp(playerExp);
        if (queue != null)
        {
            for (int i = 0; i < queue.Count; i++)
            {
                if (string.IsNullOrEmpty(queue[i])) continue;
                MercLevelSystem.AddExp(queue[i], each);
            }
        }
        return each;
    }

    /// <summary>走现有掉落链生成一件装备并入随身仓库，返回装备名（空 = 失败）。</summary>
    static string GrantOneEquip()
    {
        var cfg = ConfigManager.Instance;
        if (cfg == null)
        {
            Debug.LogError("[IdleChest] 装备发放失败：ConfigManager 为空");
            return "";
        }
        var list = cfg.GetRandomEquipInstances(1, 1, 0, StageType.Normal, GameConfig.RIFT_DROP_ATTR_BONUS);
        if (list == null || list.Count == 0) return "";
        var inst = list[0];
        if (!ItemGrantSystem.GrantEquipInstance(inst)) return "";
        return inst.templateId ?? "装备";
    }

    /// <summary>随机职业 + 普通/稀有档徽记，返回显示名（空 = 失败）。</summary>
    static string GrantOneBadge()
    {
        string jobKey = MercGrowInventory.BadgeJobKeys[UnityEngine.Random.Range(0, MercGrowInventory.BadgeJobKeys.Length)];
        string tier = UnityEngine.Random.value < 0.9f ? "普通" : "稀有";
        int n = tier == "稀有" ? UnityEngine.Random.Range(1, 3) : UnityEngine.Random.Range(1, 4);
        MercGrowInventory.Add(MercGrowInventory.BadgeId(jobKey, tier), n);
        SaveSystem.Instance?.Save();
        return jobKey + "徽记×" + n;
    }

    static string BuildToast(ClaimResult r)
    {
        var parts = new System.Collections.Generic.List<string>();
        if (r.gold > 0) parts.Add("金币+" + r.gold);
        if (r.expEach > 0) parts.Add("经验+" + r.expEach + "/人");
        if (r.diamond > 0) parts.Add("钻石+" + r.diamond);
        if (!string.IsNullOrEmpty(r.equip)) parts.Add("装备×1");
        if (!string.IsNullOrEmpty(r.badge)) parts.Add(r.badge);
        if (r.talentStone > 0) parts.Add("天赋石+" + r.talentStone);
        return "宝箱：" + string.Join(" ", parts);
    }

    /// <summary>存档读出。</summary>
    public static void LoadFromSave(float savedProgress, int savedExp, long savedLastTick, int savedStage)
    {
        Progress = savedProgress;
        PendingExp = savedExp;
        LastTickUtc = savedLastTick;
        CurrentStage = (ChestClaimStage)Mathf.Clamp(savedStage, 0, 2);
    }

    /// <summary>存档写入。</summary>
    public static void SaveToSave(out float progress, out int pendingExp, out long lastTick, out int stage)
    {
        progress = Progress;
        pendingExp = PendingExp;
        lastTick = LastTickUtc;
        stage = (int)CurrentStage;
    }

    /// <summary>本次宝箱领取摘要，UI 展示用。</summary>
    public class ClaimResult
    {
        public int gold;
        public int expEach;
        public int diamond;
        public string equip;
        public string badge;
        public int talentStone;
    }

    // === 【2026-12-09 三段标志流转】每轮 免费 → 广告 → 钻石 → 回免费 ===

    /// <summary>钻石加速一次的价格（与项目其他钻石消费同档）。</summary>
    public const int DiamondAccelPrice = 50;

    /// <summary>免费领取：进度满即可领，发六类资源，轮内标志推进到「广告」。</summary>
    public static ClaimResult TryClaimFree()
    {
        if (CurrentStage != ChestClaimStage.Free) return null;
        if (!CanClaim) return null;
        var result = Claim();
        if (result != null) CurrentStage = ChestClaimStage.Ad;
        return result;
    }

    /// <summary>
    /// 广告加速：看广告成功后进度直接拉满（= 挂机 4 小时收集量），轮内标志推进到「钻石」。
    /// 广告没接通（AdGateway.Ready=false）→ 回调 false，调用方走钻石通道。
    /// </summary>
    public static void TryClaimAd(string placement, System.Action<bool> onDone)
    {
        if (CurrentStage != ChestClaimStage.Ad) { onDone?.Invoke(false); return; }

        AdGateway.TryWatch(placement, ok =>
        {
            if (!ok) { onDone?.Invoke(false); return; }
            Accelerate();
            CurrentStage = ChestClaimStage.Diamond;
            onDone?.Invoke(true);
        });
    }

    /// <summary>
    /// 钻石加速：二次确认后扣钻石 + 进度拉满，轮内标志回到「免费」（下一轮）。
    /// 余额不足由 DiamondSpendGate 拦下（不弹窗，直接 Toast）。
    /// </summary>
    public static void TryClaimDiamond(string title, string body, Action onConfirmed)
    {
        if (CurrentStage != ChestClaimStage.Diamond) return;
        DiamondSpendGate.Request(title, body, DiamondAccelPrice, () =>
        {
            ResourceWallet.TrySpendDiamond(DiamondAccelPrice, "挂机宝箱加速", false, false);
            Accelerate();
            CurrentStage = ChestClaimStage.Free;
            onConfirmed?.Invoke();
        });
    }

    /// <summary>加速：进度直接拉满（= 挂机 4 小时收集量，15 分钟即满，4 小时远超 → 直接 100）。</summary>
    static void Accelerate()
    {
        Progress = IdleConfig.ChestProgressMax;
        LastTickUtc = System.DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    }
}
