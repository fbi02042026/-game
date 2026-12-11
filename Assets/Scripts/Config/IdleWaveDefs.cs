using UnityEngine;

/// <summary>
/// 挂机波规则唯一真源（2026-12-11 建，主人拍板「打一波抽一次」A 包：一波 = 一抽）。
/// <para>口径出处：Docs/《玩法与战斗整改》_总纲_2026-12-10.md §3.6 币经济 + §4 第 1 条（12-11 08:xx 拍板 A）。</para>
/// <para>一波 = 一个可点击的完整演出单位：点一次「出战」开一波，波内玩家不需要任何操作。</para>
/// </summary>
public static class IdleWaveDefs
{
    /// <summary>
    /// 一波时长（秒）。只由章节决定，四章起封顶 30s —— 单次无操作等待超过 30s 体验明显变差。
    /// 「前期快点、后期慢点」全靠这一个数实现，不改任何掉落表、不加第二套数值。
    /// </summary>
    public static float WaveSeconds()
    {
        int ch = Mathf.Clamp(MainQuestSystem.CurrentChapter(), 1, 4);
        switch (ch)
        {
            case 1:  return 20f;
            case 2:  return 24f;
            case 3:  return 28f;
            default: return 30f;
        }
    }

    /// <summary>
    /// 一波结算发放的抽奖币。直接取单抽价 → 一波正好一抽，以后调价不用回来改这里。
    /// </summary>
    public static int CoinsPerWave => SlotMachineDefs.BASE_PRICE;

    // ===== 血条三段阈值（波内进度占比）=====
    /// <summary>磨血段结束：血条从 100% 匀速降到 LockedHp。</summary>
    public const float DrainEnd = 0.65f;
    /// <summary>锁血段结束：这之后进入斩杀。</summary>
    public const float LockEnd = 0.95f;
    /// <summary>锁血段锁住的血量（剩 30%，整段永不归零 —— 这就是「前几秒不死」）。</summary>
    public const float LockedHp = 0.30f;

    /// <summary>
    /// 按波内进度（0~1）取怪物显示血量（1~0）。
    /// 注意：这条曲线<b>不是真实血量</b>，是时间进度的伪装 —— 胜负由时间决定，挂机不可能失败。
    /// </summary>
    public static float HpOf(float progress01)
    {
        float t = Mathf.Clamp01(progress01);
        if (t <= DrainEnd)
            return 1f - (1f - LockedHp) * (t / DrainEnd);
        if (t < LockEnd)
            return LockedHp;
        return LockedHp * (1f - (t - LockEnd) / Mathf.Max(0.0001f, 1f - LockEnd));
    }

    /// <summary>波内当前段位（磨血 / 锁血 / 斩杀），舞台按它切表演与音效。</summary>
    public static int SegmentOf(float progress01)
    {
        float t = Mathf.Clamp01(progress01);
        if (t < DrainEnd) return 0;
        return t < LockEnd ? 1 : 2;
    }
}
