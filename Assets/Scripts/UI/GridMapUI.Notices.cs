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
    /// 踩到非战斗格时调一次。同一格本局只弹一次（回头路不骚扰），已消耗的格不弹。
    /// 🔴 战斗 / 营地 / 赌格各有专属弹窗（OnOptionalBattleOffered / OnCampOffered / OnGambleOffered），这里绝不重复弹。
    /// </summary>
    void MaybeShowCellNotice(int idx, GridCell cell)
    {
        // 【2026-12-03】流浪商人真商店：可反复光顾（Shop 恒不 consumed），不走 _noticeShown 一次性
        if (cell.kind == GridCellKind.Shop) { OpenWanderShop(); return; }
        if (!GridMapEventNotice.Has(cell.kind)) return;
        if (cell.consumed) return;
        if (!_noticeShown.Add(idx)) return;
        // 【2026-12-03 主人拍板】宝箱不再只弹一句告知：金币 / 装备真入账（沿用现有掉落出口）
        if (cell.kind == GridCellKind.Spot) { GrantSpotReward(idx); return; }   // 【2026-12-03 探索层】采集点：踩上即得，不弹窗
        if (cell.kind == GridCellKind.Rest) { GrantRestReward(idx); return; }   // 【2026-12-03】歇脚地真回体力（一次性）
        if (cell.kind == GridCellKind.Chest) { GrantChestReward(idx); return; }
        // 【2026-12-05 主人拍板】Story / SideQuest 格不再踩上自动触发：改为点击图标触发（见 OnTileClicked）。
        // 玩家踩上去只走路不弹窗，点图标才弹任务卡——避免走路经过剧情/支线格被反复打断。
        // 剧情 / 事件的具体文案与图标走 grid_map_event.csv（按 contentId 取）；没绑内容回退类型默认图与文案
        Sprite icon = GetIconByName(GridMapEventNotice.IconNameOf(cell.contentId));
        if (icon == null) icon = GetIcon(cell.kind);
        GridMapEventNotice.Show(cell.kind, icon, cell.contentId);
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
        GridMapPopupUI.ShowQuest(cur.Value.title, body, cur.Value.rewardStones, cur.Value.rewardGold, null);
    }

    /// <summary>
    /// 【2026-12-05 支线】SideQuest 格点击触发：弹支线任务卡（复用 GridMapEventNotice 文案+图标）。
    /// </summary>
    void ShowSideQuestCard(int idx)
    {
        var cell = _run.Data.cells[idx];
        Sprite icon = GetIconByName(GridMapEventNotice.IconNameOf(cell.contentId));
        if (icon == null) icon = GetIcon(GridCellKind.SideQuest);
        GridMapEventNotice.Show(GridCellKind.SideQuest, icon, cell.contentId);
        // 标记已查看（consumed = true，回头路不重复弹）
        cell.consumed = true;
        _run.Data.cells[idx] = cell;
    }
}
