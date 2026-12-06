using UnityEngine;

/// <summary>
/// 冒险页 → 格子地图的进本/退出锚点（2026-12-02）。
/// <para>进图：OnStartBattle 主线分支直接调 GridMapBattleSession.EnterChapter（B5 唯一开图入口）。</para>
/// <para>战斗往返：GridMapBattleSession 已订阅 GridMapUI.BattleBridge 并接好胜负出口；
/// 本 partial 只提供玩家主动退图的 UI 出口，不重复造桥。</para>
/// </summary>
public partial class AdventureUI
{
    /// <summary>玩家在格子地图里点「回城」：落盘探索度后关 UI。下次 EnterChapter 会整段重初始化会话状态。</summary>
    public void ExitGridMap()
    {
        GridMapBattleSession.SaveGridExploreState();   // 【12-05】回城前落盘探索度
        GridMapUI.Instance?.Hide();
        // 【2026-12-06 配套 BGM】玩家主动回城 = 回到主界面，恢复城镇曲。
        // 只放这里不放 GridMapUI.Hide：进战斗前 / 重开图也会调 Hide，
        // 那时切 Town 会闪一下（进战斗由 loading 的 pending 接管，重开图 Show 会切回关卡图曲）。
        GameBgm.Play(GameBgm.Track.Town);
    }
}
