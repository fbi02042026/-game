using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 格子地图「区域斑块」分片（2026-12-04 主人拍板）：
/// 细支路之外长出 3×3~4×4 的林间空地，制造「一块块可探索区域」。
/// <para>🔴 只挖 Blocked、遇已有路就停 → 整张图仍是树拓扑，绝不成环，
/// 必经门卫照旧绕不开（CarveMainPath / CarveOneBranch 的口径不变）。</para>
/// <para>🔴 同 seed 同结果：所有随机走 Generate 传入的 rnd；循环带 guard 上限防死循环。</para>
/// </summary>
public static partial class GridMapDefs
{
    /// <summary>
    /// 【2026-12-04 主人拍板「留出一块块可探索的区域才有意思」】
    /// 从随机一个可走格出发，向四周的 Blocked 格扩出一块空地：
    /// 30% 概率成 4×4 空地，否则 3×3；frontier 随机取，挖满或没得挖就停。
    /// 🔴 空地只是「挖开」，不种任务/战斗/事件（那些各有落位步骤），这里只动 kind。
    /// </summary>
    static void CarveOneClearing(GridMapData map, System.Random rnd)
    {
        int n = map.cells.Length;
        var starts = new List<int>();
        for (int i = 0; i < n; i++)
            if (map.cells[i].kind == GridCellKind.Walkable) starts.Add(i);
        if (starts.Count == 0) return;

        int pick = starts[rnd.Next(starts.Count)];
        int col = pick % map.cols, row = pick / map.cols;

        int side = rnd.Next(100) < 30 ? 4 : 3;   // 3×3 为主，偶尔 4×4
        var cells = new List<int> { pick };
        Carve(map, col, row);

        int guard = 0;
        while (cells.Count < side * side && guard++ < n)
        {
            var frontier = new List<int>();
            for (int q = 0; q < cells.Count; q++)
            {
                int c = cells[q] % map.cols, r = cells[q] / map.cols;
                for (int d = 0; d < 4; d++)
                {
                    int nc = c + DirCol[d], nr = r + DirRow[d];
                    if (!map.InBounds(nc, nr)) continue;
                    int ni = map.Index(nc, nr);
                    if (map.cells[ni].kind == GridCellKind.Blocked && !frontier.Contains(ni))
                        frontier.Add(ni);
                }
            }
            if (frontier.Count == 0) break;
            int next = frontier[rnd.Next(frontier.Count)];
            cells.Add(next);
            Carve(map, next % map.cols, next / map.cols);
        }
    }

    /// <summary>
    /// 【2026-12-04 B 方案】按主路路线切区：盆地、小路一律算「区域」，区号 = 该格最近的主路锚点
    /// 在主路上的推进进度 t（0 起点 → 1 Boss）→ RegionOfProgress 五区。
    /// <para>🔴 区域不全是盘底：挂在主路上的小路、末端死胡同同样有区号，任务配额 / 战斗配额 /
    /// 死胡同类型 / 事件内容全按它分区内落位（grid_map_region.csv 的 5 行口径不变）。</para>
    /// <para>多源 BFS：主路每格都是源，第一次访问即最近锚点（树拓扑下唯一最近，无并列歧义）。</para>
    /// </summary>
    internal static void BuildRouteRegions(GridMapData map)
    {
        int n = map.cells.Length;
        map.regionOfCell = new int[n];
        for (int i = 0; i < n; i++) map.regionOfCell[i] = -1;

        if (map.mainPathIndices == null || map.mainPathIndices.Count == 0) return;
        int pathLen = Mathf.Max(1, map.mainPathIndices.Count - 1);

        var anchor = new int[n];          // 最近主路锚点格索引
        var visited = new bool[n];
        var queue = new Queue<int>();
        for (int p = 0; p < map.mainPathIndices.Count; p++)
        {
            int a = map.mainPathIndices[p];
            anchor[a] = a;
            visited[a] = true;
            map.regionOfCell[a] = RegionOfProgress(p / (float)pathLen);
            queue.Enqueue(a);
        }
        while (queue.Count > 0)
        {
            int cur = queue.Dequeue();
            int c = cur % map.cols, r = cur / map.cols;
            for (int d = 0; d < 4; d++)
            {
                int nc = c + DirCol[d], nr = r + DirRow[d];
                if (!map.InBounds(nc, nr)) continue;
                int ni = map.Index(nc, nr);
                if (map.cells[ni].kind == GridCellKind.Blocked || visited[ni]) continue;
                visited[ni] = true;
                anchor[ni] = anchor[cur];
                map.regionOfCell[ni] = RegionOfProgress(IndexOfAnchor(map, anchor[ni]) / (float)pathLen);
                queue.Enqueue(ni);
            }
        }
    }

    /// <summary>主路锚点格索引 → 在 mainPathIndices 里的位次（线性扫，主路 ~百格，开销可忽略）。</summary>
    static int IndexOfAnchor(GridMapData map, int anchorCell)
    {
        for (int p = 0; p < map.mainPathIndices.Count; p++)
            if (map.mainPathIndices[p] == anchorCell) return p;
        return 0;
    }
}
