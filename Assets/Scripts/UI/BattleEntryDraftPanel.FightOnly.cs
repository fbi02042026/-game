using System;
using UnityEngine;

/// <summary>
/// 进关抽奖面板 partial —— 2026-12-04 新增「仅开战」形态（精英 / BOSS 俯视竞技场专用）。
/// <para>职责单一：给 `GridEliteArena` 一个只含「开始战斗」按钮的开战面板 ——
/// 不建抽奖按钮、不挂实时抽入口、不弹「币够没抽」引导；点「开始战斗」直接回调刷首波。
/// 其余玩法（小怪横版 / 主线 / 资源本 / 裂隙 / 竞技场）全部走原 LiveMode，一行不碰。</para>
/// <para>背景：原 LiveMode 由 <c>EnterLiveStartPhase</c> 统一开出，presenter 只在表现层每帧扫描
/// 隐藏 DraftRoot（抽奖区）——逻辑层仍建了四个抽奖 Button 且挂了 onClick，实时抽入口仍在。
/// 本文件在逻辑层就不会建这些按钮，从根上满足「精英和 BOSS 不能抽奖」。</para>
/// </summary>
public partial class BattleEntryDraftPanel
{
    /// <summary>
    /// 仅开战入口：建面板、只亮「开始战斗」按钮，零抽奖入口。
    /// 拿不到面板直接回调开打（与 <see cref="EnterLiveStart"/> 同款防卡死口径）。
    /// </summary>
    public static void EnterFightOnly(Action onFight)
    {
        var ui = Ensure();
        if (ui == null || !ui.gameObject.activeInHierarchy)
        {
            if (ui == null)
                Debug.LogError("[BattleEntryDraftPanel] EnterFightOnly 拿不到面板，直接开打");
            onFight?.Invoke();
            return;
        }
        ui.BeginFightOnly(onFight);
    }

    void BeginFightOnly(Action onFight)
    {
        Build();
        // 与 BeginLive 同构的状态落位，但 _liveMode=false：不进实时抽体系
        _liveMode = false;
        _draftActive = false;
        _drawLocked = true;       // 保险：即便将来有按钮漏建也置灰，不可点
        _cdActive = false;
        _onPick = null;
        _onFight = onFight;
        SetDraftAboveResultScreen(false);
        if (_animCo != null) { StopCoroutine(_animCo); _animCo = null; }
        if (_settleCo != null) { StopCoroutine(_settleCo); _settleCo = null; }

        // 抽奖容器整块不显示（不依赖 presenter 的每帧扫描，逻辑层自洽）
        if (_draftRoot != null) _draftRoot.gameObject.SetActive(false);
        // 背包入口不参与本模式
        if (_backpackBtn != null) _backpackBtn.gameObject.SetActive(false);

        // 面板几何按展开态一步落位（不播动画，10-31 口径），但顶部只留「开始战斗」
        if (_continueBtn != null) _continueBtn.gameObject.SetActive(true);
        _expanded = true;
        ApplyPanelState(1f);
        _liveDrawHintShown = true;   // 压住「币够没抽」引导（本模式无抽奖，永不该弹）
        _liveDrawnThisStage = true;
        Debug.Log("[BattleEntryDraftPanel] 仅开战模式：抽奖入口已全部关闭，等待点「开始战斗」");
    }
}
