using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 格子地图「区域」分片（2026-12-04 主人拍板）：
/// 按主路路线切区（盆地、小路、死胡同都有区号），任务/战斗/事件配额全按区落位。
/// <para>🔴 只读格子状态填区号，不动 kind；生成期钩子为 null 不影响，换章重建一份。</para>
/// <para>🔴 同 seed 同结果：所有随机走 Generate 传入的 rnd；切区是确定性 BFS。</para>
/// </summary>
public static partial class GridMapDefs
{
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
