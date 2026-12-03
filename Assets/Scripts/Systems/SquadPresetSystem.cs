using System.Collections.Generic;
using UnityEngine;

/// <summary>【2026-12-02 B4】配置槽2/3的 JsonUtility 落盘载体（队列1 仍用 mercDrawPoolEntries）。</summary>
[System.Serializable]
public class SquadPresetEntries
{
    public System.Collections.Generic.List<StringIdEntry> queue2 = new System.Collections.Generic.List<StringIdEntry>();
    public System.Collections.Generic.List<StringIdEntry> queue3 = new System.Collections.Generic.List<StringIdEntry>();
}

/// <summary>
/// 三套队伍配置槽（2026-12-02 · B4-UI）。
/// <para>数据落点唯一：队列1 = <see cref="SaveData.mercDrawPool"/>（沿用旧字段，B1 进本名单也读它），
/// 队列2 / 3 = <see cref="SaveData.squadQueue2"/> / <see cref="SaveData.squadQueue3"/>（落盘镜像由
/// <see cref="SaveData.squadPresetEntries"/> 承载）。本类只做判定与写入，不持有第二份状态。</para>
/// </summary>
public static class SquadPresetSystem
{
    /// <summary>配置槽数量（3 套：万金油 / 菜刀 / 防反）。</summary>
    public const int Count = 3;

    /// <summary>每套 3 人，与 RunLoadout.MaxRunMercs 同口径。</summary>
    public const int Size = 3;

    /// <summary>取指定配置槽的运行时队列（直接返回存档里的活 List，写入即改存档）。</summary>
    public static List<string> QueueOf(SaveData data, int index)
    {
        if (data == null) return null;
        if (index == 0) return data.mercDrawPool ?? (data.mercDrawPool = new List<string>());
        if (index == 1) return data.squadQueue2 ?? (data.squadQueue2 = new List<string>());
        if (index == 2) return data.squadQueue3 ?? (data.squadQueue3 = new List<string>());
        Debug.LogError("[SquadPresetSystem] 配置槽下标越界：" + index);
        return null;
    }

    /// <summary>
    /// 配置槽是否可用。第 1 套恒开；第 2 套通关第 1 章；第 3 套花 100 钻（旧「第 5 格」付费位复用）。
    /// </summary>
    public static bool IsUnlocked(SaveData data, int index)
    {
        if (data == null) return false;
        if (index == 0) return true;
        if (index == 1) return data.HasTrulyClearedChapter(1);
        if (index == 2) return data.drawPoolPaidUnlock;
        return false;
    }

    /// <summary>未解锁时点页签的提示文案（唯一出口）。</summary>
    public static string LockHint(int index)
    {
        if (index == 1) return "通关第 1 章后开启队列2";
        if (index == 2) return "花费 " + SaveData.DrawPoolPaidUnlockCost + " 钻石解锁队列3";
        return "";
    }

    /// <summary>第 3 套是否可花钻解锁：需先通关第 1 章（队列2 已开）且未买过。</summary>
    public static bool CanUnlockQueue3(SaveData data)
        => data != null && !data.drawPoolPaidUnlock && IsUnlocked(data, 1);

    /// <summary>花钻解锁第 3 套（扣钻由 UI 负责，这里只置存档位）。</summary>
    public static void MarkQueue3Unlocked(SaveData data)
    {
        if (data != null) data.MarkDrawPoolPaidUnlock();
    }

    /// <summary>这个佣兵上阵在哪一套（0/1/2）；-1 = 没上阵。跨队列去重的唯一判据。</summary>
    public static int QueueIndexOf(SaveData data, string hireId)
    {
        if (data == null || string.IsNullOrEmpty(hireId)) return -1;
        for (int i = 0; i < Count; i++)
        {
            var q = QueueOf(data, i);
            if (q != null && q.Contains(hireId)) return i;
        }
        return -1;
    }

    /// <summary>空位直接上阵；队列满 / 已在任意队列 / 未拥有 → 返回 false（不静默兜底）。</summary>
    public static bool TryDeploy(SaveData data, int index, string hireId)
    {
        var q = QueueOf(data, index);
        if (q == null || string.IsNullOrEmpty(hireId)) return false;
        if (data.unlockedMercIds == null || !data.unlockedMercIds.Contains(hireId)) return false;
        if (QueueIndexOf(data, hireId) >= 0) return false;
        if (q.Count >= Size) return false;
        q.Add(hireId);
        data.SyncSquadPresetEntries();
        return true;
    }

    /// <summary>满员换下：把指定下标换成新人；跨队列重复一律拒绝（原位替换，不追加队尾）。</summary>
    public static bool TryReplace(SaveData data, int index, int slotIndex, string hireId)
    {
        var q = QueueOf(data, index);
        if (q == null || slotIndex < 0 || slotIndex >= q.Count) return false;
        if (string.IsNullOrEmpty(hireId)) return false;
        if (data.unlockedMercIds == null || !data.unlockedMercIds.Contains(hireId)) return false;
        if (QueueIndexOf(data, hireId) >= 0) return false;
        q[slotIndex] = hireId;
        data.SyncSquadPresetEntries();
        return true;
    }
}
