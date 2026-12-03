using UnityEngine;

/// <summary>本场事件的四种形态（方案 §2.6：箭雨 / 狂热 / 治疗波 / 护盾）。</summary>
public enum BattleEventId
{
    ArrowRain = 0,
    Frenzy,
    HealWave,
    Shield
}

/// <summary>
/// 本场事件（2026-12-02，B3；对应方案 §2.6「替代战斗内抽奖」）。
/// <para>口径：币够掷一次，**不叠层、不带出、纯改变战斗节奏**；对标《剑与远征》战斗大招，
/// 无需玩家配，随机触发。竞技场直接没有；引导局本次不动（等引导整体重做）。</para>
/// <para>🔴 本类只管：价格、资格、随机选事件、记录本场已掷次数。**不碰伤害/治疗/护盾结算**——
/// 效果执行在 <c>BattleManager.BattleEvent.cs</c>（partial，能直接读 monsters / allyUnits / SkillCast），
/// 不新造第二套战斗逻辑。</para>
/// <para>回退：置 <see cref="Enabled"/> = false → 按钮变回旧四按钮抽奖（BattleEntryDraftPanel 侧同开关），
/// 旧抽奖链路一字未删。</para>
/// </summary>
public static class BattleEventSystem
{
    /// <summary>B3 总开关。false = 回到旧战斗内抽奖（普通/佣兵/装备/技能四按钮）。</summary>
    public const bool Enabled = true;

    /// <summary>每场最多掷几次。方案「币够掷一次」= 1；要放宽只改这一个常量。</summary>
    public const int MaxPerStage = 1;

    /// <summary>事件价格。复用抽奖既有基准价（40），不另造数值体系；
    /// ⚠ 方案 §待确认 18「币来源与阈值」尚未拍板，改价只动这里。</summary>
    public static int Price => SlotMachineDefs.BASE_PRICE;

    static readonly BattleEventId[] Pool =
    {
        BattleEventId.ArrowRain,
        BattleEventId.Frenzy,
        BattleEventId.HealWave,
        BattleEventId.Shield
    };

    static int _usedThisStage;
    static int _stageToken = -1;

    /// <summary>
    /// 场次令牌：章号 ×1000 + 节号。用它自动失效「本场已掷」，不用在进关流程里插一行重置
    /// （少改一处既有脚本，也避免漏调导致跨场锁死）。
    /// </summary>
    static int StageToken
    {
        get
        {
            var cm = ChapterManager.Instance;
            int chapter = cm != null ? Mathf.Max(1, cm.currentChapter) : 1;
            int sub = cm != null ? cm.CurrentSubIndex0 : 0;
            return chapter * 1000 + sub;
        }
    }

    static void EnsureStage()
    {
        int token = StageToken;
        if (token == _stageToken) return;
        _stageToken = token;
        _usedThisStage = 0;
    }

    /// <summary>本场已掷次数。</summary>
    public static int UsedThisStage
    {
        get { EnsureStage(); return _usedThisStage; }
    }

    /// <summary>
    /// 现在能不能掷。竞技场 / 引导局 / 羁绊本一律没有（与既有 TryLiveDraw 守卫同口径）；
    /// 局已收尾 / 本场额度用完也不给掷。
    /// </summary>
    public static bool CanRoll
    {
        get
        {
            if (!Enabled) return false;
            var bm = BattleManager.InstanceQuiet;
            if (bm == null) return false;
            if (bm.IsArena || bm.IsTutorialRun || bm.IsBondDungeon) return false;
            // 局已收尾的守卫放在 BattleManager.BattleEvent.cs（那里能直接读 _runClosed 等私有字段）
            return UsedThisStage < MaxPerStage;
        }
    }

    /// <summary>等权随机一个事件。四种各 25%，不带权重表（方案「无需玩家配，随机触发」）。</summary>
    public static BattleEventId Roll()
    {
        return Pool[Random.Range(0, Pool.Length)];
    }

    /// <summary>掷完记一次（只在币已扣成功之后调）。</summary>
    public static void NoteRolled()
    {
        EnsureStage();
        _usedThisStage++;
        Debug.Log($"[BattleEvent] 本场事件已掷 {_usedThisStage}/{MaxPerStage}");
    }

    /// <summary>事件中文名（按钮提示 / 飘字 / 日志共用，不散在 UI 里写第二份）。</summary>
    public static string DisplayName(BattleEventId id)
    {
        switch (id)
        {
            case BattleEventId.ArrowRain: return "空中支援·箭雨";
            case BattleEventId.Frenzy: return "狂热";
            case BattleEventId.HealWave: return "治疗波";
            case BattleEventId.Shield: return "护盾";
            default: return "本场事件";
        }
    }

    /// <summary>新局开始清零（真源调用点 = RunDraftDirector.OnRunStart），防止跨局残留。</summary>
    public static void ResetForNewRun()
    {
        _usedThisStage = 0;
        _stageToken = -1;
    }
}
