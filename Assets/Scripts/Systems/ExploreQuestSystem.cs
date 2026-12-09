using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 探索任务系统（2026-12-09 主人拍板：探索地图内独立入口，不进主界面任务面板）。
/// <para>职责：读 quest.csv category=探索 行 → 追踪 explore_kill_elite 进度 → 达标结算发金币。</para>
/// <para>探索任务不进主线链、不阻塞主线；按章内累计验收，一关一次无重打。</para>
/// <para>🔴 三处同步铁律同主线：QuestTable 读表 + 本系统 ProgressOf + UI 渲染。</para>
/// </summary>
public static class ExploreQuestSystem
{
    /// <summary>探索任务状态变化（完成）→ UI 刷新。</summary>
    public static event Action OnChanged;

    static SaveData Data => SaveSystem.Instance != null ? SaveSystem.Instance.Data : null;

    /// <summary>探索任务运行时视图（给 UI 用）。</summary>
    public struct ExploreQuestView
    {
        public string id;
        public string title;
        public int chapter;
        public int progress;
        public int need;
        public int rewardGold;
        public bool done;
        /// <summary>当前该做的那一条（按章内顺序，第一条未完成的）。</summary>
        public bool isCurrent;
    }

    /// <summary>某章全部探索任务视图；第一条未完成的标 isCurrent。</summary>
    public static List<ExploreQuestView> ChapterViews(int chapter)
    {
        var list = new List<ExploreQuestView>();
        var rows = QuestTable.ExploreRows();
        bool currentAssigned = false;

        for (int i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            if (row.chapter != chapter) continue;

            int need = row.targetCount > 0 ? row.targetCount : 1;
            int prog = Math.Min(need, ProgressOf(row));
            bool done = IsDoneId(row.id);

            var v = new ExploreQuestView
            {
                id = row.id,
                title = row.title,
                chapter = row.chapter,
                need = need,
                progress = done ? need : prog,
                rewardGold = row.rewardGold,
                done = done,
                isCurrent = false
            };
            if (!done && !currentAssigned)
            {
                v.isCurrent = true;
                currentAssigned = true;
            }
            list.Add(v);
        }
        return list;
    }

    /// <summary>当前该做的那一条探索任务（当前章）；本章全做完返回 null。</summary>
    public static ExploreQuestView? CurrentView()
    {
        var d = Data;
        if (d == null) return null;
        int chapter = MainQuestSystem.CurrentChapter();
        var list = ChapterViews(chapter);
        for (int i = 0; i < list.Count; i++)
            if (list[i].isCurrent) return list[i];
        return null;
    }

    /// <summary>探索任务进度（explore_kill_elite）：本章精英击杀数（基线法零新增字段，直接读 chapterExploreKill）。</summary>
    static int ProgressOf(QuestTable.Row row)
    {
        var d = Data;
        if (d == null || row.targetType != "explore_kill_elite") return 0;
        if (d.chapterExploreKill == null || row.chapter < 0 || row.chapter >= d.chapterExploreKill.Length) return 0;
        return d.chapterExploreKill[row.chapter];
    }

    static bool IsDoneId(string id)
    {
        var d = Data;
        if (d == null || d.exploreQuestDone == null) return false;
        return d.exploreQuestDone.Contains(id);
    }

    /// <summary>
    /// 格子地图精英/Boss 战胜回调（GridMapBattleSession.TryFinish won=true 且 elite/boss 时调）。
    /// 本章探索精英击杀 +1 → 落盘 → 达标结算发金币。
    /// </summary>
    public static void NotifyExploreKill(int chapter)
    {
        var d = Data;
        if (d == null || chapter < 0 || chapter >= 9) return;
        if (d.chapterExploreKill == null) d.chapterExploreKill = new int[9];
        d.chapterExploreKill[chapter]++;
        SaveSystem.Instance?.Save();

        // 达标结算：本章探索任务按顺序完成第一条未完成的
        SettleChapter(chapter);
    }

    /// <summary>本章探索任务结算：按顺序完成第一条未完成的（达标即完成，发金币）。</summary>
    static void SettleChapter(int chapter)
    {
        var d = Data;
        if (d == null) return;
        var rows = QuestTable.ExploreRows();
        for (int i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            if (row.chapter != chapter) continue;
            if (IsDoneId(row.id)) continue;

            int need = row.targetCount > 0 ? row.targetCount : 1;
            if (ProgressOf(row) < need) continue;   // 还没达标

            // 完成：标 done + 发金币
            if (d.exploreQuestDone == null) d.exploreQuestDone = new List<string>();
            d.exploreQuestDone.Add(row.id);
            if (row.rewardGold > 0)
                ResourceWallet.Add(ResourceWallet.ResourceType.Gold, row.rewardGold, save: true, notify: true);
            SaveSystem.Instance?.Save();

            Debug.Log("[ExploreQuest] done: " + row.id + " gold=" + row.rewardGold);
            OnChanged?.Invoke();
            return;   // 一次只完成一条
        }
    }

    /// <summary>每 0.5s 由 UI 驱动：轮询当前章探索任务达标即结算（防漏）。</summary>
    public static void Tick()
    {
        var d = Data;
        if (d == null) return;
        int chapter = MainQuestSystem.CurrentChapter();
        SettleChapter(chapter);
    }
}
