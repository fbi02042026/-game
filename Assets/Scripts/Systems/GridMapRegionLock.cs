using System;

/// <summary>
/// 格子地图「区域锁」运行时状态（2026-12-04 主人拍板整套落地）。
/// <para>· 5 区阶梯（起始营地→林地→裂谷→遗迹→Boss 门）：区 0+1 开局免费开放，区 2~4 按任务节点推进解锁；</para>
/// <para>· 🔴 解锁判定单调、自适应章节节点数、绝不死锁：完成第 N 个任务节点 → 解锁第 N 区
///   （阈值 = min(区号, questCount-1)，最后一区=Boss 区在完成倒数第二节点后开，留 Boss 可打）；</para>
/// <para>· 🔴 通行判定唯一出口：本类把 <c>IsLocked</c> 钩子注入 <see cref="GridMapData.IsLocked"/>，
///   <see cref="GridMapData.CanEnter"/> 读它 → 走位 TryWalk 与 A* 寻路自动绕开锁区；生成期不注入，不受影响；</para>
/// <para>· 迷雾/解锁位图与 <see cref="GridMapFog"/> 同口径：本批只做运行时状态 + 可序列化接口，不接 SaveData；</para>
/// <para>· 纯运行时，不碰 UI / 预制体 / 表 / 存档，同 seed 同结果。</para>
/// </summary>
public class GridMapRegionLock
{
    readonly GridMapData _map;
    readonly int _regionCount;
    bool[] _unlocked;
    int _questCount;

    public event Action<int> OnRegionUnlocked;

    public GridMapRegionLock(GridMapData map, int questCount)
    {
        _map = map;
        _questCount = questCount < 0 ? 0 : questCount;
        _regionCount = 5;   // 定稿 §6：营地/林地/裂谷/遗迹/Boss 五区
        _unlocked = new bool[_regionCount];
        _unlocked[0] = true;   // 起始营地免费
        // 【2026-12-06 主人拍板「默认的区域还是有点小 一点也没有探索的空间」】开局默认再开放区 1：
        // 区 0 仅占地图 20%（regionCuts 0;0.20），起步探索空间太小 → 开局解锁前两区（约占 40%），
        // 区 2~4 仍按任务节点/钥匙解锁，五区结构与配表不动。
        _unlocked[1] = true;
        if (_map != null) _map.IsLocked = this.IsLocked;
    }

    public int RegionCount { get { return _regionCount; } }
    public int QuestCount { get { return _questCount; } }

    /// <summary>第 r 区是否已解锁（越界按锁住处理，防误放行）。</summary>
    public bool IsUnlocked(int r)
    {
        return r >= 0 && r < _unlocked.Length && _unlocked[r];
    }

    /// <summary>
    /// 【2026-12-05 钥匙制】钥匙解锁某区：单调只增，不重复触发 OnRegionUnlocked。
    /// 由 GridMapKeyWallet.TryUnlock 调用，不与 ApplyQuestProgress 混用。
    /// </summary>
    public void UnlockRegion(int r)
    {
        if (r < 0 || r >= _unlocked.Length || _unlocked[r]) return;
        _unlocked[r] = true;
        var h = OnRegionUnlocked;
        if (h != null) h(r);
    }

    /// <summary>某格所在区是否已解锁。索引越界回 0 区（营地）。</summary>
    public bool IsCellUnlocked(int cellIndex)
    {
        if (_map == null) return true;
        int r = GridMapDefs.RegionOf(_map, cellIndex);
        return IsUnlocked(r);
    }

    /// <summary>注入 CanEnter 的判定：锁区格不可通行。生成期不注入，故生成不受影响。</summary>
    public bool IsLocked(int col, int row)
    {
        if (_map == null || !_map.InBounds(col, row)) return false;
        int r = GridMapDefs.RegionOf(_map, _map.Index(col, row));
        return !IsUnlocked(r);
    }

    /// <summary>该格是否锁区（给 UI 藏图标 / 弹条件卡用）。</summary>
    public bool IsCellLocked(int cellIndex)
    {
        return !IsCellUnlocked(cellIndex);
    }

    /// <summary>
    /// 【唯一对外解锁入口】按当前已完成任务节点数推进解锁；返回本次新解锁的区号（无则 null）。
    /// 🔴 单调只增不减，重复传同一 progress 不会重复触发 OnRegionUnlocked。
    /// </summary>
    public int[] ApplyQuestProgress(int questIndex)
    {
        bool[] before = (bool[])_unlocked.Clone();
        int done = questIndex < 0 ? 0 : questIndex;
        for (int r = 1; r < _regionCount; r++)
        {
            if (_unlocked[r]) continue;
            int need = Math.Min(r, Math.Max(0, _questCount - 1));
            if (done < need) break;
            _unlocked[r] = true;
        }
        int n = 0;
        for (int r = 0; r < _regionCount; r++) if (_unlocked[r] && !before[r]) n++;
        if (n == 0) return null;
        int[] newly = new int[n];
        int k = 0;
        for (int r = 0; r < _regionCount; r++)
            if (_unlocked[r] && !before[r]) newly[k++] = r;
        var h = OnRegionUnlocked;
        if (h != null)
            for (int i = 0; i < newly.Length; i++) h(newly[i]);
        return newly;
    }

    // ── 序列化（与 GridMapFog 同口径：接口先备好，本批不接 SaveData）──

    /// <summary>解锁位图转紧凑 int（每区 1 bit）。</summary>
    public int SerializeBits()
    {
        int w = 0;
        for (int r = 0; r < _unlocked.Length; r++) if (_unlocked[r]) w |= 1 << r;
        return w;
    }

    /// <summary>从紧凑 int 还原；0 区恒解锁。</summary>
    public void RestoreBits(int bits)
    {
        for (int r = 0; r < _unlocked.Length; r++)
            _unlocked[r] = r == 0 || (bits & (1 << r)) != 0;
    }
}
