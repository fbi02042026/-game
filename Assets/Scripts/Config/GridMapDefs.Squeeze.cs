using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 格子地图「封路收口」分片（2026-12-07 主人拍板：路面之外密林封死，只留路和广场）。
/// <para>主人原话：「不能走的区域用树或者石头挡住，只留下路和广场区域，有的地方可以去掉地块」+
/// 两张参考图（土路两侧密不透风的树冠 / 草地空地四周松石水崖围合）。</para>
/// <para>做法：在撒战斗格/内容点<b>之前</b>调用——先把非通行区的 Walkable 格收口：
/// 通行区 = 主路 + 通道 + 广场 + 出生区半径4 + Boss 门前2；
/// 非通行区：一律 Blocked + 树/石/水/崖（密林封死），岛上不再留镂空；
/// 只有岛形位图外的格子才是 Void（浮空岛轮廓，不是洞）。</para>
/// <para>🔴 因为封路在撒点前，后续 FillBattleCells / SprinklePoints / ApplyPlazaContent 只挑 Walkable，
/// 内容点自然全落在通行区（路/广场），不会把必要战斗/宝箱封进树里。</para>
/// <para>🔴 只改 Blocked 格的 kind/blockKind/groundKind（岛内空地 → 不可走），不碰 CanEnter 语义、
/// 不碰锚点（起点/Boss/任务/营地/传送全在通行区）、不动预制体/美术/配表。只第一章（HasOutline）跑。</para>
/// </summary>
public static partial class GridMapDefs
{
    /// <summary>
    /// 通行区（主路/通道/广场/出生区/Boss门前）之外的岛内格收口成密林或挖空。
    /// 调用点：Generate 中 BuildRouteRegions 之后、填战斗格之前。
    /// </summary>
    internal static void ApplyIslandSqueeze(GridMapData map)
    {
        if (map == null || !HasOutline(map.chapterId) || map.cells == null) return;

        int n = map.cells.Length;
        var keep = new bool[n];
        MarkKeep(map, map.mainPathIndices, keep);
        MarkKeep(map, map.corridorIndices, keep);
        MarkKeep(map, map.plazaIndices, keep);

        // 出生区半径4菱形 + Boss 门前2格：锚点安全区必须可走
        MarkCircle(map, map.startCol, map.startRow, 4, keep);
        MarkCircle(map, map.bossCol, map.bossRow, 2, keep);

        // 【2026-12-07 主人反馈「把地图里面镂空的地方补上」】
        // 旧的「距通行区 ≥3 且 hash<42 挖 Void」会在岛内留下黑洞；
        // 现在岛内非通行区一律密林封死，Void 只由岛形位图决定（岛外轮廓）。

        // 收口：非通行区、岛内、仍可走的格 → 挖空或密林
        for (int i = 0; i < n; i++)
        {
            if (keep[i]) continue;
            var cell = map.cells[i];
            if (cell.kind == GridCellKind.Blocked) continue;
            if (cell.groundKind == GridGroundKind.Void) continue;
            int c = i % map.cols, r = i / map.cols;
            if (!IsIslandCell(map.chapterId, c, r)) continue;

            int h = Math.Abs(c * 131 + r * 17 + 7) % 100;
            // 密林封死：树海为主，穿插大石/水塘/崖壁（参考图层次）
            cell.kind = GridCellKind.Blocked;
            cell.groundKind = GridGroundKind.Grass;
            if (h < 68) cell.blockKind = GridBlockKind.Tree;
            else if (h < 83) cell.blockKind = GridBlockKind.Rock;
            else if (h < 92) cell.blockKind = GridBlockKind.Water;
            else cell.blockKind = GridBlockKind.Cliff;
            cell.variant = (byte)(h % 8);
            cell.visited = false;
            cell.consumed = false;
            map.cells[i] = cell;
        }
    }

    static void MarkKeep(GridMapData map, List<int> indices, bool[] keep)
    {
        if (indices == null) return;
        for (int i = 0; i < indices.Count; i++)
        {
            int idx = indices[i];
            if (idx >= 0 && idx < keep.Length) keep[idx] = true;
        }
    }

    static void MarkCircle(GridMapData map, int cc, int cr, int radius, bool[] keep)
    {
        for (int r = cr - radius; r <= cr + radius; r++)
        for (int c = cc - radius; c <= cc + radius; c++)
        {
            if (Math.Abs(c - cc) + Math.Abs(r - cr) > radius) continue;
            if (!map.InBounds(c, r)) continue;
            if (!IsIslandCell(map.chapterId, c, r)) continue;
            keep[map.Index(c, r)] = true;
        }
    }
}
