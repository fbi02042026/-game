using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 格子地图「主线断链修复」分片（2026-12-07 v8）：
/// <para>岛形位图向上收窄、且部分行内有空洞，主线按行插值时会出现斜跳
/// （例：上一行 col=6，下一行岛内从 col=7 起）→ 主线自身断裂，Boss 不可达。</para>
/// <para>做法：主线挖完后从起点 BFS 已挖可走格，找出未连通的主线格，用 BFS 在岛内补一条最短连接，
/// 沿途 Blocked→Walkable，并把补格插进 path 的锚点之后（保证 path 顺序仍连续）。</para>
/// <para>🔴 只在有岛形位图的章跑；只改 Blocked→Walkable 与 path 列表，不碰锚点/内容/CanEnter/预制体/表。</para>
/// </summary>
public static partial class GridMapDefs
{
    internal static void RepairMainPath(GridMapData map, List<int> path)
    {
        if (map == null || path == null || path.Count < 2 || !HasOutline(map.chapterId)) return;

        int n = map.cells.Length;
        int start = map.Index(map.startCol, map.startRow);
        for (int guard = 0; guard < 64; guard++)
        {
            bool[] seen = new bool[n];
            var queue = new Queue<int>();
            seen[start] = true;
            queue.Enqueue(start);
            while (queue.Count > 0)
            {
                int cur = queue.Dequeue();
                int c = cur % map.cols, r = cur / map.cols;
                for (int d = 0; d < 4; d++)
                {
                    int nc = c + DirCol[d], nr = r + DirRow[d];
                    if (!map.InBounds(nc, nr)) continue;
                    int ni = map.Index(nc, nr);
                    if (seen[ni]) continue;
                    if (!IsIslandCell(map.chapterId, nc, nr)) continue;
                    if (map.cells[ni].kind == GridCellKind.Blocked) continue;
                    seen[ni] = true;
                    queue.Enqueue(ni);
                }
            }

            // 找第一处未连通的主线格
            int brokenPos = -1;
            for (int i = 0; i < path.Count; i++)
            {
                int idx = path[i];
                if (idx >= 0 && idx < n && !seen[idx]) { brokenPos = i; break; }
            }
            if (brokenPos < 0) break;

            int broken = path[brokenPos];
            int bc = broken % map.cols, br = broken / map.cols;
            int anchorPos = -1, anchorDist = int.MaxValue;
            for (int i = 0; i < path.Count; i++)
            {
                int idx = path[i];
                if (idx < 0 || idx >= n || !seen[idx]) continue;
                int dist = Math.Abs(idx % map.cols - bc) + Math.Abs(idx / map.cols - br);
                if (dist < anchorDist) { anchorDist = dist; anchorPos = i; }
            }
            if (anchorPos < 0) break;

            // 在岛内（含未挖格）BFS 一条 anchor → broken 的连接
            int anchor = path[anchorPos];
            int[] prev = new int[n];
            for (int i = 0; i < n; i++) prev[i] = -2;
            var q2 = new Queue<int>();
            prev[anchor] = -1;
            q2.Enqueue(anchor);
            bool found = false;
            while (q2.Count > 0 && !found)
            {
                int cur = q2.Dequeue();
                int c = cur % map.cols, r = cur / map.cols;
                for (int d = 0; d < 4; d++)
                {
                    int nc = c + DirCol[d], nr = r + DirRow[d];
                    if (!map.InBounds(nc, nr)) continue;
                    int ni = map.Index(nc, nr);
                    if (prev[ni] != -2) continue;
                    if (!IsIslandCell(map.chapterId, nc, nr)) continue;
                    prev[ni] = cur;
                    if (ni == broken) { found = true; break; }
                    q2.Enqueue(ni);
                }
            }
            if (!found) break;

            var chain = new List<int>();
            int x = broken;
            while (x >= 0) { chain.Add(x); x = prev[x]; }
            chain.Reverse();

            int insertAt = anchorPos + 1;
            for (int i = 1; i < chain.Count; i++)
            {
                int idx = chain[i];
                var cell = map.cells[idx];
                if (cell.kind == GridCellKind.Blocked) cell.kind = GridCellKind.Walkable;
                map.cells[idx] = cell;
                if (!path.Contains(idx)) path.Insert(insertAt++, idx);
            }
        }

        // 同步回 data（BuildQuestChain / 罗盘 / 主路铺图都读这一份）
        map.mainPathIndices.Clear();
        map.mainPathIndices.AddRange(path);
    }
}
