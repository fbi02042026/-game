using System;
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
            applied++;
        }

        // ── 玩法标记（2026-12-08 主人拍板「精英/Boss/宝箱要真生效」）──
        // marker=0 保留程序生成 kind；只认精英/Boss/宝箱三个，且不往阻挡格放。
        int markerBoss = -1, appliedMark = 0;
        if (stride >= 5)
        {
            for (int i = 0; i < cellN; i++)
            {
                int m = d.cells[i * stride + 4];
                if (m == 0) continue;
                if (m != MarkerElite && m != MarkerBoss && m != MarkerChest) continue;
                var cell = map.cells[i];
                if (cell.kind == GridCellKind.Blocked) continue;   // 岛外/水崖不放玩法格
                cell.kind = (GridCellKind)m;
                map.cells[i] = cell;
                appliedMark++;
                if (m == MarkerBoss) markerBoss = i;
            }
        }

        // Boss 唯一化 + 任务链同步：questIndices 末项必须始终是 Boss 所在格，否则玩家走到终点不触发通关。
        if (markerBoss >= 0 && map.cells[markerBoss].kind == GridCellKind.Boss)
        {
            int oldBoss = map.Index(map.bossCol, map.bossRow);
            if (oldBoss != markerBoss)
            {
                var old = map.cells[oldBoss];
                if (old.kind == GridCellKind.Boss) { old.kind = GridCellKind.Walkable; map.cells[oldBoss] = old; }
                map.bossCol = markerBoss % map.cols;
                map.bossRow = markerBoss / map.cols;
                map.questIndices.Remove(oldBoss);
                map.questIndices.Remove(markerBoss);
                map.questIndices.Add(markerBoss);
                appliedMark++;
            }
        }

        Debug.Log($"[GridMapEditLoader] 应用编辑器覆盖 ch{chapterId}: {applied}/{cellN} 格表现" +
                  (appliedMark > 0 ? $"，玩法标记 {appliedMark} 处" : ""));
        return applied > 0 || appliedMark > 0;
    }
}
