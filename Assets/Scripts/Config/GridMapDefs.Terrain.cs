using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 格子地图「铺地形表现」分片（方案 §2.9 / §2.9.1，2026-12-06 按区定地貌重设计）：
/// 地面按区分配（草 / 裸土 / 石板 + 区界过渡圈）+ 遮挡按区定围合风格（树 / 石 / 崖 / 水）+ 生成后自检。
/// 🔴 本分片只写 blockKind / groundKind / variant；绝不进 CanEnter，不改 kind / weather / visited。
/// 🔴 全部分布走 Generate 传入的 rnd（同 seed 同结果），所有循环带 guard 上限防死循环。
/// </summary>
public static partial class GridMapDefs
{
    // ─────────────────────────────────────────────────────────────
    // 地面：按区定地貌（2026-12-06 主人拍板重设计，替代旧「全图随机撒小斑块」）
    // 区内纯色不混；地面只在区界（与四邻可走格不同区）画一圈过渡块。
    // ─────────────────────────────────────────────────────────────

    /// <summary>
    /// 铺地面。【2026-12-06 重设计】每区一种主地面（regionOfCell → GroundOfRegion），
    /// 区内纯色；区界两侧各画一圈过渡块（草↔土 BareEdge / 土↔石 StoneEdge）。
    /// 🔴 主线 / 支路的通行性只由 kind 决定，本函数只写 groundKind，主线永不中断。
    /// </summary>
    static void PaintGround(GridMapData map, System.Random rnd)
    {
        int n = map.cells.Length;
        var region = DilateRegion(map);

        var ground = new GridGroundKind[n];
        for (int i = 0; i < n; i++)
        {
            if (map.cells[i].kind == GridCellKind.Blocked) { ground[i] = GridGroundKind.Grass; continue; }
            ground[i] = GroundOfRegion(region[i]);
        }

        // 区界过渡圈：与任一四邻可走格不同区 → 本格画过渡块（两侧各一圈，混合自然）
        for (int i = 0; i < n; i++)
        {
            if (map.cells[i].kind == GridCellKind.Blocked) continue;
            int c = i % map.cols, r = i / map.cols;
            for (int d = 0; d < 4; d++)
            {
                int nc = c + DirCol[d], nr = r + DirRow[d];
                if (!map.InBounds(nc, nr)) continue;
                int j = map.Index(nc, nr);
                if (map.cells[j].kind == GridCellKind.Blocked) continue;
                if (region[j] != region[i]) { ground[i] = EdgeGroundTowards(map, region, i, region[i]); break; }
            }
        }

        ApplyGroundKinds(map, ground, map.Index(map.startCol, map.startRow),
            map.Index(map.bossCol, map.bossRow));
    }

    /// <summary>过渡块取「两侧中偏硬的一侧」：邻区有石板 → StoneEdge；邻区有裸土 → BareEdge。</summary>
    static GridGroundKind EdgeGroundTowards(GridMapData map, int[] region, int i, int ownRegion)
    {
        bool nearStone = false, nearBare = false;
        int c = i % map.cols, r = i / map.cols;
        for (int d = 0; d < 4; d++)
        {
            int nc = c + DirCol[d], nr = r + DirRow[d];
            if (!map.InBounds(nc, nr)) continue;
            int j = map.Index(nc, nr);
            if (map.cells[j].kind == GridCellKind.Blocked || region[j] == ownRegion) continue;
            var g = GroundOfRegion(region[j]);
            if (g == GridGroundKind.Stone) nearStone = true;
            else if (g == GridGroundKind.Bare) nearBare = true;
        }
        return nearStone ? GridGroundKind.StoneEdge : GridGroundKind.BareEdge;
    }

    /// <summary>区号 → 主地面：0/1 草（营地/林地）、2 裸土（裂谷）、3+ 石板（遗迹/Boss）。</summary>
    static GridGroundKind GroundOfRegion(int region)
    {
        if (region <= 1) return GridGroundKind.Grass;
        if (region == 2) return GridGroundKind.Bare;
        return GridGroundKind.Stone;
    }

    /// <summary>
    /// 【2026-12-06】把区号膨胀到全图（含 Blocked 格）：从每个可走格向外 BFS，
    /// 阻挡格取最近可走格的区——外圈围合与边界带撒树石据此定风格。
    /// 区域形状天然不规则（沿主路拓扑的 BFS 斑块，非矩形）。🔴 纯表现，绝不进 CanEnter。
    /// </summary>
    static int[] DilateRegion(GridMapData map)
    {
        int n = map.cells.Length;
        var region = new int[n];
        for (int i = 0; i < n; i++) region[i] = -1;
        var queue = new Queue<int>();
        if (map.regionOfCell != null)
            for (int i = 0; i < n; i++)
                if (map.cells[i].kind != GridCellKind.Blocked && map.regionOfCell[i] >= 0)
                { region[i] = map.regionOfCell[i]; queue.Enqueue(i); }
        while (queue.Count > 0)
        {
            int cur = queue.Dequeue();
            int c = cur % map.cols, r = cur / map.cols;
            for (int d = 0; d < 4; d++)
            {
                int nc = c + DirCol[d], nr = r + DirRow[d];
                if (!map.InBounds(nc, nr)) continue;
                int ni = map.Index(nc, nr);
                if (region[ni] != -1) continue;
                region[ni] = region[cur];
                queue.Enqueue(ni);
            }
        }
        for (int i = 0; i < n; i++) if (region[i] < 0) region[i] = 0;
        return region;
    }

    /// <summary>【2026-12-06 弃用】旧「全图随机撒小斑块」生长器：PaintGround 已改按区定地貌，不再调用；保留备查。</summary>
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
    static void CollapseIsolatedGround(GridMapData map, int[] fam)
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
                if (same == 0) fam[i] = 0;
            }
        }
    }

    /// <summary>把算好的地面种类落地（起点/Boss 专属地面优先；过渡块已在 PaintGround 烘进 ground[]）。</summary>
    static void ApplyGroundKinds(GridMapData map, GridGroundKind[] ground, int start, int boss)
    {
        for (int i = 0; i < map.cells.Length; i++)
        {
            if (i == start) map.cells[i].groundKind = GridGroundKind.Entry;
            else if (i == boss) map.cells[i].groundKind = GridGroundKind.BossGate;
            else map.cells[i].groundKind = ground[i];
        }
    }

    /// <summary>任务链 / 营地 / 传送落位后的保护：主线格一律长草，再回退被主线截断的孤立土/石。</summary>
    static void ProtectMainlineGround(GridMapData map)
    {
        int start = map.Index(map.startCol, map.startRow), boss = map.Index(map.bossCol, map.bossRow);
        map.cells[start].groundKind = GridGroundKind.Entry;
        map.cells[boss].groundKind = GridGroundKind.BossGate;
        ClearToGrass(map, map.questIndices, start, boss);
        ClearToGrass(map, map.campIndices, start, boss);
        ClearToGrass(map, map.portalIndices, start, boss);

        // 回退被主线节点截断的孤立土/石：区内大块同族四邻 ≥1，按区定地貌后天然不受影响
        var fam = new int[map.cells.Length];
        for (int i = 0; i < fam.Length; i++)
        {
            var g = map.cells[i].groundKind;
            if (g == GridGroundKind.Bare || g == GridGroundKind.BareEdge) fam[i] = 1;
            else if (g == GridGroundKind.Stone || g == GridGroundKind.StoneEdge) fam[i] = 3;
        }
        CollapseIsolatedGround(map, fam);
        for (int i = 0; i < fam.Length; i++)
        {
            if (fam[i] != 0) continue;
            var g = map.cells[i].groundKind;
            if (g == GridGroundKind.Bare || g == GridGroundKind.BareEdge ||
                g == GridGroundKind.Stone || g == GridGroundKind.StoneEdge)
                map.cells[i].groundKind = GridGroundKind.Grass;
        }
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
    // 遮挡：按区定围合（外圈 1~3 格小段 + 边界带 2 圈内按区撒簇，深处留白）
    // ─────────────────────────────────────────────────────────────

    /// <summary>外圈一圈的格索引，按顶边→右边→底边→左边顺时针排列（切段用）。</summary>
    static List<int> BuildEdgeRing(GridMapData map)
    {
        var ring = new List<int>((map.cols + map.rows) * 2);
        for (int c = 0; c < map.cols; c++) ring.Add(map.Index(c, 0));
        for (int r = 1; r < map.rows; r++) ring.Add(map.Index(map.cols - 1, r));
        for (int c = map.cols - 2; c >= 0; c--) ring.Add(map.Index(c, map.rows - 1));
        for (int r = map.rows - 2; r >= 1; r--) ring.Add(map.Index(0, r));
        return ring;
    }

    static bool IsEdgeCell(GridMapData map, int idx)
    {
        int c = idx % map.cols, r = idx / map.cols;
        return c == 0 || c == map.cols - 1 || r == 0 || r == map.rows - 1;
    }

    /// <summary>
    /// 铺遮挡。【2026-12-06 重设计】按区定围合风格：草地区树围（森林主题）、裸土区石堆围、
    /// 遗迹区岩块围、Boss 区崖壁围；外圈仍切 1~3 格小段、段间留空档。
    /// 深处仍只撒边界带 2 圈（ComputeBlockBand），风格跟脚下地面配套，不再跨区掷骰子混种类。
    /// </summary>
    static void PaintBlocks(GridMapData map, System.Random rnd)
    {
        int n = map.cells.Length;
        var done = new bool[n];
        var ring = BuildEdgeRing(map);
        var region = DilateRegion(map);

        // 外圈：段池按该段所属区取（主围合 + 穿插变体 + None 留空档），相邻段不同类
        int poolCursor = rnd.Next(8);
        int ringIdx = 0;
        while (ringIdx < ring.Count)
        {
            int len = 1 + rnd.Next(3);   // 1~3 格一段
            var pool = EdgePoolOf(region[ring[ringIdx]]);
            GridBlockKind kind = (GridBlockKind)pool[poolCursor % pool.Length];
            poolCursor++;
            for (int k = 0; k < len && ringIdx < ring.Count; k++, ringIdx++)
            {
                int idx = ring[ringIdx];
                if (map.cells[idx].kind != GridCellKind.Blocked) continue; // 已被通路挖开
                var cell = map.cells[idx];
                cell.variant = (byte)rnd.Next(8);
                cell.blockKind = kind;
                map.cells[idx] = cell;
                done[idx] = true;
            }
        }

        // 偏右下的一小片连续平静水（只在草地区；统一 water_01，浪花 water_02 禁用）
        int waterLeft = 3 + rnd.Next(2);
        for (int q = 0; q < ring.Count && waterLeft > 0; q++)
        {
            int idx = ring[q];
            int c = idx % map.cols, r = idx / map.cols;
            if (c < map.cols * 2 / 3 || r < map.rows * 2 / 3) continue;
            if (region[idx] > 1) continue;   // 水洼只在草地区，不进土/石区
            if (map.cells[idx].kind != GridCellKind.Blocked) continue;
            var cell = map.cells[idx];
            cell.blockKind = GridBlockKind.Water;
            map.cells[idx] = cell;
            waterLeft--;
        }

        // 【2026-12-04 主人拍板】树石只做区域边界：装饰只画在可走区外 2 格边界带内，
        // 更深处一律 blockKind=None（安静暗地，不放装饰）——「里面不要全是树」。
        var band = ComputeBlockBand(map);
        for (int i = 0; i < n; i++)
        {
            if (done[i] || IsEdgeCell(map, i)) continue;
            if (map.cells[i].kind != GridCellKind.Blocked) continue;
            if (band[i] == 0) map.cells[i].blockKind = GridBlockKind.None;   // 深处留白
        }

        // 边界带内按区撒簇：风格 = BlockStyleOf(区)，簇尺寸 ≥2，不再跨区混掷
        for (int i = 0; i < n; i++)
        {
            if (done[i] || IsEdgeCell(map, i) || band[i] == 0) continue;
            if (map.cells[i].kind != GridCellKind.Blocked) continue;
            GridBlockKind kind = BlockStyleOf(region[i]);
            int size = kind == GridBlockKind.Tree ? 2 + rnd.Next(3) : 2 + rnd.Next(2);
            GrowBlock(map, rnd, i, kind, size, done);
        }
        NormalizeBlocks(map);
    }

    /// <summary>区号 → 围合主风格：0/1 树围（森林主题）、2 石堆围、3 岩块围、4 崖壁围。</summary>
    static GridBlockKind BlockStyleOf(int region)
    {
        if (region <= 1) return GridBlockKind.Tree;
        if (region == 2) return GridBlockKind.Rock;
        if (region == 3) return GridBlockKind.Rock;
        return GridBlockKind.Cliff;
    }

    /// <summary>外圈段池：按区定主围合 + 穿插变体 + None 留空档（森林章草地区 = 树主导）。</summary>
    static GridBlockKind[] EdgePoolOf(int region)
    {
        if (region <= 1)
            return new[] { GridBlockKind.Tree, GridBlockKind.Tree, GridBlockKind.Rock,
                          GridBlockKind.None, GridBlockKind.Tree, GridBlockKind.Cliff,
                          GridBlockKind.Tree, GridBlockKind.Rock };
        if (region == 2)
            return new[] { GridBlockKind.Rock, GridBlockKind.Cliff, GridBlockKind.Rock,
                          GridBlockKind.None, GridBlockKind.Rock, GridBlockKind.Tree,
                          GridBlockKind.Rock, GridBlockKind.Cliff };
        return new[] { GridBlockKind.Cliff, GridBlockKind.Rock, GridBlockKind.Cliff,
                       GridBlockKind.None, GridBlockKind.Cliff, GridBlockKind.Rock,
                       GridBlockKind.Cliff, GridBlockKind.Tree };
    }

    /// <summary>
    /// 【2026-12-04 边界带】多源 BFS：凡邻可走格的 Blocked 格 = 第 1 圈，再向外扩 1 圈。
    /// 返回 dist 数组：1~2 = 边界带（该撒树石），0 = 边界带外深处（留白不撒装饰）。
    /// 🔴 只影响选图，绝不进 CanEnter；同 seed 同结果。
    /// </summary>
    static int[] ComputeBlockBand(GridMapData map)
    {
        int n = map.cells.Length;
        var dist = new int[n];
        var queue = new Queue<int>();
        for (int i = 0; i < n; i++)
        {
            if (map.cells[i].kind != GridCellKind.Blocked) continue;
            if (HasWalkableNeighbour(map, i)) { dist[i] = 1; queue.Enqueue(i); }
        }
        while (queue.Count > 0)
        {
            int cur = queue.Dequeue();
            if (dist[cur] >= 2) continue;
            int c = cur % map.cols, r = cur / map.cols;
            for (int d = 0; d < 4; d++)
            {
                int nc = c + DirCol[d], nr = r + DirRow[d];
                if (!map.InBounds(nc, nr)) continue;
                int ni = map.Index(nc, nr);
                if (map.cells[ni].kind != GridCellKind.Blocked || dist[ni] != 0) continue;
                dist[ni] = dist[cur] + 1;
                queue.Enqueue(ni);
            }
        }
        return dist;
    }

    /// <summary>四邻有没有可走格（边界带第 1 圈的判据）。</summary>
    static bool HasWalkableNeighbour(GridMapData map, int idx)
    {
        int c = idx % map.cols, r = idx / map.cols;
        for (int d = 0; d < 4; d++)
        {
            int nc = c + DirCol[d], nr = r + DirRow[d];
            if (!map.InBounds(nc, nr)) continue;
            if (map.cells[map.Index(nc, nr)].kind != GridCellKind.Blocked) return true;
        }
        return false;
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
                // 边缘段是人工切好的 1~3 格短段，不走"树<3→石"的连通收敛，否则森林边会变石头边
                if (IsEdgeCell(map, i)) continue;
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
                // 【2026-12-06】按区定围合后不再跨风格收敛：只修「水洼太薄」，树/石大块是各区主风格
                if (kind == GridBlockKind.Water && comp.Count < 4) to = GridBlockKind.Tree;
                if (to == kind) continue;
                for (int k = 0; k < comp.Count; k++) { changed.Add(comp[k]); targets.Add(to); }
            }
            if (changed.Count == 0) break;
            for (int k = 0; k < changed.Count; k++) map.cells[changed[k]].blockKind = targets[k];
        }
    }

    /// <summary>
    /// 【2026-12-03 主人拍板】主路铺裸土地面：和两侧草地拉开对比，主干道一眼可辨。
    /// 🔴 用项目现有 bare 地块（零新增美术）；起点/Boss 保留专属地面；只改 groundKind/variant。
    /// </summary>
    static void PaintMainRoad(GridMapData map)
    {
        if (map == null || map.mainPathIndices == null) return;
        int start = map.Index(map.startCol, map.startRow);
        int boss = map.Index(map.bossCol, map.bossRow);
        for (int i = 0; i < map.mainPathIndices.Count; i++)
        {
            int idx = map.mainPathIndices[i];
            if (idx == start || idx == boss) continue;
            if (idx < 0 || idx >= map.cells.Length || map.cells[idx].kind == GridCellKind.Blocked) continue;
            var cell = map.cells[idx];
            cell.groundKind = GridGroundKind.Stone;   // 2026-12-07 主人拍板：石头主路（原 Bare 土路）
            cell.variant = (byte)(i % 3);             // stone_01~03 三变体
            map.cells[idx] = cell;
        }
    }

    /// <summary>
    /// 【2026-12-03 主人拍板】主路两侧 Blocked 格强制树/石，封成走廊，只留能走的路。
    /// 🔴 blockKind 只决定叠哪张遮挡图，绝不进 CanEnter；再往外一格也封，走廊壁有厚度。
    /// </summary>
    static void PaintCorridorBlocks(GridMapData map, System.Random rnd)
    {
        if (map == null || map.mainPathIndices == null) return;
        var done = new bool[map.cells.Length];
        for (int p = 0; p < map.mainPathIndices.Count; p++)
        {
            int idx = map.mainPathIndices[p];
            if (idx < 0 || idx >= map.cells.Length) continue;
            int col = idx % map.cols, row = idx / map.cols;
            for (int d = 0; d < 4; d++)
            {
                int nc = col + DirCol[d], nr = row + DirRow[d];
                if (!map.InBounds(nc, nr)) continue;
                int ni = map.Index(nc, nr);
                if (done[ni] || map.cells[ni].kind != GridCellKind.Blocked) continue;
                done[ni] = true;
                // 前两章树多、后面章石多；每格独立掷，避免一整面墙同一个样
                bool tree = rnd.Next(100) < (map.chapterId <= 2 ? 70 : 40);
                var cell = map.cells[ni];
                cell.blockKind = tree ? GridBlockKind.Tree : GridBlockKind.Rock;
                cell.variant = (byte)rnd.Next(8);
                map.cells[ni] = cell;

                for (int e = 0; e < 4; e++)
                {
                    int ec = nc + DirCol[e], er = nr + DirRow[e];
                    if (!map.InBounds(ec, er)) continue;
                    int ei = map.Index(ec, er);
                    if (done[ei] || map.cells[ei].kind != GridCellKind.Blocked) continue;
                    done[ei] = true;
                    var outer = map.cells[ei];
                    outer.blockKind = tree ? GridBlockKind.Tree : GridBlockKind.Rock;
                    outer.variant = (byte)rnd.Next(8);
                    map.cells[ei] = outer;
                }
            }
        }
    }

    // ─────────────────────────────────────────────────────────────
    // 生成后自检（不静默）
    // ─────────────────────────────────────────────────────────────

    /// <summary>
    /// 【2026-12-06】生成后自检（只报真错，不报设计内表现）：
    /// · blockKind=None：边缘是 EdgePoolOf 故意留的 §3.1 空档，深处是留白，两者都合法；
    /// · 非 Blocked 格 groundKind 必须合法；过渡块必须真邻异区可走格；
    /// · 区内地貌纯度：排除主路裸土 / 主线节点长草 / 回退草这三类合法覆写后再比对本区主地面。
    /// </summary>
    static void ValidateTerrain(GridMapData map)
    {
        int badGround = 0, badRegion = 0;
        var region = DilateRegion(map);
        // 合法覆写：PaintMainRoad 铺裸土主路、ProtectMainlineGround 把任务/营地/传送铺草。
        var exempt = new bool[map.cells.Length];
        MarkGroundExempt(map, exempt, map.mainPathIndices);
        MarkGroundExempt(map, exempt, map.questIndices);
        MarkGroundExempt(map, exempt, map.campIndices);
        MarkGroundExempt(map, exempt, map.portalIndices);

        for (int i = 0; i < map.cells.Length; i++)
        {
            var cell = map.cells[i];
            if (cell.kind == GridCellKind.Blocked) continue;   // None 空档 / 深处留白均合法

            int g = (int)cell.groundKind;
            if (g < (int)GridGroundKind.Grass || g > (int)GridGroundKind.BossGate) badGround++;
            if (g == (int)GridGroundKind.Entry || g == (int)GridGroundKind.BossGate) continue;
            if (g == (int)GridGroundKind.BareEdge || g == (int)GridGroundKind.StoneEdge)
            {
                // 过渡块必须真的邻着异区可走格（防误标）
                int c = i % map.cols, r = i / map.cols;
                bool bordersOther = false;
                for (int d = 0; d < 4; d++)
                {
                    int nc = c + DirCol[d], nr = r + DirRow[d];
                    if (!map.InBounds(nc, nr)) continue;
                    int j = map.Index(nc, nr);
                    if (map.cells[j].kind == GridCellKind.Blocked) continue;
                    if (region[j] != region[i]) { bordersOther = true; break; }
                }
                if (!bordersOther) badRegion++;
                continue;
            }
            // 草是通用底图：主线覆写与孤立块回退都会把任意区的格铺草，不算地貌污染
            if (exempt[i] || cell.groundKind == GridGroundKind.Grass) continue;
            if (cell.groundKind != GroundOfRegion(region[i])) badRegion++;
        }
        if (badGround > 0)
            Debug.LogError("[GridMapDefs] 地形自检失败：非法地面种类 " + badGround + " 格");
        if (badRegion > 0)
            Debug.LogError("[GridMapDefs] 地形自检失败：区内地貌纯度 " + badRegion + " 格（地面与所属区主地面不符）");
    }

    /// <summary>把一索引表标记为「地面合法覆写」，不进按区纯色自检。</summary>
    static void MarkGroundExempt(GridMapData map, bool[] exempt, List<int> indices)
    {
        if (indices == null) return;
        for (int i = 0; i < indices.Count; i++)
        {
            int idx = indices[i];
            if (idx >= 0 && idx < exempt.Length) exempt[idx] = true;
        }
    }

    /// <summary>
    /// 布局自检（2026-12-03 自检新增）：从起点 BFS，任务节点 / 营地 / 传送 / Boss 必须全可达；
    /// 生成期就把断链暴露出来，不要等玩家走进死胡同才发现。
    /// </summary>
    static void ValidateLayout(GridMapData map)
    {
        if (map == null || map.cells == null || map.cells.Length == 0) return;
        var seen = new bool[map.cells.Length];
        var queue = new Queue<int>();
        int start = map.Index(map.startCol, map.startRow);
        queue.Enqueue(start);
        seen[start] = true;
        while (queue.Count > 0)
        {
            int cur = queue.Dequeue();
            int c = cur % map.cols, r = cur / map.cols;
            for (int d = 0; d < 4; d++)
            {
                int nc = c + DirCol[d], nr = r + DirRow[d];
                if (!map.InBounds(nc, nr)) continue;
                int ni = map.Index(nc, nr);
                if (seen[ni] || !map.CanEnter(nc, nr)) continue;
                seen[ni] = true;
                queue.Enqueue(ni);
            }
        }
        CheckReachable(map, seen, map.questIndices, "任务节点");
        CheckReachable(map, seen, map.campIndices, "营地");
        CheckReachable(map, seen, map.portalIndices, "传送点");
        // 【2026-12-07 主人「验证路线是否可以正常到达各个探索区域」】
        // 广场中心也必须从起点可达，生成期就报断链，不等玩家走进死胡同。
        CheckReachable(map, seen, map.plazaCenters, "探索广场");
        int boss = map.Index(map.bossCol, map.bossRow);
        if (!seen[boss]) Debug.LogError("[GridMapDefs] 布局自检失败：Boss 不可达");
    }

    static void CheckReachable(GridMapData map, bool[] seen, List<int> indices, string label)
    {
        for (int i = 0; i < indices.Count; i++)
        {
            int idx = indices[i];
            if (idx >= 0 && idx < seen.Length && seen[idx]) continue;
            Debug.LogError("[GridMapDefs] 布局自检失败：" + label + "不可达 cell=" + idx);
        }
    }
}
