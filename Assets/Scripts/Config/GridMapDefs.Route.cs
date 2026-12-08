using System;
using System.Collections.Generic;

/// <summary>
/// 格子地图「路线生态」生成分片（2026-12-03 主人口径）：
/// 主路必经怪 + 死胡同按区分类型不空 + 值钱死胡同口给暗示。
/// <para>· 主干道保底通关；支路只从已有路长、遇已有路就停 → 树形不成环，门卫绕不开。</para>
/// <para>🔴 只写 kind / 数据索引，绝不进 CanEnter、不碰预制体、不新增美术；同 seed 同结果。</para>
/// </summary>
public static partial class GridMapDefs
{
    // 🔴 可走格占比（旧版 55% → 24%）已搬进 grid_map.csv 的 walkablePercent 列，代码里不再有常量。
    //    改密度只改表；40 以上会让主路被淹没在开阔地里。

    /// <summary>
    /// 必经怪落点：主路上任务节点的"前一格"。玩家沿罗盘走必然踩到，
    /// 站在必打格上没打赢就迈不动（GridMapRun.TryWalk 现成机制，不用改状态机）。
    /// </summary>
    static void PlaceMainPathGateGuards(GridMapData map, System.Random rnd)
    {
        if (map == null || map.mainPathIndices.Count == 0) return;
        var posOf = new Dictionary<int, int>();
        for (int i = 0; i < map.mainPathIndices.Count; i++)
            posOf[map.mainPathIndices[i]] = i;

        for (int q = 0; q < map.questIndices.Count - 1; q++)
        {
            int pos;
            if (!posOf.TryGetValue(map.questIndices[q], out pos)) continue;
            // 往前最多退 3 格找可改的普通格：不压锚点、不压出生安全区
            for (int back = 1; back <= 3 && pos - back >= 0; back++)
            {
                int gate = map.mainPathIndices[pos - back];
                if (IsProtectedPoint(map, gate)) continue;
                var cell = map.cells[gate];
                if (cell.kind != GridCellKind.Walkable && cell.kind != GridCellKind.BattleOptional) continue;
                int c = gate % map.cols, r = gate / map.cols;
                if (NearStart(map, c, r, 2)) continue;
                cell.kind = GridCellKind.BattleRequired;
                map.cells[gate] = cell;
                break;
            }
        }

        // 【2026-12-04 B 方案 主人拍板「小路有 1 个或几个阻挡的怪」】
        // 主路上「长出路」的岔路口（可走邻格 ≥3）就是区域入口：掷一半概率放必打门卫，
        // 玩家进下一块区域（盆地 / 小路）前先过一道。出生区（region 0）与 Boss 门前不设。
        for (int p = 0; p < map.mainPathIndices.Count; p++)
        {
            int idx = map.mainPathIndices[p];
            if (map.cells[idx].kind != GridCellKind.Walkable && map.cells[idx].kind != GridCellKind.BattleOptional) continue;
            if (IsProtectedPoint(map, idx)) continue;
            int c = idx % map.cols, r = idx / map.cols;
            if (NearStart(map, c, r, 2) || NearBoss(map, c, r, 2)) continue;
            if (RegionOf(map, idx) <= 0) continue;
            int deg = 0;
            for (int d = 0; d < 4; d++)
            {
                int nc = c + DirCol[d], nr = r + DirRow[d];
                if (map.InBounds(nc, nr) && map.CanEnter(nc, nr)) deg++;
            }
            if (deg < 3) continue;
            if (rnd != null && rnd.Next(100) >= 50) continue;   // 一半概率，避免门卫连墙
            var cell = map.cells[idx];
            cell.kind = GridCellKind.BattleRequired;
            map.cells[idx] = cell;
        }
    }

    /// <summary>
    /// 【2026-12-03 主人拍板】死胡同不要强制统一、多分几种情况、但绝不能空。
    /// 拓扑度数=1（且不在主路/不是锚点）的末端按区掷类型：越深越容易出精英，
    /// 已经是战斗/事件等有内容的末端不覆盖。
    /// 🔴 2026-12-03 二次拍板：每区出什么、权重多少全走 <c>grid_map_deadend.csv</c>
    ///    （<see cref="GridMapSpawnTable.PickDeadEnd"/>），这里不再有写死的 roll 阈值。
    /// </summary>
    static void PlaceDeadEndRewards(GridMapData map, System.Random rnd)
    {
        if (map == null) return;
        var mainSet = new HashSet<int>(map.mainPathIndices);
        var tips = new List<int>();
        for (int i = 0; i < map.cells.Length; i++)
        {
            var cell = map.cells[i];
            if (cell.kind == GridCellKind.Blocked || cell.kind == GridCellKind.Boss) continue;
            if (IsProtectedPoint(map, i) || mainSet.Contains(i)) continue;
            int col = i % map.cols, row = i / map.cols, deg = 0;
            for (int d = 0; d < 4; d++)
            {
                int nc = col + DirCol[d], nr = row + DirRow[d];
                if (map.InBounds(nc, nr) && map.CanEnter(nc, nr)) deg++;
            }
            if (deg == 1) tips.Add(i);
        }

        int maxRegion = Math.Max(0, RegionCuts.Length - 2);
        for (int t = 0; t < tips.Count; t++)
        {
            int idx = tips[t];
            if (map.cells[idx].kind != GridCellKind.Walkable) continue;   // 已有内容就不动
            int region = Clamp(RegionOf(map, idx), 0, maxRegion);
            GridCellKind deadKind = GridMapSpawnTable.PickDeadEnd(region, rnd);
            // 【2026-12-08 主人「离得近了就不要有事件」】Event 格专属出生 12 格保护：
            // 死胡同掷出 Event 但离出生点太近 → 改掷宝箱，不让出生区出现事件（仍不空）。
            if (deadKind == GridCellKind.Event && TooCloseToSpawnForEvent(map, idx))
                deadKind = GridCellKind.Chest;
            PutPoint(map, idx, deadKind);
        }
    }

    /// <summary>
    /// 值钱死胡同（宝箱 / 精英）的路口给可见暗示：存"路口格 → 尽头格"，
    /// UI 在路口借现有事件图画一个标记，点它弹对话框可沿 A* 自动走进去。
    /// 🔴 一个路口只挂一条；路口本身已有图标 / 是锚点的跳过，避免图标打架。
    /// </summary>
    static void BuildForkHints(GridMapData map)
    {
        if (map == null) return;
        map.forkHintCells.Clear();
        map.forkHintGoals.Clear();
        var mainSet = new HashSet<int>(map.mainPathIndices);
        var usedFork = new HashSet<int>();
        for (int i = 0; i < map.cells.Length; i++)
        {
            var kind = map.cells[i].kind;
            if (kind != GridCellKind.Chest && kind != GridCellKind.Elite) continue;
            if (mainSet.Contains(i)) continue;   // 主路上的宝箱本身就是必经，不需要路口暗示
            int fork = ForkOnMainPathOf(map, i, mainSet);
            if (fork < 0 || usedFork.Contains(fork)) continue;
            if (map.questIndices.Contains(fork) || map.campIndices.Contains(fork)
                || map.portalIndices.Contains(fork)) continue;
            int c = fork % map.cols, r = fork / map.cols;
            if (NearStart(map, c, r, 2) || NearBoss(map, c, r, 2)) continue;
            var forkKind = map.cells[fork].kind;
            if (forkKind != GridCellKind.Walkable && forkKind != GridCellKind.BattleRequired) continue;
            usedFork.Add(fork);
            map.forkHintCells.Add(fork);
            map.forkHintGoals.Add(i);
        }
    }

    /// <summary>从末端沿树形通路 BFS 回主路，找到那条支路是从哪个主路格分出去的。</summary>
    static int ForkOnMainPathOf(GridMapData map, int tip, HashSet<int> mainSet)
    {
        var prev = new Dictionary<int, int>();
        var q = new Queue<int>();
        q.Enqueue(tip);
        prev[tip] = -1;
        while (q.Count > 0)
        {
            int cur = q.Dequeue();
            int col = cur % map.cols, row = cur / map.cols;
            for (int d = 0; d < 4; d++)
            {
                int nc = col + DirCol[d], nr = row + DirRow[d];
                if (!map.InBounds(nc, nr) || !map.CanEnter(nc, nr)) continue;
                int ni = map.Index(nc, nr);
                if (prev.ContainsKey(ni)) continue;
                prev[ni] = cur;
                if (mainSet.Contains(ni)) return ni;
                q.Enqueue(ni);
            }
        }
        return -1;
    }

    // ── 体力档位（2026-12-03 落地《玩法结构设计》§12：普通/必打 5、精英/挑战 10、Boss 20）──
    /// <summary>普通遭遇战 / 必打格：与主线进本同价（真源 StaminaSystem.ADVENTURE_COST = 5）。</summary>
    public const int STAMINA_COST_BATTLE = StaminaSystem.ADVENTURE_COST;
    /// <summary>精英 / 游荡挑战怪：10。</summary>
    public const int STAMINA_COST_ELITE = 10;
    /// <summary>Boss 战：20。</summary>
    public const int STAMINA_COST_BOSS = 20;
}
