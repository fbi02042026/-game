using UnityEngine;

/// <summary>
/// 挂机波时钟（2026-12-11 建）。
/// <para>单一职责：只回答「现在这一波走到哪儿了」。不发奖、不碰 UI、不碰存档、不碰战斗系统。</para>
/// <para>推进者：IdleDriver.Update。读取者：IdleBattleStage（血条与斩杀）、IdleDriver（波末结算）。</para>
/// </summary>
public static class IdleWaveClock
{
    /// <summary>已开出的波数（从 1 开始；未开局为 0）。</summary>
    public static int WaveIndex { get; private set; }

    /// <summary>当前波内进度 0~1。</summary>
    public static float Progress01 { get; private set; }

    /// <summary>当前这一波的总时长（秒），开局时从 IdleWaveDefs 取定，波内不再重新取，避免中途换章导致长度跳变。</summary>
    public static float Length { get; private set; }

    /// <summary>是否正在跑（点「出战」后为 true；波末自动续下一波仍为 true）。</summary>
    public static bool Running { get; private set; }

    /// <summary>当前段位：0 磨血 / 1 锁血 / 2 斩杀（转发 IdleWaveDefs，方便舞台一处读）。</summary>
    public static int Segment => IdleWaveDefs.SegmentOf(Progress01);

    /// <summary>当前显示血量 1~0（转发 IdleWaveDefs，方便舞台一处读）。</summary>
    public static float Hp => IdleWaveDefs.HpOf(Progress01);

    /// <summary>清空全部状态（IdleDriver.Awake 调用；跨场景/重进挂机页必须重来，否则波序会带着上一局）。</summary>
    public static void ResetAll()
    {
        WaveIndex = 0;
        Progress01 = 0f;
        Length = IdleWaveDefs.WaveSeconds();
        Running = false;
    }

    /// <summary>开一波（点「出战」）：波序 +1，进度归零。</summary>
    public static void BeginWave()
    {
        WaveIndex++;
        Progress01 = 0f;
        Length = IdleWaveDefs.WaveSeconds();
        Running = true;
    }

    /// <summary>停表（离开挂机页 / 波末等玩家再点一次时用）。</summary>
    public static void Stop()
    {
        Running = false;
    }

    /// <summary>
    /// 推进 dt 秒。返回 true 表示「刚刚走完一波」，调用方此时做结算（发币）。
    /// 走完即重置进度，波序 +1，<b>但不自动续跑</b> —— 由调用方决定是否 BeginWave（「点一次开一波」的由头）。
    /// </summary>
    public static bool Advance(float dt)
    {
        if (!Running || dt <= 0f) return false;
        Progress01 += dt / Mathf.Max(0.1f, Length);
        if (Progress01 < 1f) return false;

        Progress01 = 1f;
        Running = false;
        return true;
    }
}
