using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 格子地图的数据定义与生成器（第一章起）。
///
/// 设计口径（主人 2026-12-01 拍板，详见 Docs/《格子地图玩法》_待办任务清单.md）：
/// - 一章 = 一张开放格子图，规模走 <see cref="SpecOf"/>，第一章 12×10≈120 格，越往后越大；
/// - 锚点钉死不随机：起点=底行中间、Boss=顶行中间、营地=起点 + 1/3 + 2/3 处；
/// - 任务链按地图分区与剧情编排，不受原 10 关结构约束；
/// - 战斗格占 30–40%，普通格是大头；普通怪不显示、走格随机遇（本文件只提供概率，不掷）；
/// - 迷雾/昼夜只影响表现，不进通行判定（本文件不掺和）。
///
/// 🔴 只做数据与生成，不碰战斗、不碰 UI、不碰存档。
/// </summary>
public enum GridCellKind
{
    /// <summary>普通可行走格（走上去只扣体力，可能随机遇怪）</summary>
    Walkable = 0,
    /// <summary>可选战斗格（看得见，可绕开，打了有奖励）</summary>
    BattleOptional = 1,
    /// <summary>必要战斗格（任务链必经，打赢才放行）</summary>
    BattleRequired = 2,
    /// <summary>精英格（看得见，可绕，高奖励）</summary>
    Elite = 3,
    /// <summary>章节终点 Boss</summary>
    Boss = 4,
    /// <summary>商店</summary>
    Shop = 5,
    /// <summary>休息点（回少量体力）</summary>
    Rest = 6,
    /// <summary>营地（回满体力 + 存档 + 过夜）</summary>
    Camp = 7,
    /// <summary>传送点（已探索互跳）</summary>
    Portal = 8,
    /// <summary>剧情 / 任务节点</summary>
    Story = 9,
    /// <summary>随机事件</summary>
    Event = 10,
    /// <summary>宝箱</summary>
    Chest = 11,
    /// <summary>赌格</summary>
    Gamble = 12,
    /// <summary>被侵蚀的危险格</summary>
    Corrupt = 13,
    /// <summary>不可通行（水、悬崖、地图外）</summary>
    Blocked = 14,
}

/// <summary>格子天气（Clear/Rain/Snow 与项目已有 WeatherType 对齐，另加阴与雾）。</summary>
public enum GridWeather
{
    Clear = 0,
    Rain = 1,
    Snow = 2,
    /// <summary>阴天：纯氛围，无战斗影响</summary>
    Overcast = 3,
    /// <summary>雾：格子图视野半径 -1</summary>
    Fog = 4,
}

/// <summary>遮挡物种类（树/岩/水/崖）。🔴 只决定叠哪张遮挡图，绝不参与通行判定。</summary>
public enum GridBlockKind
{
    None = 0,
    Tree = 1,
    Rock = 2,
    Water = 3,
    Cliff = 4,
}

/// <summary>地面种类（BareEdge/StoneEdge 为草↔非草过渡块）。🔴 只决定铺哪张地面图。</summary>
public enum GridGroundKind
{
    Grass = 0,
    Bare = 1,
    Stone = 2,
    BareEdge = 3,
    StoneEdge = 4,
    Entry = 5,
    BossGate = 6,
}

/// <summary>地图上的一个格子。刻意做成 struct，120 格一张图不必担心分配。</summary>
public struct GridCell
{
    public GridCellKind kind;
    public GridWeather weather;
    /// <summary>遮挡物种类：只影响选图；通行仍只看 kind != Blocked。</summary>
    public GridBlockKind blockKind;
    /// <summary>地面种类：只影响选图；全部地面都可走。</summary>
    public GridGroundKind groundKind;
    /// <summary>玩家是否走过（用于"已探索"判定，迷雾渲染读它）</summary>
    public bool visited;
    /// <summary>是否已消耗：宝箱开了 / 可选战斗打完了 / 赌格玩过了 —— 重进不再给奖励</summary>
    public bool consumed;
    /// <summary>贴图变体序号（底块随机挑图用，纯表现）</summary>
    public byte variant;
}

/// <summary>每章的规模参数（后续接 grid_map.csv，现在先内置）。</summary>
public struct ChapterGridSpec
{
    public int cols;
    public int rows;
    /// <summary>任务链节点数（含 Boss）</summary>
    public int questNodes;
    /// <summary>战斗格目标占比（0.30–0.40）</summary>
    public float battleRatio;
    /// <summary>天气块边长（3 = 3×3 一片同天气）</summary>
    public int weatherBlock;
    /// <summary>普通格基础遇敌概率（夜晚会乘系数，见 §2.7）</summary>
    public float encounterChance;
    /// <summary>起始探索体力（按玩家等级另算的部分由体力侧负责，这里只给基线）</summary>
    public int staminaBudget;
}

/// <summary>一张生成好的格子地图（纯数据，可序列化）。</summary>
public class GridMapData
{
    public int chapterId;
    public int seed;
    public int cols;
    public int rows;
    /// <summary>行优先：index = row * cols + col</summary>
    public GridCell[] cells;

    public int startCol;
    public int startRow;
    public int bossCol;
    public int bossRow;

    /// <summary>营地格索引（钉死：起点附近 + 1/3 + 2/3 处）</summary>
    public List<int> campIndices = new List<int>();
    /// <summary>传送点格索引</summary>
    public List<int> portalIndices = new List<int>();
    /// <summary>任务链节点格索引（按推进顺序，最后一个恒为 Boss）</summary>
    public List<int> questIndices = new List<int>();

    public int Index(int col, int row) => row * cols + col;
    public bool InBounds(int col, int row) => col >= 0 && col < cols && row >= 0 && row < rows;

    public GridCell Get(int col, int row)
    {
        if (!InBounds(col, row)) return new GridCell { kind = GridCellKind.Blocked };
        return cells[row * cols + col];
    }

    public void Set(int col, int row, GridCell cell)
    {
        if (!InBounds(col, row)) return;
        cells[row * cols + col] = cell;
    }

    /// <summary>能不能站上去。🔴 只认格子类型，不读迷雾/天气/遇敌概率。</summary>
    public bool CanEnter(int col, int row)
    {
        var k = Get(col, row).kind;
        return k != GridCellKind.Blocked;
    }
}

/// <summary>
/// 格子地图生成器：钉锚点 → 铺主通路 → 长分支 → 布任务链/营地/传送 → 填战斗格 → 撒天气。
/// 同一 (chapterId, seed) 永远产出完全一致的地图。
/// </summary>
public static partial class GridMapDefs
{
    /// <summary>格子边长（像素，UI 用；2 倍图 256）</summary>
    public const int CELL_SIZE = 120;

    /// <summary>四方向（上/下/左/右）</summary>
    public static readonly int[] DirCol = { 0, 0, -1, 1 };
    public static readonly int[] DirRow = { -1, 1, 0, 0 };

    /// <summary>
    /// 每章规模。第 1 章按主人要求 2–3 屏（12×10≈120 格，1–2 小时），往后逐章放大。
    /// 🔴 以后接 grid_map.csv 时，这张表整体搬表，代码里只留读取。
    /// </summary>
    public static ChapterGridSpec SpecOf(int chapterId)
    {
        switch (chapterId)
        {
            case 1: return Make(12, 10, 6, 0.35f, 3, 0.10f, 150);
            case 2: return Make(14, 12, 6, 0.35f, 3, 0.11f, 200);
            case 3: return Make(14, 12, 7, 0.36f, 3, 0.11f, 200);
            case 4: return Make(16, 14, 7, 0.36f, 4, 0.12f, 250);
            case 5: return Make(16, 14, 7, 0.37f, 4, 0.12f, 250);
            case 6: return Make(18, 16, 8, 0.37f, 4, 0.13f, 300);
            case 7: return Make(18, 16, 8, 0.38f, 4, 0.13f, 300);
            case 8: return Make(20, 18, 8, 0.38f, 4, 0.14f, 350);
            default: return Make(12, 10, 6, 0.35f, 3, 0.10f, 150);
        }
    }

    static ChapterGridSpec Make(int cols, int rows, int questNodes, float battleRatio,
        int weatherBlock, float encounterChance, int staminaBudget)
    {
        var s = new ChapterGridSpec();
        s.cols = cols;
        s.rows = rows;
        s.questNodes = questNodes;
        s.battleRatio = battleRatio;
        s.weatherBlock = weatherBlock;
        s.encounterChance = encounterChance;
        s.staminaBudget = staminaBudget;
        return s;
    }

    /// <summary>
    /// 生成一张章节地图。seed 相同则结果完全一致（可复现，便于验收与回放）。
    /// </summary>
    public static GridMapData Generate(int chapterId, int seed)
    {
        var spec = SpecOf(chapterId);
        var map = new GridMapData();
        map.chapterId = chapterId;
        map.seed = seed;
        map.cols = spec.cols;
        map.rows = spec.rows;
        map.cells = new GridCell[spec.cols * spec.rows];

        // 全部先铺成 Blocked，后面挖出通路
        for (int i = 0; i < map.cells.Length; i++)
        {
            map.cells[i].kind = GridCellKind.Blocked;
            map.cells[i].weather = GridWeather.Clear;
            map.cells[i].visited = false;
            map.cells[i].consumed = false;
            map.cells[i].variant = 0;
            map.cells[i].blockKind = GridBlockKind.None;
            map.cells[i].groundKind = GridGroundKind.Grass;
        }

        // 主随机流：章节号参与异或，避免每章同 seed 长一样
        var rnd = new System.Random(unchecked(seed * 397 ^ chapterId * 7919));

        // ── 1. 钉锚点 ──
        map.startCol = spec.cols / 2;
        map.startRow = spec.rows - 1;
        map.bossCol = spec.cols / 2;
        map.bossRow = 0;

        // ── 2. 主通路：从起点向上游走，保证一定能到顶 ──
        var mainPath = CarveMainPath(map, rnd);

        // ── 3. 长分支 + 小平台：一路挖到可走格占全图约 45% 为止 ──
        // 为什么要循环挖：章节越大，"主通路 + 固定条数分支"的可走占比掉得越厉害
        //（实测 ch1 32%、ch8 只有 27%），地图会空旷。按目标面积反推才稳。
        CarveToTarget(map, rnd, mainPath, spec.cols * spec.rows * 45 / 100);

        // ── 4. 把挖出来的格子先统一成 Walkable ──
        for (int i = 0; i < map.cells.Length; i++)
        {
            if (map.cells[i].kind == GridCellKind.Blocked) continue;
            map.cells[i].kind = GridCellKind.Walkable;
            map.cells[i].variant = (byte)rnd.Next(4);
        }

        // ── 4b. 铺地形表现（地面 + 遮挡，只影响选图，绝不进 CanEnter；算法见 GridMapDefs.Terrain.cs）──
        PaintGround(map, rnd);
        PaintBlocks(map, rnd);

        // ── 5. 布任务链（沿主通路自下而上均分，最后一环恒为 Boss）──
        BuildQuestChain(map, mainPath, spec.questNodes);

        // ── 6. 布营地（起点上方 / 1/3 / 2/3 处，钉死不随机）──
        BuildCamps(map, mainPath);

        // ── 7. 布传送点（营地旁边一格，已探索后可互跳）──
        BuildPortals(map, mainPath);
        // 任务链/营地/传送落位后才拿得到"主线格"索引：一律恢复草地（起点/Boss 除外）
        ProtectMainlineGround(map);

        // ── 8. 填战斗格（目标占比 30–40%，不含锚点与任务节点）──
        FillBattleCells(map, rnd, spec.battleRatio);

        // ── 9. 撒商店 / 休息 / 宝箱 / 事件 / 赌格（点缀，不占大头）──
        SprinklePoints(map, rnd);

        // ── 10. 天气按块刷（一片同天气，不逐格乱撒）──
        PaintWeather(map, rnd, spec.weatherBlock);

        // ── 11. 起点与 Boss 兜底矫正 ──
        ForceKind(map, map.startCol, map.startRow, GridCellKind.Walkable);
        ForceKind(map, map.bossCol, map.bossRow, GridCellKind.Boss);
        if (!map.questIndices.Contains(map.Index(map.bossCol, map.bossRow)))
            map.questIndices.Add(map.Index(map.bossCol, map.bossRow));

        // 生成后自检：遮挡覆盖率 / 地面合法值 / 草地占比（不静默）
        ValidateTerrain(map);

        return map;
    }

    // ─────────────────────────────────────────────────────────────
    // 生成步骤
    // ─────────────────────────────────────────────────────────────

    /// <summary>
    /// 从起点向上游走挖出主通路：每行最多左右各 2 步再上升一格，到顶后横移到 Boss 列。
    /// 产出的是有序的格索引列表，后续任务链/营地都沿它取点。
    /// </summary>
    static List<int> CarveMainPath(GridMapData map, System.Random rnd)
    {
        var path = new List<int>(map.rows * 3);
        int col = map.startCol;
        int row = map.startRow;

        Carve(map, col, row);
        path.Add(map.Index(col, row));

        while (row > map.bossRow)
        {
            // 水平偏移：0 / ±1 / ±2，制造蜿蜒感
            int side = rnd.Next(3) - 1;              // -1 / 0 / 1
            int steps = side == 0 ? 0 : 1 + rnd.Next(2);   // 1 或 2
            for (int i = 0; i < steps; i++)
            {
                int nc = Clamp(col + side, 1, map.cols - 2);
                if (nc == col) break;
                col = nc;
                Carve(map, col, row);
                path.Add(map.Index(col, row));
            }

            row--;
            Carve(map, col, row);
            path.Add(map.Index(col, row));
        }

        // 顶行横移到 Boss 列，保证 Boss 与主通路相连
        while (col != map.bossCol)
        {
            col += col < map.bossCol ? 1 : -1;
            Carve(map, col, map.bossRow);
            path.Add(map.Index(col, map.bossRow));
        }

        return path;
    }

    /// <summary>
    /// 反复"挖一条分支 / 挖一块平台"，直到可走格数达到目标（全图 45%）。
    /// 交替挖是为了让地图既有细长岔路又有 2×2 的落脚平台，不至于全是单格宽细线。
    /// 🔴 guard 上限保证一定终止，不会死循环。
    /// </summary>
    static void CarveToTarget(GridMapData map, System.Random rnd, List<int> mainPath, int wantWalkable)
    {
        int guard = 0;
        int maxGuard = map.cols * map.rows * 2;
        while (CountWalkable(map) < wantWalkable && guard < maxGuard)
        {
            if (guard % 3 == 0) CarveOnePocket(map, rnd);
            else CarveOneBranch(map, rnd, mainPath);
            guard++;
        }
    }

    static int CountWalkable(GridMapData map)
    {
        int n = 0;
        for (int i = 0; i < map.cells.Length; i++)
            if (map.cells[i].kind != GridCellKind.Blocked) n++;
        return n;
    }

    /// <summary>从主通路随机取一点，朝一个方向伸 3~4 格，形成岔路或死胡同（走进去是宝箱/事件）。</summary>
    static void CarveOneBranch(GridMapData map, System.Random rnd, List<int> mainPath)
    {
        if (mainPath.Count == 0) return;

        int pick = mainPath[rnd.Next(mainPath.Count)];
        int col = pick % map.cols;
        int row = pick / map.cols;

        int dir = rnd.Next(4);
        int len = 3 + rnd.Next(2);   // 3 或 4
        for (int i = 0; i < len; i++)
        {
            int nc = Clamp(col + DirCol[dir], 1, map.cols - 2);
            int nr = Clamp(row + DirRow[dir], 1, map.rows - 2);
            if (nc == col && nr == row) break;
            col = nc;
            row = nr;
            Carve(map, col, row);
        }
    }

    /// <summary>挖一块 2×2 小平台，给地图制造"空旷的落脚处"。</summary>
    static void CarveOnePocket(GridMapData map, System.Random rnd)
    {
        int c = 1 + rnd.Next(Math.Max(1, map.cols - 3));
        int r = 1 + rnd.Next(Math.Max(1, map.rows - 3));
        for (int dr = 0; dr < 2; dr++)
        {
            for (int dc = 0; dc < 2; dc++)
            {
                Carve(map, c + dc, r + dr);
            }
        }
    }

    /// <summary>
    /// 任务链：沿主通路自下而上均分取 N-1 个点，最后补 Boss。
    /// 主人拍板"任务按地图和剧情编排"，所以这里只定**位置**，描述文案由配表/剧情侧给。
    /// </summary>
    static void BuildQuestChain(GridMapData map, List<int> mainPath, int nodeCount)
    {
        map.questIndices.Clear();
        if (nodeCount < 2) nodeCount = 2;

        // 主通路是自下而上有序的，按比例取点即可保证"顺序可达"
        int need = nodeCount - 1;   // 末尾留给 Boss
        for (int i = 0; i < need; i++)
        {
            float t = (i + 1f) / nodeCount;
            int idx = (int)(t * (mainPath.Count - 1));
            idx = Clamp(idx, 0, mainPath.Count - 1);
            int cellIndex = mainPath[idx];
            if (!map.questIndices.Contains(cellIndex))
                map.questIndices.Add(cellIndex);
        }

        map.questIndices.Add(map.Index(map.bossCol, map.bossRow));
    }

    /// <summary>营地钉死三处：起点上方一格、地图 1/3 处、2/3 处（沿主通路取最近点）。</summary>
    static void BuildCamps(GridMapData map, List<int> mainPath)
    {
        map.campIndices.Clear();
        AddCampNear(map, mainPath, map.rows - 1);                    // 起点附近
        AddCampNear(map, mainPath, map.rows - 1 - map.rows / 3);     // 1/3
        AddCampNear(map, mainPath, map.rows - 1 - (map.rows * 2) / 3); // 2/3
    }

    static void AddCampNear(GridMapData map, List<int> mainPath, int preferRow)
    {
        int bestIdx = -1;
        int bestDist = int.MaxValue;
        for (int i = 0; i < mainPath.Count; i++)
        {
            int row = mainPath[i] / map.cols;
            int d = Math.Abs(row - preferRow);
            if (d < bestDist)
            {
                bestDist = d;
                bestIdx = mainPath[i];
            }
        }
        if (bestIdx < 0) return;
        if (map.campIndices.Contains(bestIdx)) return;
        // 🔴 任务节点优先：营地不许盖在任务格上，否则任务链会断
        if (map.questIndices.Contains(bestIdx)) return;
        map.campIndices.Add(bestIdx);
        var cell = map.cells[bestIdx];
        cell.kind = GridCellKind.Camp;
        map.cells[bestIdx] = cell;
    }

    /// <summary>传送点：每个营地上下左右找一个可通行邻格，改造成 Portal。</summary>
    static void BuildPortals(GridMapData map, List<int> mainPath)
    {
        map.portalIndices.Clear();
        for (int i = 0; i < map.campIndices.Count; i++)
        {
            int idx = map.campIndices[i];
            int col = idx % map.cols;
            int row = idx / map.cols;
            for (int d = 0; d < 4; d++)
            {
                int nc = col + DirCol[d];
                int nr = row + DirRow[d];
                if (!map.InBounds(nc, nr)) continue;
                var cell = map.Get(nc, nr);
                if (cell.kind != GridCellKind.Walkable) continue;
                // 🔴 任务节点优先：传送点不许盖在任务格上
                if (map.questIndices.Contains(map.Index(nc, nr))) continue;
                cell.kind = GridCellKind.Portal;
                map.Set(nc, nr, cell);
                map.portalIndices.Add(map.Index(nc, nr));
                break;
            }
        }
    }

    /// <summary>
    /// 填战斗格：按目标占比从"还能改的普通格"里随机挑，保护起点/Boss/营地/传送/任务节点。
    /// 其中一部分标成必要战斗（任务节点前一格），其余为可选——守卫任务节点的走不过去。
    /// </summary>
    static void FillBattleCells(GridMapData map, System.Random rnd, float ratio)
    {
        var candidates = new List<int>();
        for (int i = 0; i < map.cells.Length; i++)
        {
            if (map.cells[i].kind != GridCellKind.Walkable) continue;
            if (i == map.Index(map.startCol, map.startRow)) continue;
            if (map.campIndices.Contains(i)) continue;
            if (map.questIndices.Contains(i)) continue;
            candidates.Add(i);
        }

        // Fisher–Yates 洗一遍，取前 N 个
        for (int i = candidates.Count - 1; i > 0; i--)
        {
            int j = rnd.Next(i + 1);
            int tmp = candidates[i];
            candidates[i] = candidates[j];
            candidates[j] = tmp;
        }

        // 🔴 占比口径：战斗格 ÷ **可走格**（不含水/崖等阻挡格），不是 ÷ 全图。
        // 例：第一章可走约 50 格，35% ≈ 17 个战斗格；再算上必要战斗，落在 30–40% 区间。
        int target = (int)(candidates.Count * ratio);
        int made = 0;
        for (int i = 0; i < candidates.Count && made < target; i++)
        {
            var cell = map.cells[candidates[i]];
            // 约 1/5 做成精英，其余普通可选战斗
            cell.kind = rnd.Next(5) == 0 ? GridCellKind.Elite : GridCellKind.BattleOptional;
            map.cells[candidates[i]] = cell;
            made++;
        }

        // 必要战斗：每个任务节点（除 Boss）下方挑一格可通行邻格改成 BattleRequired
        for (int q = 0; q < map.questIndices.Count - 1; q++)
        {
            int idx = map.questIndices[q];
            int col = idx % map.cols;
            int row = idx / map.cols;
            int pickC = -1, pickR = -1;
            for (int d = 0; d < 4; d++)
            {
                int nc = col + DirCol[d];
                int nr = row + DirRow[d];
                if (!map.InBounds(nc, nr)) continue;
                var c = map.Get(nc, nr);
                if (c.kind == GridCellKind.Walkable || c.kind == GridCellKind.BattleOptional)
                {
                    pickC = nc;
                    pickR = nr;
                    break;
                }
            }
            if (pickC < 0) continue;
            var cell = map.Get(pickC, pickR);
            cell.kind = GridCellKind.BattleRequired;
            map.Set(pickC, pickR, cell);
        }
    }

    /// <summary>点缀格子：商店 / 休息 / 宝箱 / 事件 / 赌格。数量按地图面积比例，全程占少数。</summary>
    static void SprinklePoints(GridMapData map, System.Random rnd)
    {
        var pool = new List<int>();
        for (int i = 0; i < map.cells.Length; i++)
        {
            if (map.cells[i].kind != GridCellKind.Walkable) continue;
            if (i == map.Index(map.startCol, map.startRow)) continue;
            if (map.campIndices.Contains(i)) continue;
            if (map.questIndices.Contains(i)) continue;
            pool.Add(i);
        }
        for (int i = pool.Count - 1; i > 0; i--)
        {
            int j = rnd.Next(i + 1);
            int tmp = pool[i];
            pool[i] = pool[j];
            pool[j] = tmp;
        }

        int area = map.cols * map.rows;
        int shopCount = Math.Max(1, area / 60);
        int restCount = Math.Max(1, area / 40);
        int chestCount = Math.Max(2, area / 25);
        int eventCount = Math.Max(2, area / 30);
        int gambleCount = Math.Max(1, area / 45);

        int cursor = 0;
        cursor = Assign(map, pool, cursor, shopCount, GridCellKind.Shop);
        cursor = Assign(map, pool, cursor, restCount, GridCellKind.Rest);
        cursor = Assign(map, pool, cursor, chestCount, GridCellKind.Chest);
        cursor = Assign(map, pool, cursor, eventCount, GridCellKind.Event);
        Assign(map, pool, cursor, gambleCount, GridCellKind.Gamble);
    }

    /// <summary>
    /// 从池子里依次取格改成指定类型，直到放够 count 个。
    /// 只改仍是 Walkable 的（前面步骤可能已经占用），放满就停，不浪费配额。
    /// </summary>
    static int Assign(GridMapData map, List<int> pool, int cursor, int count, GridCellKind kind)
    {
        int placed = 0;
        while (placed < count && cursor < pool.Count)
        {
            if (map.cells[pool[cursor]].kind == GridCellKind.Walkable)
            {
                var cell = map.cells[pool[cursor]];
                cell.kind = kind;
                map.cells[pool[cursor]] = cell;
                placed++;
            }
            cursor++;
        }
        return cursor;
    }

    /// <summary>
    /// 天气按块刷：weatherBlock×weatherBlock 一片同一天气，避免逐格乱撒像马赛克。
    /// 权重：晴 55% / 雨 20% / 阴 15% / 雾 7% / 雪 3%（雪只在高章出，见 WeightOf）。
    /// </summary>
    static void PaintWeather(GridMapData map, System.Random rnd, int block)
    {
        if (block < 1) block = 3;
        for (int br = 0; br < map.rows; br += block)
        {
            for (int bc = 0; bc < map.cols; bc += block)
            {
                var w = RollWeather(map.chapterId, rnd);
                if (w == GridWeather.Clear) continue;
                for (int r = br; r < br + block && r < map.rows; r++)
                {
                    for (int c = bc; c < bc + block && c < map.cols; c++)
                    {
                        int idx = map.Index(c, r);
                        if (map.cells[idx].kind == GridCellKind.Blocked) continue;
                        map.cells[idx].weather = w;
                    }
                }
            }
        }
    }

    static GridWeather RollWeather(int chapterId, System.Random rnd)
    {
        int roll = rnd.Next(100);
        // 第 8 章（永霜雪境）雪权重拉高；其余章不下雪
        if (chapterId >= 8)
        {
            if (roll < 45) return GridWeather.Clear;
            if (roll < 70) return GridWeather.Snow;
            if (roll < 85) return GridWeather.Overcast;
            if (roll < 95) return GridWeather.Fog;
            return GridWeather.Rain;
        }
        if (roll < 55) return GridWeather.Clear;
        if (roll < 75) return GridWeather.Rain;
        if (roll < 90) return GridWeather.Overcast;
        if (roll < 97) return GridWeather.Fog;
        return GridWeather.Rain;
    }

    // ─────────────────────────────────────────────────────────────
    // 小工具
    // ─────────────────────────────────────────────────────────────

    static void Carve(GridMapData map, int col, int row)
    {
        if (!map.InBounds(col, row)) return;
        int idx = map.Index(col, row);
        if (map.cells[idx].kind == GridCellKind.Blocked)
            map.cells[idx].kind = GridCellKind.Walkable;
    }

    static void ForceKind(GridMapData map, int col, int row, GridCellKind kind)
    {
        if (!map.InBounds(col, row)) return;
        int idx = map.Index(col, row);
        map.cells[idx].kind = kind;
    }

    static int Clamp(int v, int min, int max)
    {
        if (v < min) return min;
        if (v > max) return max;
        return v;
    }

    /// <summary>
    /// 普通格遇敌概率（含昼夜系数）。🔴 只给数值，掷点由状态机做，且**不进 CanEnter**。
    /// 白天 ×1.0 / 黄昏 ×1.3 / 夜晚 ×1.8（三值，见方案 §2.7）。
    /// </summary>
    public static float EncounterChance(int chapterId, int dayPhase)
    {
        float baseChance = SpecOf(chapterId).encounterChance;
        switch (dayPhase)
        {
            case 1: return baseChance * 1.3f;   // 黄昏
            case 2: return baseChance * 1.8f;   // 夜晚
            default: return baseChance;         // 白天
        }
    }
}
