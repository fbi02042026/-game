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
        var picked = new List<int>();
        var candidates = new List<int>();

        for (int i = 0; i < map.cells.Length; i++)
        {
            if (map.cells[i].kind != GridCellKind.Walkable) continue;
            if (IsProtectedPoint(map, i) || mainSet.Contains(i) || forkCells.Contains(i)) continue;
            int c = i % map.cols, r = i / map.cols;
            if (NearStart(map, c, r, 3) || NearBoss(map, c, r, 2)) continue;
            candidates.Add(i);
        }

        // 先乱序再贪心挑：散点之间保持表里配的间距（默认曼哈顿 ≥ 3），铺开点而不是挤一团
        Shuffle(candidates, rnd);
        var rule = SpotRule();
        int spacing = rule != null && rule.spacing > 0 ? rule.spacing : 3;
        int want = ExploreSpotCountOf(map);
        for (int i = 0; i < candidates.Count && picked.Count < want; i++)
        {
            int idx = candidates[i];
            bool tooClose = false;
            for (int p = 0; p < picked.Count; p++)
            {
                int dc = Math.Abs(idx % map.cols - picked[p] % map.cols);
                int dr = Math.Abs(idx / map.cols - picked[p] / map.cols);
                if (dc + dr < spacing) { tooClose = true; break; }
            }
            if (tooClose) continue;
            picked.Add(idx);
        }

        for (int i = 0; i < picked.Count; i++)
            PutPoint(map, picked[i], GridCellKind.Spot);
    }
}
