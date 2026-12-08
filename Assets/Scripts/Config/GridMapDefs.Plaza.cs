using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 格子地图「通道-广场」探索网络分片（2026-12-07 主人拍板）：
/// <para>主人原话：「把探索区域做成通道-广场-通道-广场这种的，有的广场可以有多条通道，
/// 有的需要解锁，有的需要提示；探索所有支线精英宝箱最后还要回到主线路线上；
/// 宝箱和精英不一定全在地图边上，探索这些地方应该有一步步的线索」。</para>
/// <para>本分片只做<b>地形骨架</b>：从主路分叉口挖窄通道 → 3×3 开阔广场 → 串成链 →
/// 末端回路回主路。广场/通道格索引写进 map，供后续撒点（宝箱/精英/线索优先落广场）与
/// 玩法层（解锁/提示挂广场口）读取。</para>
/// <para>🔴 只把 Blocked 挖成 Walkable（挖通道/广场），不改已有主路/锚点；
/// 不进 CanEnter 判定语义，不动预制体/美术/表；同 seed 同结果。只有第一章（HasOutline）跑。</para>
/// </summary>
public static partial class GridMapDefs
{
    /// <summary>
    /// 生成通道-广场网络。在 CarvePlatforms + 主路挖好之后、锚点落位之前调用。
    /// 🔴 只挖 Blocked→Walkable；广场格外圈留给后续树石围合（ApplyIslandDecor 已按内容点撒围栏）。
    /// </summary>
    internal static void BuildPlazaNetwork(GridMapData map, System.Random rnd)
    {
        if (map == null || !HasOutline(map.chapterId) || map.mainPathIndices == null
            || map.mainPathIndices.Count < 4) return;

        map.plazaIndices.Clear();
        map.plazaCenters.Clear();
        map.corridorIndices.Clear();

        int n = map.cells.Length;
        var mainSet = new HashSet<int>(map.mainPathIndices);

        // 距主路 BFS（只在已挖可走格上走）
        int[] dmain = new int[n];
        for (int i = 0; i < n; i++) dmain[i] = int.MaxValue;
        var q = new Queue<int>();
        for (int p = 0; p < map.mainPathIndices.Count; p++)
        {
            int a = map.mainPathIndices[p];
            dmain[a] = 0; q.Enqueue(a);
        }
        while (q.Count > 0)
        {
            int cur = q.Dequeue();
            int cc = cur % map.cols, cr = cur / map.cols;
            for (int d = 0; d < 4; d++)
            {
                int nc = cc + DirCol[d], nr = cr + DirRow[d];
                if (!map.InBounds(nc, nr)) continue;
                int ni = map.Index(nc, nr);
                if (map.cells[ni].kind == GridCellKind.Blocked || dmain[ni] <= dmain[cur] + 1) continue;
                dmain[ni] = dmain[cur] + 1; q.Enqueue(ni);
            }
        }

        // 【2026-12-07 主人反馈「我要的广场-通道-广场模式呢」】
        // 旧版广场候选被 dmain 2~5 卡在主线旁，主线偏右 → 广场全挤右侧。
        // 改为 4 个固定分区（左下/右下/左上/右上）各选一个广场中心，
        // 通道从最近主线格连过来，广场串成链，最后回路回主线。
        int m = map.mainPathIndices.Count;
        var centers = new List<int>();
        var plazaSets = new List<HashSet<int>>();
        var used = new HashSet<int>();

        for (int k = 0; k < 4; k++)
        {
            bool wantLeft = (k == 0 || k == 2);
            bool wantUpper = (k >= 2);
            int colLo = wantLeft ? 0 : Mathf.RoundToInt(map.cols * 0.60f);
            int colHi = wantLeft ? Mathf.RoundToInt(map.cols * 0.35f) : map.cols - 1;
            int rowLo = wantUpper ? 1 : Mathf.RoundToInt(map.rows * 0.48f);
            int rowHi = wantUpper ? Mathf.RoundToInt(map.rows * 0.44f) : map.rows - 4;

            int best = -1; long bestKey = long.MaxValue;
            for (int i = 0; i < n; i++)
            {
                if (mainSet.Contains(i)) continue;
                int c = i % map.cols, r = i / map.cols;
                if (!IsIslandCell(map.chapterId, c, r)) continue;
                if (c < colLo || c > colHi || r < rowLo || r > rowHi) continue;
                if (dmain[i] < 3) continue;              // 支线离主线远一点
                bool farEnough = true;
                for (int u = 0; u < centers.Count; u++)
                {
                    int uc = centers[u] % map.cols, ur = centers[u] / map.cols;
                    if (Math.Abs(c - uc) + Math.Abs(r - ur) < 7) { farEnough = false; break; }
                }
                if (!farEnough) continue;
                int midC = (colLo + colHi) / 2, midR = (rowLo + rowHi) / 2;
                long key = (Math.Abs(c - midC) + Math.Abs(r - midR)) * 1000L + i;
                if (key < bestKey) { bestKey = key; best = i; }
            }
            if (best < 0) continue;

            // 广场 = 3×3（只取岛内格、不含主线）
            var cells = new HashSet<int>();
            int bc = best % map.cols, br = best / map.cols;
            for (int dc = -1; dc <= 1; dc++)
            for (int dr = -1; dr <= 1; dr++)
            {
                int nc = bc + dc, nr = br + dr;
                if (!map.InBounds(nc, nr)) continue;
                if (!IsIslandCell(map.chapterId, nc, nr)) continue;
                int ni = map.Index(nc, nr);
                if (mainSet.Contains(ni)) continue;
                cells.Add(ni);
            }
            centers.Add(best);
            plazaSets.Add(cells);

            // 通道：从离广场最近的主线格连过来
            int fork = -1, forkDist = int.MaxValue;
            for (int p = 0; p < m; p++)
            {
                int idx = map.mainPathIndices[p];
                int dist = Math.Abs(idx % map.cols - bc) + Math.Abs(idx / map.cols - br);
                if (dist < forkDist) { forkDist = dist; fork = idx; }
            }
            if (fork >= 0)
            {
                var seg = Route(map, fork, best, new HashSet<int>(used));
                for (int s = 0; s < seg.Count; s++)
                {
                    int idx = seg[s];
                    if (!cells.Contains(idx) && !mainSet.Contains(idx)) map.corridorIndices.Add(idx);
                }
            }
            used.Add(best);
        }

        // 广场串成链：广场 k → 广场 k+1
        for (int k = 0; k < centers.Count - 1; k++)
        {
            var forbid = new HashSet<int>();
            for (int u = 0; u < centers.Count; u++)
                if (u != k && u != k + 1) forbid.Add(centers[u]);
            var seg = Route(map, centers[k], centers[k + 1], forbid);
            for (int s = 0; s < seg.Count; s++)
            {
                int idx = seg[s];
                if (!plazaSets[k].Contains(idx) && !plazaSets[k + 1].Contains(idx) && !mainSet.Contains(idx))
                    map.corridorIndices.Add(idx);
            }
        }

        // 【2026-12-07 主人反馈「不要全是左右的道，上下的也要有」】
        // 同侧上下广场之间再补一条竖向通道（左下↔左上、右下↔右上），
        // 沿下广场所在列一路向上，末端接进上广场 → 广场有多条通道、路网有上下向。
        if (centers.Count >= 4)
        {
            AddVerticalLink(map, centers[0], centers[2], plazaSets, mainSet);
            AddVerticalLink(map, centers[1], centers[3], plazaSets, mainSet);
        }

        // 回路：最后一个广场 → 主路靠 Boss 段（探索完绕回主线）
        if (centers.Count > 0)
        {
            int back = map.mainPathIndices[(int)(m * 0.82)];
            var seg = Route(map, centers[centers.Count - 1], back, new HashSet<int>());
            for (int s = 0; s < seg.Count; s++)
            {
                int idx = seg[s];
                if (!plazaSets[plazaSets.Count - 1].Contains(idx) && !mainSet.Contains(idx))
                    map.corridorIndices.Add(idx);
            }
        }

        // 去重 + 写回广场格索引
        var corSet = new HashSet<int>(map.corridorIndices);
        map.corridorIndices.Clear();
        map.corridorIndices.AddRange(corSet);
        for (int k = 0; k < centers.Count; k++)
        {
            map.plazaCenters.Add(centers[k]);
            foreach (int idx in plazaSets[k])
                if (!map.plazaIndices.Contains(idx)) map.plazaIndices.Add(idx);
        }

        // 挖格：广场 + 通道 Blocked → Walkable（岛外 Void 不动）
        for (int i = 0; i < map.plazaIndices.Count; i++) CarveIndex(map, map.plazaIndices[i]);
        for (int i = 0; i < map.corridorIndices.Count; i++) CarveIndex(map, map.corridorIndices[i]);
    }

    /// <summary>
    /// 【2026-12-07】广场内容落位：每广场中心 = 支线线索格(SideQuest) + 1 宝箱 + 1 精英，
    /// 让宝箱/精英落在广场内部而非地图边缘。在 SprinklePoints / PlaceDeadEndRewards 之后调用，
    /// 只改还是 Walkable 的广场格（已有内容不覆盖），不进 CanEnter 语义。
    /// 🔴 线索链运行时目前一章只跟踪一条（GridMapRun.SideQuest），多广场线索扩容见待办文档。
    /// </summary>
    internal static void ApplyPlazaContent(GridMapData map)
    {
        if (map == null || !HasOutline(map.chapterId) || map.plazaCenters == null) return;
        var mainSet = new HashSet<int>(map.mainPathIndices);
        for (int p = 0; p < map.plazaCenters.Count; p++)
        {
            int center = map.plazaCenters[p];
            if (center < 0 || center >= map.cells.Length) continue;
            // 中心：线索格（已是内容则跳过，不覆盖锚点）
            if (map.cells[center].kind == GridCellKind.Walkable && !mainSet.Contains(center))
                PutPoint(map, center, GridCellKind.SideQuest);
            // 广场内找 1 宝箱 + 1 精英（按离中心近优先，只改 Walkable）
            var order = new List<int>();
            int cc = center % map.cols, cr = center / map.cols;
            for (int dc = -1; dc <= 1; dc++)
            for (int dr = -1; dr <= 1; dr++)
            {
                if (dc == 0 && dr == 0) continue;
                int nc = cc + dc, nr = cr + dr;
                if (!map.InBounds(nc, nr)) continue;
                order.Add(map.Index(nc, nr));
            }
            order.Sort((a, b) => (Math.Abs(a % map.cols - cc) + Math.Abs(a / map.cols - cr))
                                 .CompareTo(Math.Abs(b % map.cols - cc) + Math.Abs(b / map.cols - cr)));
            // 【2026-12-07 主人反馈「不要全是宝箱，有的可以是挑战，很多事件类型也要加上」】
            // 每广场 = 中心线索 + 1 挑战（精英/必经战/可选战）
            //                     + 1 收获（宝箱/赌格/休整/商店）
            //                     + 1 事件（事件/剧情/赌格）。
            // 类型按广场序号轮换，四个广场内容不重样；全落广场内圈、不覆盖已有内容/主线。
            GridCellKind challenge = p % 4 == 1 ? GridCellKind.BattleRequired
                                   : p % 4 == 2 ? GridCellKind.BattleOptional
                                   : GridCellKind.Elite;
            GridCellKind reward = p % 4 == 1 ? GridCellKind.Gamble
                                : p % 4 == 2 ? GridCellKind.Rest
                                : p % 4 == 3 ? GridCellKind.Shop
                                : GridCellKind.Chest;
            GridCellKind extra = p % 4 == 0 ? GridCellKind.Event
                               : p % 4 == 1 ? GridCellKind.Story
                               : p % 4 == 2 ? GridCellKind.Event
                               : GridCellKind.Gamble;
            GridCellKind[] wants = { challenge, reward, extra };
            int wi = 0;
            for (int i = 0; i < order.Count && wi < wants.Length; i++)
            {
                int idx = order[i];
                if (map.cells[idx].kind != GridCellKind.Walkable || mainSet.Contains(idx)) continue;
                // 【2026-12-08 主人「离得近了就不要有事件」】Event 格专属出生 12 格保护。
                if (wants[wi] == GridCellKind.Event && TooCloseToSpawnForEvent(map, idx)) continue;
                PutPoint(map, idx, wants[wi++]);
            }
        }

        // 通道上零星挂事件/剧情/赌格：探索路上也有事件，不只在广场里。
        GridCellKind[] corridorKinds = { GridCellKind.Event, GridCellKind.Story,
                                         GridCellKind.Gamble, GridCellKind.Event };
        int stride = Mathf.Max(1, map.corridorIndices.Count / 4);
        int placed = 0;
        for (int i = stride / 2; i < map.corridorIndices.Count && placed < 4; i += stride)
        {
            int idx = map.corridorIndices[i];
            if (idx < 0 || idx >= map.cells.Length) continue;
            if (map.cells[idx].kind != GridCellKind.Walkable || mainSet.Contains(idx)) continue;
            // 【2026-12-08 主人「离得近了就不要有事件」】Event 格专属出生 12 格保护。
            if (corridorKinds[placed % corridorKinds.Length] == GridCellKind.Event
                && TooCloseToSpawnForEvent(map, idx)) continue;
            PutPoint(map, idx, corridorKinds[placed % corridorKinds.Length]);
            placed++;
        }
    }

    /// <summary>
    /// 同侧上下广场之间的竖向通道：沿下广场所在列一路向上，末端 BFS 接进上广场。
    /// 🔴 只往 corridorIndices 追加岛内格，不改 kind / CanEnter / 主路 / 广场。
    /// </summary>
    static void AddVerticalLink(GridMapData map, int from, int to,
                                List<HashSet<int>> plazaSets, HashSet<int> mainSet)
    {
        int fc = from % map.cols, fr = from / map.cols;
        int tr = to / map.cols;
        int last = from;
        for (int r = fr - 1; r >= tr + 1; r--)
        {
            if (!IsIslandCell(map.chapterId, fc, r)) continue;
            int idx = map.Index(fc, r);
            if (mainSet.Contains(idx)) continue;
            bool inPlaza = false;
            for (int k = 0; k < plazaSets.Count; k++)
                if (plazaSets[k].Contains(idx)) { inPlaza = true; break; }
            if (inPlaza || map.cells[idx].groundKind == GridGroundKind.Void) continue;
            if (!map.corridorIndices.Contains(idx)) map.corridorIndices.Add(idx);
            last = idx;
        }
        // 竖路顶端接进上广场：列差较大时补一小段 BFS
        var seg = Route(map, last, to, new HashSet<int>());
        for (int s = 0; s < seg.Count; s++)
        {
            int idx = seg[s];
            if (idx == from || idx == to) continue;
            bool inPlaza = false;
            for (int k = 0; k < plazaSets.Count; k++)
                if (plazaSets[k].Contains(idx)) inPlaza = true;
            if (inPlaza || mainSet.Contains(idx)) continue;
            if (map.cells[idx].groundKind == GridGroundKind.Void) continue;
            if (!map.corridorIndices.Contains(idx)) map.corridorIndices.Add(idx);
        }
    }

    /// <summary>BFS 找 a→b 的可走路径（避让 forbid 里的格，b 除外）。</summary>
    static List<int> Route(GridMapData map, int a, int b, HashSet<int> forbid)
    {
        var result = new List<int>();
        if (a == b) { result.Add(a); return result; }
        int n = map.cells.Length;
        int[] prev = new int[n];
        for (int i = 0; i < n; i++) prev[i] = -2;
        var q = new Queue<int>();
        q.Enqueue(a); prev[a] = -1;
        bool found = false;
        while (q.Count > 0 && !found)
        {
            int cur = q.Dequeue();
            int cc = cur % map.cols, cr = cur / map.cols;
            for (int d = 0; d < 4; d++)
            {
                int nc = cc + DirCol[d], nr = cr + DirRow[d];
                if (!map.InBounds(nc, nr)) continue;
                int ni = map.Index(nc, nr);
                if (prev[ni] != -2) continue;
                if (forbid.Contains(ni) && ni != b) continue;
                // 通道只走岛内（Void 不挖）
                if (!IsIslandCell(map.chapterId, nc, nr)) continue;
                prev[ni] = cur;
                if (ni == b) { found = true; break; }
                q.Enqueue(ni);
            }
        }
        if (!found) return result;
        int x = b;
        while (x >= 0) { result.Add(x); x = prev[x]; }
        result.Reverse();
        return result;
    }

    /// <summary>把一格 Blocked 挖成 Walkable（岛外 Void 不动）。</summary>
    static void CarveIndex(GridMapData map, int idx)
    {
        if (idx < 0 || idx >= map.cells.Length) return;
        var cell = map.cells[idx];
        if (cell.kind != GridCellKind.Blocked || cell.groundKind == GridGroundKind.Void) return;
        cell.kind = GridCellKind.Walkable;
        map.cells[idx] = cell;
    }
}
