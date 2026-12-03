using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// GridMapRun「小生物装饰」分片（2026-12-03 主人给的 CritterFrames 素材）：
/// 全图撒 8~12 只装饰小动物（按 critter_spawn.csv 章节生态表掷点，兔子不进墓地）。
/// <para>· 纯表现层：不占格子 kind、不进 CanEnter、不进存档（本局内，与游荡精英同口径）；</para>
/// <para>· 玩家走近 1 格（八邻）/ 点击它所在格 → UI 触发逃跑动画，跑完置 gone，本局不再出现；</para>
/// <para>· 宝箱格不再由 tile 画旧图标（IconKindOf 特判），改由 UI 层按本分片的色档画新插画；</para>
/// <para>🔴 掷点全走 _rollRnd（seed 派生），同 seed 同图同生物，可复现可验收。</para>
/// </summary>
public partial class GridMapRun
{
    const int CritterCountMin = 8;    // 全图目标数量下限
    const int CritterCountMax = 12;   // 上限（含）
    const int CritterSpacing = 3;     // 生物互相最小曼哈顿距离
    const int CritterSpawnDistMin = 4;// 离出生点最小距离（出生视野圈外才有惊喜）

    public struct CritterInst
    {
        public int cellIndex;
        public string critterId;
        public bool gone;
        public bool flipX;   // 图源统一朝左：true = 镜像朝右。生成时 50% 掷点 → 左右都有（主人 12-03 口径）
    }

    List<CritterInst> _critters;
    bool _crittersInit;

    /// <summary>
    /// Generate 后调（必须在 InitWander 之后——游荡格已定才好避开）。幂等。
    /// 候选格口径照游荡怪：普通 Walkable、避开主路/营地/传送/任务/暗示口，
    /// 另避采集散点（Spot≠Walkable 天然排除）与游荡格本身。
    /// </summary>
    public void InitCritters()
    {
        if (_crittersInit) return;
        _crittersInit = true;
        _critters = new List<CritterInst>();

        GridMapData data = _data;
        var mainSet = new HashSet<int>(data.mainPathIndices);
        var picked = new List<int>();
        int startIdx = data.Index(data.startCol, data.startRow);
        int count = CritterCountMin + _rollRnd.Next(CritterCountMax - CritterCountMin + 1);

        for (int i = 0; i < data.cells.Length && picked.Count < count; i++)
        {
            if (data.cells[i].kind != GridCellKind.Walkable) continue;
            if (mainSet.Contains(i)) continue;   // 主路保持干净：罗盘直指的路上不分心
            if (data.campIndices.Contains(i) || data.portalIndices.Contains(i)) continue;
            if (data.questIndices.Contains(i) || data.forkHintCells.Contains(i)) continue;
            if (i == _wanderCellIndex) continue; // 游荡精英格不重叠
            if (ManhattanDist(i, startIdx) < CritterSpawnDistMin) continue;
            bool ok = true;
            for (int k = 0; k < picked.Count; k++)
            {
                if (ManhattanDist(i, picked[k]) < CritterSpacing) { ok = false; break; }
            }
            if (!ok) continue;

            string id = CritterDefs.PickCritter(_chapterId, _rollRnd);
            if (string.IsNullOrEmpty(id)) continue;   // 该章没配 → 不硬塞
            picked.Add(i);
            _critters.Add(new CritterInst
            {
                cellIndex = i,
                critterId = id,
                gone = false,
                flipX = _rollRnd.Next(2) == 1,   // 朝向别全都一致：左右各一半
            });
        }
        Debug.Log("[GridMapRun] 小生物已撒 " + _critters.Count + " 只（目标 " + count + "）");
    }

    /// <summary>这一格有没有没跑掉的生物（游荡怪挪位避让 / UI 排查用）。</summary>
    public bool HasCritterAt(int idx)
    {
        if (_critters == null) return false;
        for (int i = 0; i < _critters.Count; i++)
        {
            if (!_critters[i].gone && _critters[i].cellIndex == idx) return true;
        }
        return false;
    }

    /// <summary>取这一格的生物 id（没有 / 已跑 → null；UI 重建实体用）。</summary>
    public string CritterIdAt(int idx)
    {
        if (_critters == null) return null;
        for (int i = 0; i < _critters.Count; i++)
        {
            if (!_critters[i].gone && _critters[i].cellIndex == idx) return _critters[i].critterId;
        }
        return null;
    }

    /// <summary>取这一格生物的朝向（false = 图源原样朝左，true = 镜像朝右）；没有生物 → false。</summary>
    public bool CritterFlipAt(int idx)
    {
        if (_critters == null) return false;
        for (int i = 0; i < _critters.Count; i++)
        {
            if (!_critters[i].gone && _critters[i].cellIndex == idx) return _critters[i].flipX;
        }
        return false;
    }

    /// <summary>吓跑记账（UI 逃跑动画结束时调）：置 gone，本局不再出现。</summary>
    public void MarkCritterGone(int idx)
    {
        if (_critters == null) return;
        for (int i = 0; i < _critters.Count; i++)
        {
            if (_critters[i].cellIndex != idx || _critters[i].gone) continue;
            var c = _critters[i];
            c.gone = true;
            _critters[i] = c;
            return;
        }
    }

    /// <summary>
    /// 宝箱视觉色档（UI 用它取四色插画）：0 棕 / 1 蓝 / 2 紫 / 3 红，按行所属区越深越贵重；
    /// -1 = 这格不是宝箱 / 已开过（开过的不再画实体，tile 侧 IconKindOf 已特判不画旧图标）。
    /// </summary>
    public int ChestColorAt(int idx)
    {
        if (_data == null || idx < 0 || idx >= _data.cells.Length) return -1;
        if (_data.cells[idx].kind != GridCellKind.Chest || _data.cells[idx].consumed) return -1;
        int region = GridMapDefs.RegionOfRow(_data, idx / _data.cols);
        if (region < 0) region = 0;
        if (region > 4) region = 4;
        return region <= 1 ? 0 : region == 2 ? 1 : region == 3 ? 2 : 3;
    }
}
