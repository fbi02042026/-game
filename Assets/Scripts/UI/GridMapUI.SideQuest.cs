using System.Collections;
using UnityEngine;

/// <summary>
/// GridMapUI 支线线索链（2026-12-06 拍板方案 1：局内自闭环）：
/// 点支线格 → 播 2 拍剧情 → 弹带「前往」的线索卡 → 圆点指向现成的精英 / 可选战斗格 →
/// 打赢回图 → 收尾剧情 + 已落盘的金币 / 天赋石。
/// <para>🔴 一章一条线，状态真源在 GridMapRun.SideQuest.cs；这里只做触发、指引和播报，不写结算。</para>
/// <para>🔴 不新增格子 / 配表 / prefab，全部复用现成出口（GridMapPopupUI、DrawPathDots、StoryDirector）。</para>
/// </summary>
public partial class GridMapUI
{
    /// <summary>
    /// 点支线格：未接 → 剧情 + 线索卡；追线索中 → 重铺圆点并说明进度；已完成 → 只报状态。
    /// 🔴 只有"接线索"这一次播剧情，回头路不重复打扰（与 12-05「点图标才弹」口径一致）。
    /// </summary>
    void ShowSideQuestCard(int idx)
    {
        if (_run == null) return;
        var cell = _run.Data.cells[idx];
        Sprite icon = GetIconByName(GridMapEventNotice.IconNameOf(cell.contentId));
        if (icon == null) icon = GetIcon(GridCellKind.SideQuest);

        if (_run.SideQuestStage == GridMapRun.SideQuestDone)
        {
            UIManager.Instance?.ShowToast("这条支线已经办完了。");
            return;
        }
        if (_run.SideQuestStage == GridMapRun.SideQuestTracking)
        {
            GuideToSideQuestTarget();
            UIManager.Instance?.ShowToast("线索还在追：跟着圆点走，打赢守着东西的家伙。");
            return;
        }

        int target;
        if (!_run.TryAcceptSideQuest(idx, out target))
        {
            // 缺真值就报出来，不造一个假目标骗玩家跑空路（铁律 10：不兜底）
            Debug.LogError("[GridMapSideQuest] 接线索失败：图上没有可打的精英/战斗格 cell=" + idx);
            GridMapEventNotice.Show(GridCellKind.SideQuest, icon, cell.contentId);
            return;
        }

        int gold, stones;
        _run.SideQuestReward(out gold, out stones);
        GridMapSideQuestStory.PlayClue(_run.ChapterId, () =>
        {
            if (_run == null) return;
            GridMapPopupUI.ShowQuest("字条上的线索",
                "跟着圆点找过去，打赢守着东西的那头家伙。",
                stones, gold, GuideToSideQuestTarget);
        });
    }

    /// <summary>支线圆点指引：复用主线同款 A* 圆点，走一步消一个——"按线索一步步走"。</summary>
    void GuideToSideQuestTarget()
    {
        if (_run == null) return;
        int target = _run.SideQuestTargetCell;
        if (target < 0 || target >= _run.Data.cells.Length) return;

        StopWalk();
        // 支线圆点接管指引：关掉主线罗盘，否则走一步 AutoGuideToCurrentQuest 会把线索圆点重铺成主线
        _autoGuide = false;
        _guideManuallyTriggered = false;
        ClearPath();
        DrawPathDots(FindPath(_run.CurCellIndex, target));
        int col = target % _run.Data.cols;
        int row = target / _run.Data.cols;
        if (_marker != null) _marker.PlayAt(TileCenter(col, row));
    }

    /// <summary>战后回图播收尾剧情：由 GridMapBattleSession 在 loading 遮罩收完后调。</summary>
    public void PlaySideQuestOutro()
    {
        StartCoroutine(PlaySideQuestOutroRoutine());
    }

    IEnumerator PlaySideQuestOutroRoutine()
    {
        yield return null;
        GridMapSideQuestStory.PlayOutro(_run != null ? _run.ChapterId : 1, null);
    }
}
