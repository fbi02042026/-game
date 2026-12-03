using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>迷雾三态：未探索 / 已探索（视野外，永久记忆）/ 当前视野内。</summary>
public enum GridFogState
{
    Hidden = 0,
    Explored = 1,
    Visible = 2,
}

/// <summary>
/// 探索迷雾（非战争迷雾）：一份 explored 位图永久只增不减，visible 位图随走位重算。
/// <para>🔴 迷雾只影响 UI 渲染：<see cref="GridMapRun"/> 的通行判定绝不读这里。</para>
/// <para>可读序列化：SerializeExplored / RestoreExplored / ToBitList / FromBitList，
/// 供后续存档 double-write（本批不接 SaveData）。</para>
/// </summary>
public class GridMapFog
{
    readonly GridMapData _map;
    bool[] _explored;
    bool[] _visible;

    public event Action OnChanged;

    public GridMapFog(GridMapData map)
    {
        if (map == null || map.cells == null)
        {
            Debug.LogError("[GridMapFog] 地图数据为空，迷雾无法初始化");
            _map = new GridMapData();
            _map.cells = new GridCell[0];
        }
        else
        {
            _map = map;
        }
        _explored = new bool[_map.cells.Length];
        _visible = new bool[_map.cells.Length];
    }

    public GridMapData Map { get { return _map; } }
    public int Cols { get { return _map.cols; } }
    public int Rows { get { return _map.rows; } }

    /// <summary>
    /// 揭开半径：默认 2；雾天 -1；夜晚再 -1；最低 1。
    /// <paramref name="night"/> 默认 false（严格按本批口径只算雾天）；接昼夜时由调用方传 Phase==Night。
    /// </summary>
    public static int RadiusOf(GridWeather weather, bool night = false)
    {
        int r = 2;
        if (weather == GridWeather.Fog) r--;
        if (night) r--;
        return r < 1 ? 1 : r;
    }

    /// <summary>
    /// 走一步后调用：以新坐标为中心按菱形半径揭开，Explored 只增不减，Visible 重算。
    /// </summary>
    public void RevealAt(int col, int row, GridWeather weather, bool night = false)
    {
        RefreshVisible(col, row, RadiusOf(weather, night));
    }

    /// <summary>显式半径版本（供配表覆盖默认半径）。</summary>
    public void RefreshVisible(int col, int row, int radius)
    {
        if (radius < 1) radius = 1;
        Array.Clear(_visible, 0, _visible.Length);
        Mark(col, row, radius, true);
        var h = OnChanged;
        if (h != null) h();
    }

    void Mark(int col, int row, int radius, bool explored)
    {
        if (!_map.InBounds(col, row)) return;
        for (int dr = -radius; dr <= radius; dr++)
        {
            for (int dc = -radius; dc <= radius; dc++)
            {
                if (Math.Abs(dc) + Math.Abs(dr) > radius) continue;
                int c = col + dc;
                int r = row + dr;
                if (!_map.InBounds(c, r)) continue;
                int idx = _map.Index(c, r);
                if (explored) _explored[idx] = true;
                _visible[idx] = true;
            }
        }
    }

    /// <summary>UI 只读查询：可见 > 已探索 > 隐藏。</summary>
    public GridFogState VisibilityOf(int col, int row)
    {
        if (!_map.InBounds(col, row)) return GridFogState.Hidden;
        int idx = _map.Index(col, row);
        if (_visible[idx]) return GridFogState.Visible;
        if (_explored[idx]) return GridFogState.Explored;
        return GridFogState.Hidden;
    }

    public GridFogState VisibilityOfIndex(int cellIndex)
    {
        if (cellIndex < 0 || cellIndex >= _explored.Length) return GridFogState.Hidden;
        if (_visible[cellIndex]) return GridFogState.Visible;
        if (_explored[cellIndex]) return GridFogState.Explored;
        return GridFogState.Hidden;
    }

    /// <summary>🔴 只给 Portal 传送判「已探索」用，不进 CanEnter。</summary>
    public bool IsExplored(int col, int row)
    {
        return _map.InBounds(col, row) && _explored[_map.Index(col, row)];
    }

    public bool IsExploredIndex(int cellIndex)
    {
        return cellIndex >= 0 && cellIndex < _explored.Length && _explored[cellIndex];
    }

    public bool IsVisible(int col, int row)
    {
        return _map.InBounds(col, row) && _visible[_map.Index(col, row)];
    }

    /// <summary>【2026-12-03 探索层】已揭格数：探索度分子（分母=全图格数）。</summary>
    public int CountExplored()
    {
        int n = 0;
        for (int i = 0; i < _explored.Length; i++)
            if (_explored[i]) n++;
        return n;
    }

    // ─────────────────────────────────────────────────────────────
    // 序列化（供后续存档 double-write，本批不接 SaveData）
    // ─────────────────────────────────────────────────────────────

    /// <summary>导出 explored 位图副本（不暴露内部数组）。</summary>
    public bool[] SerializeExplored()
    {
        var copy = new bool[_explored.Length];
        Array.Copy(_explored, copy, _explored.Length);
        return copy;
    }

    /// <summary>恢复 explored 位图；长度不符直接报错中断，不静默截断。</summary>
    public void RestoreExplored(bool[] bits)
    {
        if (bits == null || bits.Length != _explored.Length)
        {
            Debug.LogError("[GridMapFog] 迷雾位图长度不符，拒绝恢复");
            return;
        }
        Array.Copy(bits, _explored, bits.Length);
        Array.Clear(_visible, 0, _visible.Length);
        var h = OnChanged;
        if (h != null) h();
    }

    /// <summary>紧凑位图：每 int 存 32 格，供存档 List&lt;int&gt; 双写。</summary>
    public List<int> ToBitList()
    {
        var list = new List<int>((_explored.Length + 31) / 32);
        for (int start = 0; start < _explored.Length; start += 32)
        {
            int word = 0;
            int end = Math.Min(start + 32, _explored.Length);
            for (int i = start; i < end; i++)
                if (_explored[i]) word |= 1 << (i - start);
            list.Add(word);
        }
        return list;
    }

    /// <summary>从紧凑位图还原；长度不足按 false 处理，多出忽略。</summary>
    public static bool[] FromBitList(List<int> bits, int cellCount)
    {
        var result = new bool[cellCount];
        if (bits == null) return result;
        for (int w = 0; w < bits.Count; w++)
        {
            int word = bits[w];
            for (int b = 0; b < 32; b++)
            {
                int idx = w * 32 + b;
                if (idx >= cellCount) break;
                if ((word & (1 << b)) != 0) result[idx] = true;
            }
        }
        return result;
    }
}
