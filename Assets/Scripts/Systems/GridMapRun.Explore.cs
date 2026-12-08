using System;
using System.Collections.Generic;

/// <summary>
/// GridMapRun「野外探索层」分片（2026-12-03 主人口径，参考剑与远征2）：
/// 游荡精英（1 只/图，靠近会跑，追 3 次跑累必能抓到）+ 探索度里程碑（30/60/90 发金币）。
/// <para>· 游荡怪只站普通 Walkable 格、避开主路：路过它必弹「打/绕开」，别让它烦主线；</para>
/// <para>· 逃跑/漫游只挪数据索引 + 发事件，UI 负责重画图标与 toast；</para>
/// <para>· 探索度=迷雾已揭格数占比（GridMapFog 只增不减），里程碑一次性，事件发给 UI 发奖；</para>
/// <para>🔴 状态都在本局 run 里（进程内跨场景），不碰存档——与 P0-8 落盘口径一致，落盘另做。</para>
/// </summary>
public partial class GridMapRun
{
    /// <summary>游荡怪每走多少步自己换个地方蹲着（活着的感觉）。</summary>
    const int WanderRoamEveryNSteps = 12;
    /// <summary>靠近就跑的次数上限：跑够 3 次累瘫，蹲下不动，必能抓到。</summary>
    const int WanderFleeMax = 3;

    int _wanderCellIndex = -1;
    int _wanderFleeCount;
    bool _wanderTired;
    int _stepsSinceRoam;
    bool _wanderPending;
    readonly HashSet<int> _exploreMilestonesDone = new HashSet<int>();

    /// <summary>游荡怪所在格（-1 = 没生成 / 已被打跑不再存在）。</summary>
    public int WanderCellIndex { get { return _wanderCellIndex; } }
    /// <summary>UI toast 文案用：第几次逃了。</summary>
    public int WanderFleeCount { get { return _wanderFleeCount; } }
    /// <summary>true = 跑累了蹲下不动，这次一定抓得到。</summary>
    public bool WanderTired { get { return _wanderTired; } }

    public event Action<int, int, bool> OnWanderRelocated;
    public event Action<int> OnExploreMilestone;

    /// <summary>
    /// 生成后挑初始落点：普通格，不站主路、不压锚点。
    /// 🔴 2026-12-08 主人拍板 B：初始挪到出生点附近（4~6 格），进图很快就能碰到；
    /// 找不到再放宽到 8~14 格；再没有就这一局没有游荡怪（不硬塞）。
    /// </summary>
    public void InitWander()
    {
        _wanderCellIndex = -1;
        if (MoveWander(4, 6)) return;
        MoveWander(8, 14);
    }

    /// <summary>UI 画图标用：这一格是不是游荡怪蹲着。</summary>
    public bool WanderIconAt(int idx)
    {
        return _wanderCellIndex == idx;
    }

    /// <summary>
    /// 每走一步调一次（TryWalk 末尾）。踩上游荡怪格时不跑（那是在抓它），
    /// 其余按序：靠近就逃 → 步数到了自走换位。
    /// </summary>
    public void TickWander(int playerIdx)
    {
        if (_wanderCellIndex < 0) return;
        if (playerIdx == _wanderCellIndex) return;

        if (!_wanderTired && ManhattanDist(playerIdx, _wanderCellIndex) <= 2)
        {
            _wanderFleeCount++;
            bool tired = _wanderFleeCount >= WanderFleeMax;
            int old = _wanderCellIndex;
            bool moved = MoveWander(4, 7);
            _wanderTired = tired;
            if (moved)
            {
                var h = OnWanderRelocated;
                if (h != null) h(old, _wanderCellIndex, true);
            }
            return;
        }

        _stepsSinceRoam++;
        if (_stepsSinceRoam < WanderRoamEveryNSteps) return;
        _stepsSinceRoam = 0;
        int oldRoam = _wanderCellIndex;
        if (MoveWander(6, 14))
        {
            var h = OnWanderRelocated;
            if (h != null) h(oldRoam, _wanderCellIndex, false);
        }
    }

    /// <summary>挪窝：挑离玩家 distMin~distMax（曼哈顿）的普通 Walkable 格，避开主路/锚点/暗示口。</summary>
    bool MoveWander(int distMin, int distMax)
    {
        GridMapData data = _data;
        int playerIdx = data.Index(_curCol, _curRow);
        var mainSet = new HashSet<int>(data.mainPathIndices);
        var candidates = new List<int>();
        for (int i = 0; i < data.cells.Length; i++)
        {
            if (data.cells[i].kind != GridCellKind.Walkable) continue;
            if (i == playerIdx || i == _wanderCellIndex) continue;
            if (mainSet.Contains(i)) continue;
            if (data.campIndices.Contains(i) || data.portalIndices.Contains(i)) continue;
            if (data.questIndices.Contains(i)) continue;
            if (data.forkHintCells.Contains(i)) continue;
            if (HasCritterAt(i)) continue;   // 【2026-12-03 小生物】别蹲在小生物身上
            if (HasMonsterAt(i)) continue;   // 【2026-12-07 地块小怪】别和可见小怪叠在同一格
            int d = ManhattanDist(playerIdx, i);
            if (d < distMin || d > distMax) continue;
            candidates.Add(i);
        }
        if (candidates.Count == 0) return false;
        int old = _wanderCellIndex;
        _wanderCellIndex = candidates[_rollRnd.Next(candidates.Count)];
        return old != _wanderCellIndex || old < 0;
    }

    int ManhattanDist(int a, int b)
    {
        return Math.Abs(a % _data.cols - b % _data.cols) + Math.Abs(a / _data.cols - b / _data.cols);
    }

    /// <summary>
    /// 踩上游荡怪：走可选战斗通道但按精英算（高奖励 + 俯视竞技场）。
    /// 已有弹窗挂着 / 已经打赢过就不再弹；绕开过还能再踩再弹（这次绕、下次打）。
    /// </summary>
    public void OfferWanderBattle(int idx)
    {
        if (_pendingOptional >= 0 || _battleCleared.Contains(idx)) return;
        _pendingOptional = idx;
        _wanderPending = true;
        var ask = MakeAsk(idx, _data.cells[idx], false, true, false);
        ask.elite = true;
        var h = OnOptionalBattleOffered;
        if (h != null) h(ask);
    }

    /// <summary>游荡怪被打赢：清位（图标消失），格子照常走 ReportBattleResult 的消耗流程。</summary>
    public void ClearWanderIfDefeated(int cellIndex)
    {
        if (cellIndex == _wanderCellIndex) _wanderCellIndex = -1;
        _wanderPending = false;
    }

    /// <summary>
    /// 迷雾揭开每步走后由 UI 调：percent 是当前探索度（0~100）。
    /// 30/60/90 三档一次性发事件，UI 负责发金币 + toast；重复喂同档不重复发。
    /// </summary>
    public void CheckExploreMilestone(int percent)
    {
        if (percent < 30) return;
        int[] gates = { 30, 60, 90 };
        for (int i = 0; i < gates.Length; i++)
        {
            int gate = gates[i];
            if (percent < gate) break;
            if (!_exploreMilestonesDone.Add(gate)) continue;
            var h = OnExploreMilestone;
            if (h != null) h(gate);
        }
    }

    /// <summary>接受「打」时：这一把是不是冲着游荡怪去的（决定 elite 标记）。</summary>
    public bool IsWanderPending { get { return _wanderPending; } }
}
