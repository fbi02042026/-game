using UnityEngine;

/// <summary>
/// GridMapUI 的「格子告知窗」局部：不是打仗的那些格（商店 / 休息 / 随机事件 / 宝箱 / 传送 / 侵蚀 / 任务节点），
/// 踩上去弹一次统一弹窗——图标在中间、标题写清是什么、正文一句话。
/// <para>· 单独开 partial 的原因：GridMapUI.cs 已经 900+ 行，项目约定大文件新增走 partial，不再往里堆。</para>
/// <para>· 文案真源在 <see cref="GridMapEventNotice"/>；这里只管"什么时候弹、弹哪一格"。</para>
/// </summary>
public partial class GridMapUI
{
    /// <summary>
    /// 【2026-12-07 主人「关闭弹窗后就打不开了」】玩家主动点任务点格时记下格号：
    /// 到达该格时强制弹任务卡（绕过 _noticeShown 一次性限制）；走到别处则清掉。
    /// </summary>
    int _questCardRequestIdx = -1;

    /// <summary>
    /// 踩到非战斗格时调一次，返回值 = 是否弹了模态窗（走路到达后据此决定停在原地）。
    /// 同一格本局只弹一次（回头路不骚扰），已消耗的格不弹；
    /// 【2026-12-07】玩家点击的任务点格例外：点击时记 <see cref="_questCardRequestIdx"/>，到达必弹。
    /// 🔴 战斗 / 营地 / 赌格各有专属弹窗（OnOptionalBattleOffered / OnCampOffered / OnGambleOffered），这里绝不重复弹。
    /// </summary>
    bool MaybeShowCellNotice(int idx, GridCell cell)
    {
        // 【2026-12-03】流浪商人真商店：可反复光顾（Shop 恒不 consumed），不走 _noticeShown 一次性
        if (cell.kind == GridCellKind.Shop) { OpenWanderShop(); return true; }
        // 【2026-12-08 主人拍板】骰子抽奖点：可反复开（骰子格恒不 consumed，抽奖币每日限流防刷），不走一次性告知
        if (cell.kind == GridCellKind.Dice) { OpenLuckyDraw(idx); return true; }
        if (!GridMapEventNotice.Has(cell.kind)) return false;
        if (cell.consumed) return false;
        // 【2026-12-07】玩家点过的任务点：到达时强制弹一次，不受 _noticeShown 限制
        bool force = idx == _questCardRequestIdx;
        if (force) _questCardRequestIdx = -1;
        if (!force && !_noticeShown.Add(idx)) return false;
        if (force) _noticeShown.Add(idx);
        // 【2026-12-03 主人拍板】宝箱不再只弹一句告知：金币 / 装备真入账（沿用现有掉落出口）
        if (cell.kind == GridCellKind.Spot) { GrantSpotReward(idx); return false; }   // 【2026-12-03 探索层】采集点：踩上即得，不弹窗
        if (cell.kind == GridCellKind.Rest) { GrantRestReward(idx); return false; }   // 【2026-12-03】歇脚地真回体力（一次性）
        if (cell.kind == GridCellKind.Chest) { GrantChestReward(idx); return false; }
        // 【2026-12-06 主人「点击地块不立即弹窗，走到该地块再弹」】剧情格只在踩上时弹任务卡；
        // 点击图标不再立即弹（见 OnTileClicked 的 Story 分支：只铺路 + 标记），到这里才弹。
        if (cell.kind == GridCellKind.Story) { ShowQuestNodeCard(idx); return true; }
        // 剧情/支线已各有专属出口（Story=任务卡，SideQuest=SideQuest.cs 线索链）；
        // 这里只处理其余事件格告知。文案与图标走 grid_map_event.csv（按 contentId 取）；没绑内容回退类型默认图与文案。
        Sprite icon = GetIconByName(GridMapEventNotice.IconNameOf(cell.contentId));
        if (icon == null) icon = GetIcon(cell.kind);
        GridMapEventNotice.Show(cell.kind, icon, cell.contentId);
        return true;
    }

    /// <summary>
    /// 【2026-12-04 任务触发】Story 格到达时弹当前主线任务卡：
    /// 标题 = 当前第一条未完成任务的 title；正文 = AutoDesc（奖励行走 UI 侧渲染）；
    /// 全章任务完成 → 回退通用告知文案（「这一格和任务有关…」），不弹空卡。
    /// </summary>
    void ShowQuestNodeCard(int idx)
    {
        int chapter = _run.ChapterId;
        var views = MainQuestSystem.ChapterViews(chapter);
        // 找第一条未完成任务
        MainQuestDef? cur = null;
        for (int i = 0; i < views.Count; i++)
        {
            if (!views[i].done) { cur = views[i].def; break; }
        }
        if (cur == null)
        {
            // 全章任务完成 → 回退通用告知
            GridMapEventNotice.Show(GridCellKind.Story, GetIcon(GridCellKind.Story), 0);
            return;
        }
        // 【2026-12-05 主人拍板】任务卡换「任务卡」新皮（GridMapPopupUI.ShowQuest，prefab 版）；
        // 正文只留 AutoDesc，奖励行由 UI 侧按 stones/gold 渲染（数值口径照 QuestPanelUI.RefreshMain）。
        string body = MainQuestDefs.AutoDesc(cur.Value);
        // 【2026-12-06 主人拍板「前往=自动走」】点前往：关窗后自动寻路到当前主线目标格并一路走过去。
        // 复用 OnTileClickedWalk（A* 铺路 + CoWalk 连续走），与玩家手动点格同一出口。
        GridMapPopupUI.ShowQuest(cur.Value.title, body, cur.Value.rewardStones, cur.Value.rewardGold,
            () =>
            {
                if (_run == null || !_run.CurrentQuestCell(out int col, out int row)) return;
                OnTileClickedWalk(col, row, _run.Data.Index(col, row));
            });
    }
    // 【2026-12-06】支线格点击逻辑已搬至 GridMapUI.SideQuest.cs（线索链自闭环），旧"弹一句就 consumed"实现删净。
}
