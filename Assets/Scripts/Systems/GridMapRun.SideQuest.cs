using UnityEngine;

/// <summary>
/// 格子地图支线线索链（2026-12-06 拍板方案 1：局内自闭环）。
/// <para>一章一条：点支线格接线索 → 圆点指向最近可打的精英/可选战斗格 → 打赢即完成、发奖、收尾剧情。</para>
/// <para>🔴 只挂状态与结算，不碰战斗实现 / UI / 存档结构；跨场景由 GridMapBattleSession 静态持有 run，状态不丢。</para>
/// <para>🔴 目标只从现有战斗格里挑（不改生成器、不加格子、不改配表）；发奖走 ResourceWallet 唯一出口。</para>
/// </summary>
public partial class GridMapRun
{
    /// <summary>支线线索阶段：未接 / 追线索中 / 已完成。</summary>
    public const int SideQuestIdle = 0;
    public const int SideQuestTracking = 1;
    public const int SideQuestDone = 2;

    int _sideQuestSourceCell = -1;
    int _sideQuestTargetCell = -1;
    int _sideQuestStage = SideQuestIdle;
    bool _sideQuestOutroPending;

    public int SideQuestSourceCell { get { return _sideQuestSourceCell; } }
    public int SideQuestTargetCell { get { return _sideQuestTargetCell; } }
    public int SideQuestStage { get { return _sideQuestStage; } }
    public bool SideQuestOutroPending { get { return _sideQuestOutroPending; } }

    /// <summary>
    /// 接线索：从图上现成的 Elite / BattleOptional 格里挑离支线格最近的一格当目标。
    /// 已通关 / 已消耗 / 锁区 / 本格一律排除；找不到就返回 false 让 UI 报真值（不造兜底目标）。
    /// </summary>
    public bool TryAcceptSideQuest(int sourceCell, out int targetCell)
    {
        targetCell = -1;
        if (sourceCell < 0 || sourceCell >= _data.cells.Length) return false;
        if (_sideQuestStage != SideQuestIdle) return false;

        int srcCol = sourceCell % _data.cols;
        int srcRow = sourceCell / _data.cols;
        int best = -1;
        int bestDist = int.MaxValue;

        for (int i = 0; i < _data.cells.Length; i++)
        {
            GridCellKind kind = _data.cells[i].kind;
            if (kind != GridCellKind.Elite && kind != GridCellKind.BattleOptional) continue;
            if (_data.cells[i].consumed || _battleCleared.Contains(i)) continue;

            int col = i % _data.cols;
            int row = i / _data.cols;
            if (_data.IsLocked != null && _data.IsLocked(col, row)) continue;

            int dist = Mathf.Abs(col - srcCol) + Mathf.Abs(row - srcRow);
            if (dist <= 0 || dist >= bestDist) continue;
            bestDist = dist;
            best = i;
        }
        if (best < 0) return false;

        _sideQuestSourceCell = sourceCell;
        _sideQuestTargetCell = best;
        _sideQuestStage = SideQuestTracking;
        targetCell = best;
        Debug.Log("[GridMapSideQuest] 接线索 source=" + sourceCell + " 目标=" + best);
        return true;
    }

    /// <summary>任务卡预览与实际发放同源，避免"写多少给多少"两边各一套。</summary>
    public void SideQuestReward(out int gold, out int stones)
    {
        gold = 60 + _chapterId * 10;
        stones = 1 + _chapterId / 3;
    }

    /// <summary>
    /// 战斗胜利回传时调用：只有线索目标那一格才算完成。
    /// 奖励直接写存档（不依赖玩家再点弹窗），支线格划掉，回图后播收尾剧情。
    /// </summary>
    internal void OnSideQuestBattleWon(int cellIndex)
    {
        if (_sideQuestStage != SideQuestTracking || cellIndex != _sideQuestTargetCell) return;

        _sideQuestStage = SideQuestDone;
        _sideQuestOutroPending = true;
        if (_sideQuestSourceCell >= 0 && _sideQuestSourceCell < _data.cells.Length)
        {
            var src = _data.cells[_sideQuestSourceCell];
            src.consumed = true;
            _data.cells[_sideQuestSourceCell] = src;
        }

        int gold, stones;
        SideQuestReward(out gold, out stones);
        ResourceWallet.Add(ResourceWallet.ResourceType.Gold, gold, save: true, notify: true);
        ResourceWallet.Add(ResourceWallet.ResourceType.TalentPoint, stones, save: true, notify: true);
        Debug.Log("[GridMapSideQuest] 支线完成 source=" + _sideQuestSourceCell
                  + " 目标=" + cellIndex + " 金币+" + gold + " 天赋石+" + stones);
    }

    /// <summary>收尾剧情播过后清待播旗（单一出口，防重播）。</summary>
    public void ClearSideQuestOutro() { _sideQuestOutroPending = false; }
}
