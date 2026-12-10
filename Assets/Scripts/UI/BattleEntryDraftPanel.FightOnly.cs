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
    /// <para>hideFightButton=true（2026-12-06 格子地图普通战「进战斗直接开打」）：面板照常建、
    /// 但「开始战斗」按钮整块不显示；开打时机由 BattleManager 在队伍进场后走同一出口触发，
    /// 本处只管藏按钮、不提前刷首波（否则会在章节卡/遮罩底下抢跑）。
    /// 精英/BOSS 走默认 false，按钮与行为一字不变。</para>
    /// </summary>
    public static void EnterFightOnly(Action onFight, bool hideFightButton = false)
    {
        var ui = Ensure();
        if (ui == null || !ui.gameObject.activeInHierarchy)
        {
            if (ui == null)
                Debug.LogError("[BattleEntryDraftPanel] EnterFightOnly 拿不到面板，直接开打");
            onFight?.Invoke();
            return;
        }
        ui.BeginFightOnly(onFight, hideFightButton);
    }

    void BeginFightOnly(Action onFight, bool hideFightButton = false)
    {
        Build();
        // 【2026-12-10 主人拍板「抽奖只留挂机一个入口」】本局标记为仅开战形态。
        // BeginLive 用它拦住「强盗乱入剧情后的还原请求」，否则抽奖按钮会当场回来。
        _fightOnlyActive = true;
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
        // 【2026-12-06 主人「进战斗直接开打 不要开始战斗按钮」】hideFightButton 时按钮整块不显示。
        if (_continueBtn != null) _continueBtn.gameObject.SetActive(!hideFightButton);
        _expanded = true;
        ApplyPanelState(1f);
        _liveDrawHintShown = true;   // 压住「币够没抽」引导（本模式无抽奖，永不该弹）
        _liveDrawnThisStage = true;
        Debug.Log("[BattleEntryDraftPanel] 仅开战模式：抽奖入口已全部关闭，"
                  + (hideFightButton ? "格子地图普通战不显示「开始战斗」" : "等待点「开始战斗」"));
    }

    /// <summary>
    /// 本局是否为「仅开战」形态（正式关已无局内抽奖，抽奖只留挂机界面一个入口）。
    /// <para>2026-12-10 新增：供 BattleManager 在「还原抽奖面板」的分支上判断本局该恢复成哪种形态，
    /// 避免强盗乱入剧情收面板后把抽奖按钮还原回来。跨局清零由 BeginLive(onFight != null) 负责。</para>
    /// </summary>
    internal static bool IsFightOnlyMode => Instance != null && Instance._fightOnlyActive;

    /// <summary>本局走的是「仅开战」而非实时抽。开局在 BeginFightOnly 置 true，
    /// 下一局正常 LiveMode 开局（BeginLive 且 onFight != null）时清回 false。</summary>
    bool _fightOnlyActive;
}
