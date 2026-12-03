using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 格子地图「铺地形表现」分片（方案 §2.9 / §2.9.1）：
/// 地面三件套（草 / 土 / 石 + 过渡圈）+ 遮挡四件套（崖 / 水 / 树 / 石）+ 生成后自检。
/// 🔴 本分片只写 blockKind / groundKind / variant；绝不进 CanEnter，不改 kind / weather / visited。
/// 🔴 全部分布走 Generate 传入的 rnd（同 seed 同结果），所有循环带 guard 上限防死循环。
/// </summary>
public static partial class GridMapDefs
{
    // ─────────────────────────────────────────────────────────────
    // 地面：草为底，土/石成片 + 外圈过渡，主线格留草
    // ─────────────────────────────────────────────────────────────

    /// <summary>
    /// 铺地面。fam：0=草/保留，1/2=两片土，3/4=两片石；edge 标记过渡块。
    /// 硬规则：成片（孤立回退草）、两块地貌隔 ≥3 格、主线格永远草、过渡只在非草↔草交界。
    /// </summary>
    static void PaintGround(GridMapData map, System.Random rnd)
    {
        int n = map.cells.Length;
        // fam 用不同 ID 区分每片地貌：1/2=两片土，3=Boss 前广场，4=中段遗迹
        var fam = new int[n];
        var edge = new bool[n];
        var keep = new bool[n];   // 任务 / 营地 / 传送 / 起点 / Boss

        keep[map.Index(map.startCol, map.startRow)] = true;
        keep[map.Index(map.bossCol, map.bossRow)] = true;
        for (int i = 0; i < map.questIndices.Count; i++) keep[map.questIndices[i]] = true;
        for (int i = 0; i < map.campIndices.Count; i++) keep[map.campIndices[i]] = true;
        for (int i = 0; i < map.portalIndices.Count; i++) keep[map.portalIndices[i]] = true;

        // Boss 门前 2 行×5 列石板（只铺可走且非主线格）
        for (int r = 1; r <= 2 && r < map.rows - 1; r++)
        {
            for (int c = map.bossCol - 2; c <= map.bossCol + 2; c++)
            {
                if (!map.InBounds(c, r)) continue;
                int i = map.Index(c, r);
                if (map.cells[i].kind != GridCellKind.Blocked && !keep[i]) fam[i] = 3;
            }
        }

        // 中段小遗迹 1 处 + 土块 2 处，每片 3~5 格
        GrowGround(map, rnd, fam, keep, 4, map.rows / 2, 4);
        GrowGround(map, rnd, fam, keep, 1, -1, 4);
        GrowGround(map, rnd, fam, keep, 2, -1, 4);

        // 外圈过渡：只对原始核心铺 1 圈（快照 core，避免新过渡块再长过渡块）
        var cores = new List<int>();
        for (int i = 0; i < n; i++) if (fam[i] != 0) cores.Add(i);
        for (int q = 0; q < cores.Count; q++)
        {
            int i = cores[q];
            int c = i % map.cols, r = i / map.cols;
            for (int d = 0; d < 4; d++)
            {
                int nc = c + DirCol[d], nr = r + DirRow[d];
                if (!map.InBounds(nc, nr)) continue;
                int j = map.Index(nc, nr);
                if (keep[j] || fam[j] != 0 || map.cells[j].kind == GridCellKind.Blocked) continue;
                bool boundary = false;
                for (int k = 0; k < 4; k++)
                {
                    int ac = nc + DirCol[k], ar = nr + DirRow[k];
                    if (!map.InBounds(ac, ar)) continue;
                    int t = map.Index(ac, ar);
                    if (fam[t] != 0 && fam[t] != fam[i]) { boundary = false; break; } // 两块纯土之间不夹过渡
                    if (fam[t] == 0) boundary = true;
                }
                if (boundary) { fam[j] = fam[i]; edge[j] = true; }
            }
        }

        CollapseIsolatedGround(map, fam, edge);
        ApplyGroundKinds(map, fam, edge, map.Index(map.startCol, map.startRow),
            map.Index(map.bossCol, map.bossRow));
    }

    /// <summary>挑中心 + 四邻生长一片地面核心，异族核心 Chebyshev 距离 ≥4（即至少隔 3 格）。</summary>
    static void GrowGround(GridMapData map, System.Random rnd, int[] fam, bool[] keep, int f, int preferRow, int size)
    {
        int n = map.cells.Length, seed = -1, guard = 0;
        while (seed < 0 && guard++ < n * 4)
        {
            int c = 1 + rnd.Next(Math.Max(1, map.cols - 2));
            int r = preferRow < 0 ? 1 + rnd.Next(Math.Max(1, map.rows - 2))
                                  : Clamp(preferRow + rnd.Next(3) - 1, 1, map.rows - 2);
            int i = map.Index(c, r);
            if (map.cells[i].kind == GridCellKind.Blocked || keep[i] || fam[i] != 0) continue;
            if (FarFromOtherFamily(map, fam, f, c, r)) seed = i;
        }
        if (seed < 0) return;

        var cells = new List<int> { seed };
        fam[seed] = f;
        guard = 0;
        while (cells.Count < size && guard++ < n)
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
                    if (map.cells[ni].kind == GridCellKind.Blocked || keep[ni] || fam[ni] != 0) continue;
                    if (FarFromOtherFamily(map, fam, f, nc, nr) && !frontier.Contains(ni)) frontier.Add(ni);
                }
            }
            if (frontier.Count == 0) break;
            int pick = frontier[rnd.Next(frontier.Count)];
            cells.Add(pick);
            fam[pick] = f;
        }
    }

    static bool FarFromOtherFamily(GridMapData map, int[] fam, int f, int col, int row)
    {
        for (int i = 0; i < fam.Length; i++)
        {
            if (fam[i] == 0 || fam[i] == f) continue;
            int d = Math.Max(Math.Abs(i % map.cols - col), Math.Abs(i / map.cols - row));
            if (d < 4) return false;
        }
        return true;
    }

    /// <summary>四邻无同类的土/石格回退草地（跑 2 遍，处理连锁孤立）。</summary>
    static void CollapseIsolatedGround(GridMapData map, int[] fam, bool[] edge)
    {
        int n = map.cells.Length;
        for (int pass = 0; pass < 2; pass++)
        {
            for (int i = 0; i < n; i++)
            {
                if (fam[i] == 0) continue;
                int c = i % map.cols, r = i / map.cols, same = 0;
                for (int d = 0; d < 4; d++)
                {
                    int nc = c + DirCol[d], nr = r + DirRow[d];
                    if (map.InBounds(nc, nr) && fam[map.Index(nc, nr)] == fam[i]) same++;
                }
                if (same == 0) { fam[i] = 0; edge[i] = false; }
            }
        }
    }

    static void ApplyGroundKinds(GridMapData map, int[] fam, bool[] edge, int start, int boss)
    {
        for (int i = 0; i < map.cells.Length; i++)
        {
            if (i == start) map.cells[i].groundKind = GridGroundKind.Entry;
            else if (i == boss) map.cells[i].groundKind = GridGroundKind.BossGate;
            else if (fam[i] == 1 || fam[i] == 2) map.cells[i].groundKind = edge[i] ? GridGroundKind.BareEdge : GridGroundKind.Bare;
            else if (fam[i] == 3 || fam[i] == 4) map.cells[i].groundKind = edge[i] ? GridGroundKind.StoneEdge : GridGroundKind.Stone;
        }
    }

    /// <summary>任务链 / 营地 / 传送落位后的保护：主线格一律长草，再回退被截断的孤立土/石。</summary>
    static void ProtectMainlineGround(GridMapData map)
    {
        int start = map.Index(map.startCol, map.startRow), boss = map.Index(map.bossCol, map.bossRow);
        map.cells[start].groundKind = GridGroundKind.Entry;
        map.cells[boss].groundKind = GridGroundKind.BossGate;
        ClearToGrass(map, map.questIndices, start, boss);
        ClearToGrass(map, map.campIndices, start, boss);
        ClearToGrass(map, map.portalIndices, start, boss);

        var fam = new int[map.cells.Length];
        var edge = new bool[map.cells.Length];
        for (int i = 0; i < fam.Length; i++)
        {
            var g = map.cells[i].groundKind;
            if (g == GridGroundKind.Bare || g == GridGroundKind.BareEdge) fam[i] = 1;
            else if (g == GridGroundKind.Stone || g == GridGroundKind.StoneEdge) fam[i] = 3;
            edge[i] = g == GridGroundKind.BareEdge || g == GridGroundKind.StoneEdge;
        }
        CollapseIsolatedGround(map, fam, edge);
        ApplyGroundKinds(map, fam, edge, start, boss);
    }

    static void ClearToGrass(GridMapData map, List<int> indices, int start, int boss)
    {
        for (int i = 0; i < indices.Count; i++)
        {
            int idx = indices[i];
            if (idx == start || idx == boss) continue;
            map.cells[idx].groundKind = GridGroundKind.Grass;
        }
    }

    // ─────────────────────────────────────────────────────────────
    // 遮挡：外圈悬崖 + 内圈水/树/石连通块
    // ─────────────────────────────────────────────────────────────

    /// <summary>
    /// 铺遮挡。外圈整圈 Cliff（等距菱形岛四角天然锯齿）；内部 Blocked 按种子生长：
    /// Water 连通 ≥4、Tree ≥3、Rock ≤2；variant 也在这里给 Blocked 格补齐，供 UI 选变体。
    /// </summary>
    static void PaintBlocks(GridMapData map, System.Random rnd)
    {
        int n = map.cells.Length;
        var done = new bool[n];
        for (int i = 0; i < n; i++)
        {
            if (map.cells[i].kind != GridCellKind.Blocked) continue;
            var cell = map.cells[i];
            cell.variant = (byte)rnd.Next(8);
            int c = i % map.cols, r = i / map.cols;
            if (c == 0 || c == map.cols - 1 || r == 0 || r == map.rows - 1)
            {
                cell.blockKind = GridBlockKind.Cliff;
                done[i] = true;
            }
            map.cells[i] = cell;
        }

        for (int i = 0; i < n; i++)
        {
            if (done[i] || map.cells[i].kind != GridCellKind.Blocked) continue;
            int roll = rnd.Next(100);
            GridBlockKind kind = roll < 30 ? GridBlockKind.Water
                               : roll < 70 ? GridBlockKind.Tree : GridBlockKind.Rock;
            int size = kind == GridBlockKind.Water ? 4 + rnd.Next(3)
                     : kind == GridBlockKind.Tree ? 3 + rnd.Next(4) : 1 + rnd.Next(2);
            GrowBlock(map, rnd, i, kind, size, done);
        }
        NormalizeBlocks(map);
    }

    /// <summary>从种子沿四邻长一块同类遮挡，frontier 每次随机取，guard 保证终止。</summary>
    static void GrowBlock(GridMapData map, System.Random rnd, int seed, GridBlockKind kind, int size, bool[] done)
    {
        var cells = new List<int> { seed };
        done[seed] = true;
        map.cells[seed].blockKind = kind;
        int guard = 0;
        while (cells.Count < size && guard++ < map.cells.Length)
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
                    if (done[ni] || map.cells[ni].kind != GridCellKind.Blocked) continue;
                    if (!frontier.Contains(ni)) frontier.Add(ni);
                }
            }
            if (frontier.Count == 0) break;
            int pick = frontier[rnd.Next(frontier.Count)];
            cells.Add(pick);
            done[pick] = true;
            map.cells[pick].blockKind = kind;
        }
    }

    /// <summary>收敛连通块规则：Water&lt;4→Tree、Tree&lt;3→Rock、Rock&gt;2→Tree，最多 3 轮。</summary>
    static void NormalizeBlocks(GridMapData map)
    {
        int n = map.cells.Length;
        var visit = new bool[n];
        var changed = new List<int>();
        var targets = new List<GridBlockKind>();
        for (int pass = 0; pass < 3; pass++)
        {
            changed.Clear();
            targets.Clear();
            Array.Clear(visit, 0, n);
            for (int i = 0; i < n; i++)
            {
                if (visit[i] || map.cells[i].kind != GridCellKind.Blocked) continue;
                var kind = map.cells[i].blockKind;
                if (kind == GridBlockKind.None || kind == GridBlockKind.Cliff) continue;

                var comp = new List<int>();
                var queue = new Queue<int>();
                queue.Enqueue(i);
                visit[i] = true;
                while (queue.Count > 0)
                {
                    int cur = queue.Dequeue();
                    comp.Add(cur);
                    int c = cur % map.cols, r = cur / map.cols;
                    for (int d = 0; d < 4; d++)
                    {
                        int nc = c + DirCol[d], nr = r + DirRow[d];
                        if (!map.InBounds(nc, nr)) continue;
                        int ni = map.Index(nc, nr);
                        if (visit[ni] || map.cells[ni].kind != GridCellKind.Blocked || map.cells[ni].blockKind != kind) continue;
                        visit[ni] = true;
                        queue.Enqueue(ni);
                    }
                }

                GridBlockKind to = kind;
                if (kind == GridBlockKind.Water && comp.Count < 4) to = GridBlockKind.Tree;
                else if (kind == GridBlockKind.Tree && comp.Count < 3) to = GridBlockKind.Rock;
                else if (kind == GridBlockKind.Rock && comp.Count > 2) to = GridBlockKind.Tree;
                if (to == kind) continue;
                for (int k = 0; k < comp.Count; k++) { changed.Add(comp[k]); targets.Add(to); }
            }
            if (changed.Count == 0) break;
            for (int k = 0; k < changed.Count; k++) map.cells[changed[k]].blockKind = targets[k];
        }
    }

    // ─────────────────────────────────────────────────────────────
    // 生成后自检（不静默）
    // ─────────────────────────────────────────────────────────────

    /// <summary>
    /// 每个 Blocked 格必须有 blockKind；每个非 Blocked 格 groundKind 必须合法；
    /// 草地占比（含 Blocked 格底图，铺图规范 §2.9.1 的 70% 口径）&lt;65% 打 Warning。
    /// </summary>
    static void ValidateTerrain(GridMapData map)
    {
        int blocked = 0, blockedWithKind = 0, grass = 0, badGround = 0;
        for (int i = 0; i < map.cells.Length; i++)
        {
            var cell = map.cells[i];
            if (cell.kind == GridCellKind.Blocked)
            {
                blocked++;
                if (cell.blockKind != GridBlockKind.None) blockedWithKind++;
            }
            else
            {
                int g = (int)cell.groundKind;
                if (g < (int)GridGroundKind.Grass || g > (int)GridGroundKind.BossGate) badGround++;
            }
            if (cell.groundKind == GridGroundKind.Grass) grass++;
        }
        if (blockedWithKind != blocked)
            Debug.LogError("[GridMapDefs] 地形自检失败：Blocked 格缺遮挡种类 " + (blocked - blockedWithKind) + "/" + blocked);
        if (badGround > 0)
            Debug.LogError("[GridMapDefs] 地形自检失败：非法地面种类 " + badGround + " 格");
        int pct = map.cells.Length > 0 ? grass * 100 / map.cells.Length : 0;
        if (pct < 65)
            Debug.LogWarning("[GridMapDefs] 草地占比 " + pct + "% < 65%，请检查铺图参数");
    }
}
