using UnityEngine;

/// <summary>
/// 格子地图精英 / BOSS 战失败后的「10 分钟重试窗口」（2026-12-04 主人拍板）。
/// <para>职责单一：只管窗口状态 —— 哪一格失败开了窗口、首次失败起计的到期时刻、窗口内是否可免费重试。
/// 体力扣费、格子 consumed、切场景、发奖一律由 <see cref="GridMapBattleSession"/> 管，本类不碰。</para>
/// <para>拍板口径（Docs/《精英怪俯视竞技场》待办清单 附9.4）：
/// ① 窗口内重试**不重复扣体力**（首次进战已扣）；② 10 分钟从**首次失败**起计，后续失败不刷新；
/// ③ 到期格子本局关闭、不能再打，可重新扣体力再战（由 session 侧重新开一轮）；
/// ④ 胜利即刻清窗口；⑤ 回城后地图上点同一格重试。</para>
/// <para>进程级静态状态：与 <see cref="GridMapBattleSession"/> 的 run 同生命周期（跨 Town↔Battle 场景），
/// 不写存档 —— 杀进程丢窗口是可接受的过渡态，与 run 本身口径一致。</para>
/// <para>回退：<see cref="Enabled"/> = false 时所有方法空转，IsOpen 恒 false，现有流程零改动。</para>
/// </summary>
public static class GridMapRetryWindow
{
    public const bool Enabled = true;
    /// <summary>窗口时长（秒）：首次失败起 10 分钟。想改时长只动这里。</summary>
    public const float WindowSeconds = 600f;

    static int _cellIndex = -1;
    static float _deadlineUnscaled;   // Time.realtimeSinceStartup 计时：不受 timeScale / 冻场影响
    static bool _open;

    /// <summary>当前是否有开着的重试窗口（跨场景静态，供 session / UI 读）。</summary>
    public static bool IsOpen => Enabled && _open && Time.realtimeSinceStartup < _deadlineUnscaled;

    /// <summary>开窗口的格子（-1 = 无）。</summary>
    public static int CellIndex => _open ? _cellIndex : -1;

    /// <summary>剩余秒数（0 = 已关闭 / 到期）。倒计时提示复用现有 HUD，本类只给数。</summary>
    public static float RemainingSeconds => IsOpen ? Mathf.Max(0f, _deadlineUnscaled - Time.realtimeSinceStartup) : 0f;

    /// <summary>
    /// 一次精英 / BOSS 战失败：首次失败开窗口；窗口期内再次失败**不刷新**到期时刻（9.4 拍板）。
    /// </summary>
    public static void OnFailed(int cellIndex)
    {
        if (!Enabled || cellIndex < 0) return;
        if (IsOpen && _cellIndex == cellIndex)
        {
            Debug.Log($"[GridMapRetry] 同格再次失败，窗口不刷新（剩余 {RemainingSeconds:0}s）cell={cellIndex}");
            return;
        }
        _cellIndex = cellIndex;
        _deadlineUnscaled = Time.realtimeSinceStartup + WindowSeconds;
        _open = true;
        Debug.Log($"[GridMapRetry] 失败开窗口 cell={cellIndex} 时长={WindowSeconds}s（首次失败起计）");
    }

    /// <summary>这一格是否可走「不扣体力的重试」（窗口开着且格子匹配）。</summary>
    public static bool AllowsFreeRetry(int cellIndex)
    {
        return IsOpen && cellIndex == _cellIndex;
    }

    /// <summary>窗口已到期的格子：本局能否重打（session 据此决定置灰 / 放行重新扣费再战）。</summary>
    public static bool IsExpiredFor(int cellIndex)
    {
        return _open && !IsOpen && cellIndex == _cellIndex;
    }

    /// <summary>胜利：立刻清窗口。新开一章 / 回城也要清（调用方负责调）。</summary>
    public static void Clear()
    {
        if (!_open) return;
        Debug.Log($"[GridMapRetry] 窗口清除 cell={_cellIndex}");
        _open = false;
        _cellIndex = -1;
        _deadlineUnscaled = 0f;
    }
}
