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
        if (!GridMapEventNotice.Has(cell.kind)) return;
        if (cell.consumed) return;
        if (!_noticeShown.Add(idx)) return;
        GridMapEventNotice.Show(cell.kind, GetIcon(cell.kind));
    }
}
