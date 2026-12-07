using System;
using System.Collections.Generic;

/// <summary>
/// 格子地图「外轮廓」分片（2026-12-07 主人拍板：按世界地图章节地图形状改外形）。
/// <para>第一章外轮廓取自世界地图 1.png（森林浮空岛）的真实 alpha 轮廓：
/// 采用屏幕坐标反投影（sx=(col-row)×119, sy=-(col+row)×85，与 GridMapUI.TileCenter 同一套等距投影），
/// 逐格问「格心落在岛内吗」，而非把 (col,row) 当图片 xy —— 后者投影后塌成菱形方块（已废弃）。
/// 参数 FIT_X=0.82 / FIT_Y=0.72 / VS=-0.03，四周留海、横宽、底部收窄，含 1.png 的海湾与半岛。</para>
/// <para>🔴 生成脚本 .workbuddy/tmp-gridmap/_preview_final_ch1.py；位图 28×27，1=岛内/陆地，0=岛外/海。
/// 起点(14,22)、Boss(21,0) 强制岛内；相邻行 span 全连通（脚本已验）。</para>
/// <para>🔴 前置约束：IsIslandCell() 供 Carve/主路在生成期只挖岛内 → 主线/支线/营地/传送按岛形重布；
/// ApplyIslandOutline() 后置收口兜底（营地区/出生区等直接写 cell 的路径）。岛外格 = Blocked + groundKind=Void
/// （渲染层整格跳过 → 露出章节虚化背景 → 浮空岛悬空效果）。不改 CanEnter 语义（Blocked 仍拒绝）。</para>
/// <para>🔴 只有第一章配位图；其余章 HasOutline=false → 前置/后置全放行，零行为变化。</para>
/// </summary>
public static partial class GridMapDefs
{
    // row 0 = Boss 顶行，row 37 = 起点下方装饰行；每行 40 字符，列号 = col。
    static readonly string[] OUTLINE_CH1 = {
        "0000000000001111111111000000",
        "0000000000001111111111110000",
        "0000000000001111111111100000",
        "0000000001111111111111111000",
        "0000001111111111111111111000",
        "0000011111111111111111111000",
        "0001111111111111111111111000",
        "0001111111111111111111110000",
        "0001111111111111111111111000",
        "0001111111111111111111111100",
        "0011111111111111111111111110",
        "0011111111111111111111111110",
        "0011111111111111111111111100",
        "0111111111111111111111111111",
        "0111111111111111111111111111",
        "0111111111111111111111111111",
        "0111111111111111111111111100",
        "0111111111111111111111110000",
        "0011111111111111111111111100",
        "0011111111111111111111111110",
        "0001111111111111111111101110",
        "0001111111111111111111110100",
        "0001111111111111111111100000",
        "0000111011111111111111000000",
        "0000001000011111100110000000",
        "0000000000001111100000000000",
        "0000000000000100000000000000",
    };

    /// <summary>本章是否配了外轮廓位图（第一章=true；其余章=false 保持原外形）。</summary>
    public static bool HasOutline(int chapterId)
    {
        return chapterId == 1 && OUTLINE_CH1 != null && OUTLINE_CH1.Length > 0;
    }

    /// <summary>
    /// 【岛形前置约束】该格是否属于岛内。无位图的章恒 true（零行为变化）。
    /// 供 Carve / 主路在生成期调用，使主线/支线/营地/传送只在岛内生成。
    /// </summary>
    internal static bool IsIslandCell(int chapterId, int col, int row)
    {
        if (!HasOutline(chapterId)) return true;
        if (row < 0 || row >= OUTLINE_CH1.Length) return false;
        string line = OUTLINE_CH1[row];
        if (col < 0 || col >= line.Length) return false;
        return line[col] == '1';
    }

    /// <summary>
    /// 【岛形前置约束】取某行岛内的列范围 [lo,hi]，供主路每行夹取，保证路径不出岛。
    /// 无位图的章返回整行 [0,cols-1]（零行为变化）。该行无岛内格则返回 false。
    /// </summary>
    internal static bool IslandRowSpan(int chapterId, int row, int cols, out int lo, out int hi)
    {
        lo = 0; hi = cols - 1;
        if (!HasOutline(chapterId)) return true;
        if (row < 0 || row >= OUTLINE_CH1.Length) return false;
        string line = OUTLINE_CH1[row];
        bool found = false;
        for (int c = 0; c < cols && c < line.Length; c++)
        {
            if (line[c] != '1') continue;
            if (!found) { lo = c; found = true; }
            hi = c;
        }
        return found;
    }

    /// <summary>
    /// 【后置收口兜底】把岛外格收口成「不渲染」：Blocked + Void，清掉遮挡/天气/内容。
    /// 在 Generate 末尾（锚点矫正之后、自检之前）调用；起点/Boss/任务/营地/传送/主路一律保护，
    /// 即使位图判成岛外也不覆盖——保证自检与可达性不受影响。
    /// 前置约束（Carve/主路）已让锚点在岛内，本函数主要兜底营地区/出生区等直接写 cell 的路径。
    /// </summary>
    internal static void ApplyIslandOutline(GridMapData map)
    {
        if (map == null || !HasOutline(map.chapterId) || map.cells == null) return;

        // 保护集合：这些格永不收口（位图已强制它们在岛内，这里是第二道保险）
        var protect = new HashSet<int>();
        protect.Add(map.Index(map.startCol, map.startRow));
        protect.Add(map.Index(map.bossCol, map.bossRow));
        if (map.mainPathIndices != null) for (int i = 0; i < map.mainPathIndices.Count; i++) protect.Add(map.mainPathIndices[i]);
        if (map.questIndices != null) for (int i = 0; i < map.questIndices.Count; i++) protect.Add(map.questIndices[i]);
        if (map.campIndices != null) for (int i = 0; i < map.campIndices.Count; i++) protect.Add(map.campIndices[i]);
        if (map.portalIndices != null) for (int i = 0; i < map.portalIndices.Count; i++) protect.Add(map.portalIndices[i]);

        string[] outline = OUTLINE_CH1;
        for (int r = 0; r < map.rows && r < outline.Length; r++)
        {
            string row = outline[r];
            for (int c = 0; c < map.cols && c < row.Length; c++)
            {
                if (row[c] == '1') continue;                 // 岛内：保持生成器结果
                int idx = map.Index(c, r);
                if (protect.Contains(idx)) continue;         // 锚点/主路：保护
                var cell = map.cells[idx];
                cell.kind = GridCellKind.Blocked;
                cell.blockKind = GridBlockKind.None;          // 岛外不放树石
                cell.groundKind = GridGroundKind.Void;        // 渲染层整格跳过
                cell.weather = GridWeather.Clear;
                cell.contentId = 0;
                map.cells[idx] = cell;
            }
        }
    }

    /// <summary>
    /// 【2026-12-07 主人拍板】探索区树石围栏 + 岛边缘石头/崖围合（解决"边界是空的"）。
    /// <para>· 探索点周围 2 格外圈按确定性 hash 撒树/石，围成一圈圈"可探索区块"（内圈留空当活动空间）；</para>
    /// <para>· 岛内紧邻 Void 的 Blocked 边缘格按 hash 撒崖/石，约 4 成留空 → 有的被石头围、有的空。</para>
    /// <para>🔴 只改 blockKind（纯选图），绝不改 kind/groundKind/CanEnter → 不进地貌自检、不碰可达性、不进 CanEnter 语义。</para>
    /// <para>🔴 主路/任务/营地/传送/起终点保护不撒装饰；只第一章跑（HasOutline），其余章零行为变化。</para>
    /// <para>调用在 ApplyIslandOutline 之后、ValidateTerrain 之前（此时 Void 已定、探索点已撒齐）。</para>
    /// </summary>
    internal static void ApplyIslandDecor(GridMapData map)
    {
        if (map == null || !HasOutline(map.chapterId) || map.cells == null) return;

        var protect = new HashSet<int>();
        protect.Add(map.Index(map.startCol, map.startRow));
        protect.Add(map.Index(map.bossCol, map.bossRow));
        if (map.mainPathIndices != null) for (int i = 0; i < map.mainPathIndices.Count; i++) protect.Add(map.mainPathIndices[i]);
        if (map.questIndices != null) for (int i = 0; i < map.questIndices.Count; i++) protect.Add(map.questIndices[i]);
        if (map.campIndices != null) for (int i = 0; i < map.campIndices.Count; i++) protect.Add(map.campIndices[i]);
        if (map.portalIndices != null) for (int i = 0; i < map.portalIndices.Count; i++) protect.Add(map.portalIndices[i]);

        // 1) 探索点围栏：有内容的点外圈 2 格撒树/石，留缺口不全围死
        var exploreKinds = new HashSet<GridCellKind> {
            GridCellKind.Chest, GridCellKind.Elite, GridCellKind.Event,
            GridCellKind.SideQuest, GridCellKind.Shop, GridCellKind.Rest,
            GridCellKind.Corrupt, GridCellKind.Gamble
        };
        for (int i = 0; i < map.cells.Length; i++)
        {
            if (!exploreKinds.Contains(map.cells[i].kind)) continue;
            int pc = i % map.cols, pr = i / map.cols;
            for (int dc = -2; dc <= 2; dc++)
            for (int dr = -2; dr <= 2; dr++)
            {
                if (dc == 0 && dr == 0) continue;
                if (Math.Max(Math.Abs(dc), Math.Abs(dr)) != 2) continue;   // 只外圈 2 格，内圈 1 格留空
                int nc = pc + dc, nr = pr + dr;
                if (!map.InBounds(nc, nr)) continue;
                int ni = map.Index(nc, nr);
                if (exploreKinds.Contains(map.cells[ni].kind) || protect.Contains(ni)) continue;
                var cell = map.cells[ni];
                if (cell.kind == GridCellKind.Blocked || cell.groundKind == GridGroundKind.Void) continue;
                int h = Math.Abs(nc * 73 + nr * 37 + i * 13) % 100;
                if (h < 70)                                                  // 3 成留缺口
                {
                    cell.blockKind = h < 42 ? GridBlockKind.Tree : GridBlockKind.Rock;
                    cell.variant = (byte)(h % 8);
                    map.cells[ni] = cell;
                }
            }
        }

        // 2) 岛边缘围合：岛内紧邻 Void 的 Blocked 格按 hash 撒崖/石，部分留空
        for (int r = 0; r < map.rows; r++)
        for (int c = 0; c < map.cols; c++)
        {
            int idx = map.Index(c, r);
            var cur = map.cells[idx];
            if (cur.groundKind == GridGroundKind.Void) continue;
            bool nearVoid = false;
            for (int d = 0; d < 4; d++)
            {
                int nc = c + DirCol[d], nr = r + DirRow[d];
                if (!map.InBounds(nc, nr) || map.cells[map.Index(nc, nr)].groundKind == GridGroundKind.Void)
                { nearVoid = true; break; }
            }
            if (!nearVoid || protect.Contains(idx) || cur.kind != GridCellKind.Blocked) continue;
            int eh = Math.Abs(c * 53 + r * 29) % 100;
            if (eh < 62)                                                     // 约 4 成留空
            {
                cur.blockKind = eh < 30 ? GridBlockKind.Cliff : GridBlockKind.Rock;
                cur.variant = (byte)(eh % 8);
                map.cells[idx] = cur;
            }
        }
    }
}
