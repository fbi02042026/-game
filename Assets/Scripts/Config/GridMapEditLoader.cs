using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 格子地图「编辑器产出」的覆盖加载器（2026-12-08）。
/// <para>· 编辑器 Tools/GridMapEditor.html 导出 JSON → 放到 Resources/Config/gridmap_edit_ch1.txt；</para>
/// <para>· GridMapRun.Generate 生成完调用 <see cref="Apply"/>，覆盖 groundKind / blockKind / variant / blockVariant
///   四个<b>表现字段</b>；另按 editor 放置的 marker 覆盖 kind（精英 / Boss / 宝箱，唯一允许改的玩法字段）。
///   contentId（剧情）/ weather / visited / consumed（存档）一律不碰；</para>
/// <para>· 🔴 boss marker 会同步修正 bossCol/bossRow 与 questIndices 末项，任务链终点跟着走，不会卡关；
///   同时强制全图唯一 Boss（程序生成的旧 Boss 格自动降级为 Walkable）；</para>
/// <para>· 🔴 无文件 / 章号不符 / 格数不符 / 解析失败 → 静默跳过并返回 false，保持程序生成默认行为
///   （这是"可选编辑器覆盖"，不是断链兜底：没编辑器文件是正常默认路径，不报错）；</para>
/// <para>· cells 为拍平的一维 int[]：[g,b,gv,bv,m, ...]（gv=地面变体 / bv=装饰变体 / m=玩法标记），
///   JsonUtility 可直接读（jagged array 不支持）。兼容旧三元组/四元组文件：缺字段按 0 处理。</para>
/// </summary>
public static class GridMapEditLoader
{
    const string ResDir = "Config/gridmap_edit_ch";

    // marker 值对齐 GridCellKind：0=不改（保留程序生成）、3=精英、4=Boss、11=宝箱。
    // 只认这三个玩法格，其余（商店/剧情/任务链节点…）不许编辑器碰。
    const int MarkerElite = 3, MarkerBoss = 4, MarkerChest = 11;

    [Serializable]
    class EditData
    {
        public int v;
        public int chapter;
        public int cols;
        public int rows;
        public int[] cells;
    }

    /// <summary>把编辑器覆盖应用到已生成的地图。返回是否成功应用。</summary>
    public static bool Apply(GridMapData map, int chapterId)
    {
        if (map == null || map.cells == null) return false;

        string path = ResDir + chapterId;
        TextAsset ta = Resources.Load<TextAsset>(path);
        if (ta == null) return false;   // 没有该文件 = 用程序生成默认，正常

        EditData d;
        try { d = JsonUtility.FromJson<EditData>(ta.text); }
        catch (Exception e)
        {
            Debug.LogWarning("[GridMapEditLoader] 覆盖文件解析失败，跳过: " + path + " " + e.Message);
            return false;
        }
        if (d == null || d.cells == null) return false;
        if (d.cols != map.cols || d.rows != map.rows)
        {
            Debug.LogWarning($"[GridMapEditLoader] 覆盖文件尺寸不符（{d.cols}x{d.rows} vs {map.cols}x{map.rows}），跳过: " + path);
            return false;
        }
        int cellN = map.cells.Length;
        // 兼容旧档：3=[g,b,v] / 4=[g,b,gv,bv] / 5=[g,b,gv,bv,m]
        int stride = d.cells.Length == cellN * 3 ? 3 : (d.cells.Length == cellN * 4 ? 4 : 5);
        bool isOld = stride == 3;
        int need = cellN * stride;
        if (d.cells.Length < need)
        {
            Debug.LogWarning($"[GridMapEditLoader] 覆盖文件格数不足（{d.cells.Length}/{need}），跳过: " + path);
            return false;
        }

        int applied = 0;
        bool[] editorWalk = new bool[cellN];
        for (int i = 0; i < cellN; i++)
        {
            int g = d.cells[i * stride], b = d.cells[i * stride + 1], gv = d.cells[i * stride + 2];
            int bv = stride <= 3 ? gv : d.cells[i * stride + 3];   // 旧文件没有独立装饰变体，沿用 gv
            // 只接受合法枚举范围，越界值忽视该格（防手工改坏 JSON 把地图搞花）
            if (g < (int)GridGroundKind.Grass || g > (int)GridGroundKind.Void) continue;
            if (b < (int)GridBlockKind.None || b > (int)GridBlockKind.Cliff) continue;
            var cell = map.cells[i];
            cell.groundKind = (GridGroundKind)g;
            cell.blockKind = (GridBlockKind)b;
            cell.variant = (byte)Mathf.Clamp(gv, 0, 255);
            cell.blockVariant = (byte)Mathf.Clamp(bv, 0, 255);
            map.cells[i] = cell;
            // 【2026-12-08 修】编辑器摆的树/石/水/崖与岛外格就是阻挡，其余是可走格；
            // 通行真源改为听编辑器，不再沿用程序生成旧的 kind（否则会走到树上、铺的路走不了）。
            editorWalk[i] = g != (int)GridGroundKind.Void && b == 0;
            applied++;
        }

        // ── 玩法标记（精英/Boss/宝箱）：按编辑器布局判定落点，不再看程序生成旧 kind ──
        int markerBoss = -1, appliedMark = 0;
        bool[] markerCell = new bool[cellN];
        GridCellKind[] markerKind = new GridCellKind[cellN];
        if (stride >= 5)
        {
            for (int i = 0; i < cellN; i++)
            {
                int m = d.cells[i * stride + 4];
                if (m == 0) continue;
                if (m != MarkerElite && m != MarkerBoss && m != MarkerChest) continue;
                if (!editorWalk[i])
                {
                    Debug.LogWarning($"[GridMapEditLoader] 玩法标记落点不可走，跳过: mark={m} col={i % map.cols} row={i / map.cols}");
                    continue;
                }
                markerCell[i] = true;
                markerKind[i] = (GridCellKind)m;
                appliedMark++;
                if (m == MarkerBoss)
                {
                    if (markerBoss >= 0)
                        Debug.LogWarning("[GridMapEditLoader] 编辑器放了多个 Boss 标记，只认最后一个: col=" + (i % map.cols) + " row=" + (i / map.cols));
                    markerBoss = i;
                }
            }
        }

        int cols = map.cols;
        int oldStart = map.Index(map.startCol, map.startRow);
        int oldBoss = map.Index(map.bossCol, map.bossRow);

        // 起点：编辑器摆的 Entry 格（groundKind=Entry）是唯一真值；没摆就沿用原起点，被挡挪到最近可走格。
        int startIdx = -1;
        for (int i = 0; i < cellN; i++)
        {
            if (map.cells[i].groundKind == GridGroundKind.Entry && editorWalk[i]) { startIdx = i; break; }
        }
        if (startIdx < 0) startIdx = oldStart;
        if (!editorWalk[startIdx]) startIdx = NearestWalkable(startIdx, editorWalk, cols);

        GridCell[] oldCells = new GridCell[cellN];
        System.Array.Copy(map.cells, oldCells, cellN);
        for (int i = 0; i < cellN; i++)
        {
            var c = map.cells[i];
            c.kind = editorWalk[i] ? GridCellKind.Walkable : GridCellKind.Blocked;
            c.contentId = 0;
            map.cells[i] = c;
        }

        bool[] used = new bool[cellN];
        if (startIdx >= 0) used[startIdx] = true;
        for (int i = 0; i < cellN; i++) if (markerCell[i]) used[i] = true;

        // 原程序生成的特殊格：在编辑器可走格上的原地保留；被树/水挡住或被标记占用的挪到最近空格；
        // 成片普通战斗格（必经/可选）被挡住时直接丢弃，不往编辑器路网上硬塞。
        var moves = new Dictionary<int, int>();
        int relocated = 0, dropped = 0;
        int newBoss = markerBoss;
        var special = new List<int>();
        for (int i = 0; i < cellN; i++)
        {
            var k = oldCells[i].kind;
            if (k != GridCellKind.Walkable && k != GridCellKind.Blocked) special.Add(i);
        }
        // 第一遍：原地保留（旧 Boss 有编辑器 Boss 时让位）
        for (int s = 0; s < special.Count; s++)
        {
            int i = special[s];
            if (i == oldBoss && markerBoss >= 0) continue;
            bool keep = editorWalk[i] && !markerCell[i] && !used[i];
            if (!keep) continue;
            var c = map.cells[i];
            c.kind = oldCells[i].kind;
            c.contentId = oldCells[i].contentId;
            c.weather = oldCells[i].weather;
            map.cells[i] = c;
            used[i] = true;
            if (oldCells[i].kind == GridCellKind.Boss) newBoss = i;
        }
        // 第二遍：搬迁 / 丢弃
        for (int s = 0; s < special.Count; s++)
        {
            int i = special[s];
            var kind = oldCells[i].kind;
            if (i == oldBoss && markerBoss >= 0) continue;
            if (used[i] && map.cells[i].kind == kind) continue;   // 第一遍原地保留
            if (i == oldBoss && newBoss == i) continue;
            bool battleSpawn = kind == GridCellKind.BattleRequired || kind == GridCellKind.BattleOptional;
            if (battleSpawn) { dropped++; continue; }
            int j = NearestFreeWalkable(i, editorWalk, used, cols);
            if (j < 0)
            {
                Debug.LogWarning($"[GridMapEditLoader] 特殊格无处安放，丢弃: kind={kind} col={i % cols} row={i / cols}");
                dropped++;
                continue;
            }
            used[j] = true;
            var c = map.cells[j];
            c.kind = kind;
            c.contentId = oldCells[i].contentId;
            c.weather = oldCells[i].weather;
            map.cells[j] = c;
            moves[i] = j;
            relocated++;
            if (kind == GridCellKind.Boss) newBoss = j;
        }

        // 写入编辑器标记（精英 / Boss / 宝箱）
        for (int i = 0; i < cellN; i++)
        {
            if (!markerCell[i]) continue;
            var c = map.cells[i];
            c.kind = markerKind[i];
            c.contentId = 0;
            map.cells[i] = c;
        }

        // 同步索引列表（营地 / 传送 / 广场中心 / 岔路暗示 / 任务链）
        RemapList(map.campIndices, moves);
        RemapList(map.portalIndices, moves);
        RemapList(map.plazaCenters, moves);
        for (int i = 0; i < map.forkHintCells.Count; i++)
            if (moves.TryGetValue(map.forkHintCells[i], out int nf)) map.forkHintCells[i] = nf;
        for (int i = 0; i < map.forkHintGoals.Count; i++)
            if (moves.TryGetValue(map.forkHintGoals[i], out int ng)) map.forkHintGoals[i] = ng;

        var newQuest = new List<int>();
        for (int q = 0; q < map.questIndices.Count; q++)
        {
            int oi = map.questIndices[q];
            if (oi == oldBoss)
            {
                if (markerBoss >= 0) continue;   // 旧 Boss 让位给编辑器 Boss
                if (newBoss >= 0 && !newQuest.Contains(newBoss)) newQuest.Add(newBoss);
                continue;
            }
            int ni = moves.TryGetValue(oi, out int moved) ? moved : oi;
            if (!newQuest.Contains(ni)) newQuest.Add(ni);
        }
        if (newBoss >= 0 && newBoss < cellN)
        {
            newQuest.Remove(newBoss);
            newQuest.Add(newBoss);
        }
        map.questIndices = newQuest;

        if (startIdx >= 0 && startIdx < cellN)
        {
            map.startCol = startIdx % cols;
            map.startRow = startIdx / cols;
        }
        if (newBoss >= 0 && newBoss < cellN)
        {
            map.bossCol = newBoss % cols;
            map.bossRow = newBoss / cols;
        }

        // 主路按编辑器可走格重算（起点 → Boss 最短四邻路径），区域划分跟着新主路重算。
        var mainPath = BuildMainPath(map, startIdx, newBoss, editorWalk);
        if (mainPath.Count > 0)
        {
            map.mainPathIndices.Clear();
            map.mainPathIndices.AddRange(mainPath);
        }
        GridMapDefs.BuildRouteRegions(map);

        int walkableCount = 0;
        for (int i = 0; i < cellN; i++) if (editorWalk[i]) walkableCount++;
        Debug.Log($"[GridMapEditLoader] 应用编辑器覆盖 ch{chapterId}: {applied}/{cellN} 格表现，可走 {walkableCount} 格，玩法标记 {appliedMark} 处" +
                  $"，重排 {relocated} 处，丢弃普通战斗格 {dropped} 处，起点=({map.startCol},{map.startRow}) Boss=({map.bossCol},{map.bossRow})");
        return applied > 0 || appliedMark > 0;
    }

    static int NearestWalkable(int from, bool[] walk, int cols)
    {
        int fc = from % cols, fr = from / cols;
        int best = -1, bestD = int.MaxValue;
        for (int i = 0; i < walk.Length; i++)
        {
            if (!walk[i]) continue;
            int d = Mathf.Abs(i % cols - fc) + Mathf.Abs(i / cols - fr);
            if (d < bestD) { bestD = d; best = i; }
        }
        return best >= 0 ? best : from;
    }

    static int NearestFreeWalkable(int from, bool[] walk, bool[] used, int cols)
    {
        int fc = from % cols, fr = from / cols;
        int best = -1, bestD = int.MaxValue;
        for (int i = 0; i < walk.Length; i++)
        {
            if (!walk[i] || used[i]) continue;
            int d = Mathf.Abs(i % cols - fc) + Mathf.Abs(i / cols - fr);
            if (d < bestD) { bestD = d; best = i; }
        }
        return best;
    }

    static void RemapList(List<int> list, Dictionary<int, int> moves)
    {
        if (list == null) return;
        for (int i = 0; i < list.Count; i++)
            if (moves.TryGetValue(list[i], out int ni)) list[i] = ni;
    }

    /// <summary>编辑器可走格上的起点→Boss 最短四邻路径（BFS）；不连通时打警告并返回空。</summary>
    static List<int> BuildMainPath(GridMapData map, int startIdx, int goalIdx, bool[] walk)
    {
        var path = new List<int>();
        if (startIdx < 0 || goalIdx < 0 || startIdx >= walk.Length || goalIdx >= walk.Length) return path;
        if (startIdx == goalIdx) { path.Add(startIdx); return path; }
        int n = walk.Length;
        int cols = map.cols;
        var prev = new int[n];
        for (int i = 0; i < n; i++) prev[i] = -2;
        var q = new Queue<int>();
        prev[startIdx] = -1;
        q.Enqueue(startIdx);
        while (q.Count > 0)
        {
            int cur = q.Dequeue();
            if (cur == goalIdx) break;
            int c = cur % cols, r = cur / cols;
            for (int d = 0; d < 4; d++)
            {
                int nc = c + GridMapDefs.DirCol[d], nr = r + GridMapDefs.DirRow[d];
                if (!map.InBounds(nc, nr)) continue;
                int ni = nr * cols + nc;
                if (!walk[ni] || prev[ni] != -2) continue;
                prev[ni] = cur;
                q.Enqueue(ni);
            }
        }
        if (prev[goalIdx] == -2)
        {
            Debug.LogWarning($"[GridMapEditLoader] 编辑器地图起点({startIdx % cols},{startIdx / cols})到 Boss({goalIdx % cols},{goalIdx / cols})不连通，保留旧主路索引");
            return path;
        }
        for (int p = goalIdx; p != -1; p = prev[p]) path.Add(p);
        path.Reverse();
        return path;
    }
}
