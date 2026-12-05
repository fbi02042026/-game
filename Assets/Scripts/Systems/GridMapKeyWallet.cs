using System;
using UnityEngine;

/// <summary>
/// 格子地图「钥匙钱包」（2026-12-05 主人拍板钥匙制）：
/// <para>· 一章一钱包：进图创建，出图丢弃（不跨章、不存档）；</para>
/// <para>· 钥匙来源：任务完成 +1、遭遇战胜 15% 掉 1；</para>
/// <para>· 全区域开放后不再掉钥匙（让玩家刷，数量可以多点）；</para>
/// <para>· 消耗：点击锁区 → 弹解锁弹窗 → 够数就花钥匙开，不够提示差几把；</para>
/// <para>· 纯运行时，不碰存档 / UI / 预制体。</para>
/// </summary>
public class GridMapKeyWallet
{
    /// <summary>各区解锁所需钥匙数（区 0 恒免费）。递增：5/8/12/16。</summary>
    static readonly int[] RegionKeyCost = { 0, 5, 8, 12, 16 };

    readonly GridMapRegionLock _lock;
    int _count;
    readonly System.Random _rnd = new System.Random();

    public GridMapKeyWallet(GridMapRegionLock regionLock)
    {
        _lock = regionLock;
    }

    public int Count { get { return _count; } }

    /// <summary>某区解锁需要多少钥匙（区 0 = 0）。</summary>
    public static int CostOf(int region)
    {
        return region >= 0 && region < RegionKeyCost.Length ? RegionKeyCost[region] : 0;
    }

    /// <summary>全区域是否已开放（不再掉钥匙）。</summary>
    public bool AllRegionsOpened
    {
        get
        {
            if (_lock == null) return true;
            for (int r = 1; r < _lock.RegionCount; r++)
                if (!_lock.IsUnlocked(r)) return false;
            return true;
        }
    }

    /// <summary>任务完成：+1 钥匙（全区域已开则不掉）。</summary>
    public void OnQuestCompleted()
    {
        if (AllRegionsOpened) return;
        _count++;
    }

    /// <summary>遭遇战胜：15% 掉 1 钥匙（全区域已开则不掉）。</summary>
    public void OnEncounterWon()
    {
        if (AllRegionsOpened) return;
        if (_rnd.NextDouble() < 0.15f) _count++;
    }

    /// <summary>尝试用钥匙解锁某区：够数就扣钥匙并解锁，返回 true；不够返回 false。</summary>
    public bool TryUnlock(int region)
    {
        if (_lock == null) return false;
        if (_lock.IsUnlocked(region)) return true;   // 已解锁
        int cost = CostOf(region);
        if (_count < cost) return false;
        _count -= cost;
        _lock.UnlockRegion(region);
        return true;
    }

    /// <summary>当前钥匙够不够解锁某区（纯查询，不扣）。</summary>
    public bool CanUnlock(int region)
    {
        return _count >= CostOf(region);
    }
}
