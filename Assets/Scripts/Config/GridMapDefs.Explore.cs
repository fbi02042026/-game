using System;
using System.Collections.Generic;

/// <summary>
/// 格子地图「野外探索层」生成分片（2026-12-03 主人口径，参考剑与远征2）：
/// 野外撒采集散点（Spot），让玩家离开主路乱逛也有东西捡，消磨时间用。
/// <para>· 散点只在普通 Walkable 格上：不压主路 / 锚点 / 死胡同内容 / 岔路暗示；</para>
/// <para>· 走路 0 体力消耗是既定口径 → 随意探索零成本，捡拾收益全靠运气；</para>
/// <para>🔴 只写 kind，绝不进 CanEnter、不碰预制体、不新增美术文件（图标运行时生成）；同 seed 同结果。</para>
/// </summary>
public static partial class GridMapDefs
{
    /// <summary>
    /// 散点数量：走 grid_map_point.csv 里 kind=spot 那行（默认 area/90，夹 12–22 个）。
    /// 🔴 改数量只改表，不在代码里调公式。
    /// </summary>
    static GridMapPointRule SpotRule()
    {
        var rules = GridMapSpawnTable.Points;
        for (int i = 0; i < rules.Count; i++)
            if (rules[i].kind == GridCellKind.Spot) return rules[i];
        return null;
    }

    static int ExploreSpotCountOf(GridMapData map)
    {
        var rule = SpotRule();
        int area = map.cols * map.rows;
        if (rule != null) return rule.CountFor(area);
        return Clamp(area / 90, 12, 22);
    }

    /// <summary>
    /// 撒野外采集散点：踩上即得金币 / 体力补给（拾取时 UI 掷，同 seed 同结果）。
    /// 放在死胡同奖励与岔路暗示之后跑，只捡没人要的普通格，绝不覆盖已有内容。
    /// </summary>
    static void ScatterExploreSpots(GridMapData map, System.Random rnd)
    {
        if (map == null) return;
        var mainSet = new HashSet<int>(map.mainPathIndices);
        var forkCells = new HashSet<int>(map.forkHintCells);

        // 【2026-12-08 主人「BOSS 精英宝箱附近不要出现」】先收集要避开的危险格：
        // 精英 / Boss / 宝箱本体，以及它们周围 2 格（曼哈顿）都不放金币道具。
        var danger = new HashSet<int>();
        for (int i = 0; i < map.cells.Length; i++)
        {
            var k = map.cells[i].kind;
            if (k != GridCellKind.Elite && k != GridCellKind.Boss && k != GridCellKind.Chest) continue;
            int dc = i % map.cols, dr = i / map.cols;
            for (int a = -2; a <= 2; a++)
                for (int b = -2; b <= 2; b++)
                {
                    if (Math.Abs(a) + Math.Abs(b) > 2) continue;
                    int nc = dc + a, nr = dr + b;
                    if (map.InBounds(nc, nr)) danger.Add(map.Index(nc, nr));
                }
        }

        // 战斗格（普通怪）单独留着：离它近的金币道具给加档，不排除。
        var battleCells = new List<int>();
        for (int i = 0; i < map.cells.Length; i++)
        {
            var k = map.cells[i].kind;
            if (k == GridCellKind.BattleOptional || k == GridCellKind.BattleRequired || k == GridCellKind.Elite)
                battleCells.Add(i);
        }

        var nearSpawn = new List<int>();   // 出生点 3~8 格：保证一出门就能捡到
        var farCandidates = new List<int>();
        for (int i = 0; i < map.cells.Length; i++)
        {
            if (map.cells[i].kind != GridCellKind.Walkable) continue;
            if (IsProtectedPoint(map, i) || mainSet.Contains(i) || forkCells.Contains(i)) continue;
            if (danger.Contains(i)) continue;
            int c = i % map.cols, r = i / map.cols;
            if (NearBoss(map, c, r, 2)) continue;
            int sd = Math.Abs(c - map.startCol) + Math.Abs(r - map.startRow);
            if (sd >= 3 && sd <= 8) nearSpawn.Add(i);
            else if (sd > 8) farCandidates.Add(i);
        }
        Shuffle(nearSpawn, rnd);
        Shuffle(farCandidates, rnd);

        var rule = SpotRule();
        int spacing = rule != null && rule.spacing > 0 ? rule.spacing : 3;
        int want = ExploreSpotCountOf(map);
        if (want < 12) want = 12;
        if (want > 20) want = 20;

        var picked = new List<int>();
        // 先占出生点名额（最多 3 个），再铺满剩余：出生点附近一定有，不会一个都碰不到。
        int spawnQuota = Math.Min(3, want);
        for (int i = 0; i < nearSpawn.Count && picked.Count < spawnQuota; i++)
        {
            var idx = nearSpawn[i];
            if (TooCloseToPicked(idx, picked, spacing, map.cols)) continue;
            picked.Add(idx);
        }
        for (int i = 0; i < farCandidates.Count && picked.Count < want; i++)
        {
            var idx = farCandidates[i];
            if (TooCloseToPicked(idx, picked, spacing, map.cols)) continue;
            picked.Add(idx);
        }

        for (int i = 0; i < picked.Count; i++)
        {
            int idx = picked[i];
            // 【2026-12-08 主人「离怪近的可以好点」】到最近战斗格的曼哈顿距离 ≤2 → variant=1，
            // 拾取金币时读它 ×1.5（见 GridMapUI.Explore.cs GrantSpotReward）。
            byte tier = 0;
            int col = idx % map.cols, row = idx / map.cols;
            for (int b = 0; b < battleCells.Count; b++)
            {
                int bc = battleCells[b] % map.cols, br = battleCells[b] / map.cols;
                if (Math.Abs(col - bc) + Math.Abs(row - br) <= 2) { tier = 1; break; }
            }
            var cell = map.cells[idx];
            cell.kind = GridCellKind.Spot;
            cell.variant = tier;   // Spot 星光图标运行时生成，不读 variant，借来存加档位无副作用
            map.cells[idx] = cell;
        }
    }

    static bool TooCloseToPicked(int idx, List<int> picked, int spacing, int cols)
    {
        for (int p = 0; p < picked.Count; p++)
        {
            int dc = Math.Abs(idx % cols - picked[p] % cols);
            int dr = Math.Abs(idx / cols - picked[p] / cols);
            if (dc + dr < spacing) return true;
        }
        return false;
    }

    /// <summary>
    /// 撒骰子抽奖点（2026-12-08 主人拍板）：每章 2 个——出生点 8~12 格一个（出门就能看见），
    /// 另一个放远离出生点的后半图（曼哈顿 ≥ 20）。沿用采集点同款排除（危险格 2 格 / 主路 / 锚点 /
    /// 死胡同 / 岔路暗示 / 已撒的采集点），只捡没人要的普通 Walkable 格，绝不覆盖已有内容。
    /// </summary>
    static void ScatterDiceCells(GridMapData map, System.Random rnd)
    {
        if (map == null) return;
        var mainSet = new HashSet<int>(map.mainPathIndices);
        var forkCells = new HashSet<int>(map.forkHintCells);

        // 危险格（精英/Boss/宝箱本体 + 周围 2 格曼哈顿）排除，与采集点同口径
        var danger = new HashSet<int>();
        for (int i = 0; i < map.cells.Length; i++)
        {
            var k = map.cells[i].kind;
            if (k != GridCellKind.Elite && k != GridCellKind.Boss && k != GridCellKind.Chest) continue;
            int dc = i % map.cols, dr = i / map.cols;
            for (int a = -2; a <= 2; a++)
                for (int b = -2; b <= 2; b++)
                {
                    if (Math.Abs(a) + Math.Abs(b) > 2) continue;
                    int nc = dc + a, nr = dr + b;
                    if (map.InBounds(nc, nr)) danger.Add(map.Index(nc, nr));
                }
        }

        var nearSpawn = new List<int>();
        var farList = new List<int>();
        for (int i = 0; i < map.cells.Length; i++)
        {
            if (map.cells[i].kind != GridCellKind.Walkable) continue;
            if (IsProtectedPoint(map, i) || mainSet.Contains(i) || forkCells.Contains(i)) continue;
            if (danger.Contains(i)) continue;
            int c = i % map.cols, r = i / map.cols;
            if (NearBoss(map, c, r, 2)) continue;
            int sd = Math.Abs(c - map.startCol) + Math.Abs(r - map.startRow);
            if (sd >= 8 && sd <= 12) nearSpawn.Add(i);
            else if (sd >= 20) farList.Add(i);
        }
        Shuffle(nearSpawn, rnd);
        Shuffle(farList, rnd);

        var picked = new List<int>();
        for (int i = 0; i < nearSpawn.Count && picked.Count < 1; i++)
        {
            int idx = nearSpawn[i];
            if (TooCloseToPicked(idx, picked, 6, map.cols)) continue;
            picked.Add(idx);
        }
        for (int i = 0; i < farList.Count && picked.Count < 2; i++)
        {
            int idx = farList[i];
            if (TooCloseToPicked(idx, picked, 6, map.cols)) continue;
            picked.Add(idx);
        }

        for (int i = 0; i < picked.Count; i++)
        {
            var cell = map.cells[picked[i]];
            cell.kind = GridCellKind.Dice;
            map.cells[picked[i]] = cell;
        }
    }
}
