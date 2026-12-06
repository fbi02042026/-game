using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// GridMapUI「点击格子 → 先确认再走」分片（2026-12-03 主人拍板）：
/// <para>· 普通格：点击直接走，不确认（原行为）；</para>
/// <para>· 事件格：点击先弹「看看是什么」确认窗（图标+标题+正文，取消就不走）——
///   玩家只是想看看事件是什么，不该被强制拉过去；想过去再点确认；</para>
/// <para>· 🔴 战斗格（必打/可选/精英/Boss）2026-12-06 主人拍板改口径：点击不再弹确认，
///   点哪走哪，棋子走到该格（格心到位）再按到达链路弹战斗弹窗/直接进战斗
///   （OnBattleRequested / OnOptionalBattleOffered 本来就以走到地块为准）；</para>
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
        // 【2026-12-06 主人「点击地块不要立即弹窗，移动到该地块再弹，以地块为触发条件弹窗」】
        // 唯一例外：未解锁区走不过去，OnTileClicked 前置已单独弹钥匙窗（原逻辑不变）。
        // 其余能走的地块（商店/事件/宝箱/剧情/传送/侵蚀等）一律点击直接铺路走过去，
        // 到达时由 OnRunCellEntered → MaybeShowCellNotice / 专属战斗·营地·赌格出口弹窗。
        return false;
    }

    /// <summary>
    /// 点击事件格的确认窗：把「这一格是什么」直接演给玩家看（图标+标题+正文），
    /// 取消就原地不动——满足主人「只想看看是什么，不想被强制走过去」。
    /// （战斗格 2026-12-06 起不走这里：点击直接走，到达再弹战斗弹窗。）
    /// </summary>
    void ShowWalkConfirm(int col, int row, int idx)
    {
        StopWalk();   // 新意图：停掉正在走的旧路径（顺带作废旧的自动迎战标记）

        // 【自检 2026-12-03】不可达（隔着山/堵死）的格子不该弹窗——点了「过去看看」也走不了没反馈。
        // 【2026-12-06】与 Walk.cs 同口径：真不可达弹一条普通 toast（点自己脚下那格已被
        // NeedWalkConfirm 拦掉，走不到这里），不再静默清圆点就完事。
        List<int> path = FindPath(_run.CurCellIndex, idx);
        if (path == null || path.Count < 2)
        {
            ClearPath();
            NotifyUnreachable();
            return;
        }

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
            // 🔴【2026-12-06 修「敌人拦路弹窗没有图标」】普通战斗格（BattleRequired/BattleOptional）
            // 按规则册故意不进 _icons 字典——剑图标单独存 _battleIcon（Map.cs:84，
            // 可选战斗格迎战窗 GridMapUI.cs:930 用的就是它）。原来无条件 GetIcon(kind) 必得 null
            // → GridMapPopupUI.ShowLeader 把 AvatarFrame 整块 SetActive(false)，玩家就看到空弹窗。
            // 精英/Boss 仍取各自 _icons，行为不变。
            icon = (kind == GridCellKind.Elite || kind == GridCellKind.Boss)
                ? GetIcon(kind)
                : _battleIcon;
        }
        else
        {
            icon = GetIconByName(GridMapEventNotice.IconNameOf(cell.contentId));
            if (icon == null) icon = GetIcon(kind);
        }

        // 【2026-12-05 主人拍板】战斗/事件确认统一换「首领确认窗」新皮（GridMapPopupUI，prefab 版）；
        // 战力行取 RunLoadout.TotalPower()（战斗侧真源）；取不到（0）就不显示战力行，不造数。
        // 【2026-12-06 主人要求】战斗格必打：mandatory=true 隐藏关闭钮，只留「战斗」按钮。
        int power = RunLoadout.TotalPower();
        GridMapPopupUI.ShowLeader(title, body,
            power > 0 ? power.ToString() : null, icon, isBattle,
            () =>
            {
                // 【2026-12-06 主人报「点击地块下沉延迟」】确认走格也立即下沉目标格（点击反馈）
                GridMapTile clicked = FindActiveTile(idx);
                if (clicked != null) clicked.PlayStepSink();
                OnTileClickedWalk(col, row, idx);
                // 走路成功才挂自动迎战标记；不可达没走成就不挂，免得下次路过误开打
                if (isBattle && (kind == GridCellKind.BattleOptional || kind == GridCellKind.Elite)
                    && _walkPath.Count >= 2)
                    _autoAcceptOptionalIdx = idx;
                // 【2026-12-06 主人拍板覆盖 12-03 自检】到达直接触发内容：不再预写 _noticeShown，
                // 传送/侵蚀/剧情/事件踩上照常弹告知窗（事件内容=告知窗，剧情=任务卡，见 MaybeShowCellNotice）。
            },
            mandatory: isBattle);
    }
}
