using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// GridMapUI「点击格子 → 先确认再走」分片（2026-12-03 主人拍板）：
/// <para>· 普通格：点击直接走，不确认（原行为）；</para>
/// <para>· 事件/战斗格：点击先弹「看看是什么」确认窗（图标+标题+正文，取消就不走）——
///   玩家只是想看看事件是什么，不该被强制拉过去；想过去再点确认；</para>
/// <para>· 战斗格（可选/精英）确认「过去打」后：走到自动迎战，不再弹第二次「迎战/绕开」；
///   中途改点别处（StopWalk）自动作废确认，回到到达弹窗的老流程；</para>
/// <para>· 必打/Boss 确认后走到照旧直接进战斗（状态机本来就不过弹窗）；</para>
/// <para>· 遭遇战（走路随机遇敌）不确认：toast 提示后直接进战斗（OnBattleRequested 里）。</para>
/// <para>· 确认窗走「首领确认窗」新皮（GridMapPopupUI.ShowLeader，prefab 版，文案/图标零新资源）。</para>
/// </summary>
public partial class GridMapUI
{
    /// <summary>点过「过去打」、等走到自动迎战的格子（-1 = 无）。StopWalk 即作废。</summary>
    int _autoAcceptOptionalIdx = -1;

    /// <summary>
    /// 这一格点击要不要先弹确认再走？🔴 普通格绝不确认（保持点哪走哪的爽快）；
    /// 已消耗/已打过的格不确认（回头路不骚扰）；点自己脚下不确认。
    /// </summary>
    bool NeedWalkConfirm(int idx, GridCell cell)
    {
        if (_run == null) return false;
        if (idx == _run.CurCellIndex) return false;
        if (cell.consumed) return false;
        switch (cell.kind)
        {
            case GridCellKind.BattleRequired:
            case GridCellKind.BattleOptional:
            case GridCellKind.Elite:
            case GridCellKind.Boss:
                return !_run.IsBattleCleared(idx);
            case GridCellKind.Shop:
            case GridCellKind.Rest:
            case GridCellKind.Camp:
            case GridCellKind.Portal:
            case GridCellKind.Story:
            case GridCellKind.Event:
            case GridCellKind.Chest:
            case GridCellKind.Gamble:
            case GridCellKind.Corrupt:
            case GridCellKind.Spot:
                return true;
            case GridCellKind.Walkable:
                return _run.WanderIconAt(idx);   // 游荡怪蹲着：按精英口径确认
            default:
                return false;                     // Blocked 等走不进去，无从确认
        }
    }

    /// <summary>
    /// 点击事件/战斗格的确认窗：把「这一格是什么」直接演给玩家看（图标+标题+正文），
    /// 取消就原地不动——满足主人「只想看看是什么，不想被强制走过去」。
    /// </summary>
    void ShowWalkConfirm(int col, int row, int idx)
    {
        StopWalk();   // 新意图：停掉正在走的旧路径（顺带作废旧的自动迎战标记）

        // 【自检 2026-12-03】不可达（隔着山/堵死）的格子不该弹窗——点了「过去看看」也走不了没反馈。
        // 与普通格同款沉默：清掉旧圆点就完事。
        List<int> path = FindPath(_run.CurCellIndex, idx);
        if (path == null || path.Count < 2) { ClearPath(); return; }

        var cell = _run.Data.Get(col, row);
        bool wander = cell.kind == GridCellKind.Walkable && _run.WanderIconAt(idx);
        GridCellKind kind = wander ? GridCellKind.Elite : cell.kind;

        string title;
        string body;
        bool isBattle;
        switch (kind)
        {
            case GridCellKind.BattleRequired:
                title = "敌人拦路";
                body = "敌人把路堵死了，过去就开打。";
                isBattle = true;
                break;
            case GridCellKind.BattleOptional:
                title = "有敌人";
                body = "前面有敌人，过去就开打，打赢有奖励。";
                isBattle = true;
                break;
            case GridCellKind.Elite:
                title = "精英出没";
                body = "这头不好惹，打赢奖励丰厚。";
                isBattle = true;
                break;
            case GridCellKind.Boss:
                title = "Boss 盘踞";
                body = "这一章的大家伙就在前面，准备好了再过去。";
                isBattle = true;
                break;
            case GridCellKind.Camp:
                title = "营地";
                body = "前面有个营地，可以歇脚过夜。";
                isBattle = false;
                break;
            case GridCellKind.Gamble:
                title = "赌局";
                body = "有人摆着赌桌，过去碰碰运气？";
                isBattle = false;
                break;
            case GridCellKind.Spot:
                title = "有东西可以捡";
                body = "过去搜刮一下。";
                isBattle = false;
                break;
            default:
                // 事件类：标题/正文/图标走 grid_map_event.csv（同踩上后的告知窗一套真源）
                title = GridMapEventNotice.TitleOf(kind, cell.contentId);
                body = GridMapEventNotice.BodyOf(kind, cell.contentId);
                isBattle = false;
                break;
        }

        Sprite icon;
        if (isBattle)
        {
            icon = GetIcon(kind);
        }
        else
        {
            icon = GetIconByName(GridMapEventNotice.IconNameOf(cell.contentId));
            if (icon == null) icon = GetIcon(kind);
        }

        // 【2026-12-05 主人拍板】战斗/事件确认统一换「首领确认窗」新皮（GridMapPopupUI，prefab 版）；
        // 战力行取 RunLoadout.TotalPower()（战斗侧真源）；取不到（0）就不显示战力行，不造数。
        int power = RunLoadout.TotalPower();
        GridMapPopupUI.ShowLeader(title, body,
            power > 0 ? power.ToString() : null, icon, isBattle,
            () =>
            {
                OnTileClickedWalk(col, row, idx);
                // 走路成功才挂自动迎战标记；不可达没走成就不挂，免得下次路过误开打
                if (isBattle && (kind == GridCellKind.BattleOptional || kind == GridCellKind.Elite)
                    && _walkPath.Count >= 2)
                    _autoAcceptOptionalIdx = idx;
                // 【自检 2026-12-03】到达会弹 ShowNotice 的种类（传送/侵蚀/剧情/事件）预写 _noticeShown：
                // 内容在确认窗已经给玩家看过了，踩上别再弹一遍一模一样的。
                // 🔴 宝箱/歇脚/采集不预写——MaybeShowCellNotice 的领奖分支排在 _noticeShown 判定后面，
                //    预挡会吞掉发奖；商店到店开店、营地/赌格专属窗也不走告知窗，不受影响。
                if (!isBattle
                    && (kind == GridCellKind.Portal || kind == GridCellKind.Corrupt
                        || kind == GridCellKind.Story || kind == GridCellKind.Event))
                    _noticeShown.Add(idx);
            });
    }
}
