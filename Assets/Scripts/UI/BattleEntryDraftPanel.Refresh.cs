using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

// 进关抽奖面板 partial —— 2026-10-18 由 BattleEntryDraftPanel.cs 纯位移拆出（无逻辑改动）
// 职责：刷新与点击（Refresh 价格/置灰/免费、抽奖与继续点击、清「新」标、锁抽）
public partial class BattleEntryDraftPanel
{
    /// <summary>
    /// 【2026-10-11 主人拍板】「再来一次」命中后<b>立刻</b>把按钮金额刷成免费，不重开面板。
    /// 主人原话：「抽中再来一次时 抽奖按钮上的金额变成免费一次」。
    /// 用 <see cref="Begin"/> 记下的同一组参数重刷，绝不在这里另算一套（与「抽完锁按钮」同一口径）。
    /// </summary>
    public void RefreshFreeLeft(long coins, int freeLeft)
        => Refresh(_lastRandomPrice, _lastFocusPrice, _lastCats, coins, freeLeft);

    // B3 事件按钮的颜色懒缓存（与旧抽奖的 CostColorDefault 分开，两套模式互不污染）
    Color _eventCostColorDefault;
    bool _eventCostColorCached;

    /// <summary>
    /// 【2026-12-02 · B3】单个「本场事件」按钮的刷新：只认本场额度与局内金币，
    /// 不管旧抽奖的免费次数 / 定向限额 / 保底 / 再来一次。名额用完显示「已掷」并置灰。
    /// </summary>
    void RefreshBattleEvent(long coins)
    {
        if (_slots.Count == 0) return;
        var s = _slots[0];
        if (s == null || s.Btn == null) return;

        bool used = BattleEventSystem.UsedThisStage >= BattleEventSystem.MaxPerStage;
        bool eligible = BattleEventSystem.CanRoll;
        bool affordable = coins >= BattleEventSystem.Price;
        s.Btn.interactable = eligible && affordable && !_drawLocked && !_cdActive;

        if (s.NameText != null) s.NameText.text = Name(s.Cat);   // → 「本场事件」（TwoState.Name 唯一出口）
        if (s.CostText != null)
        {
            s.CostText.text = used ? "已掷" : BattleEventSystem.Price.ToString();
            if (!_eventCostColorCached)
            {
                _eventCostColorCached = true;
                _eventCostColorDefault = s.CostText.color;
            }
            s.CostText.color = used || (eligible && affordable)
                ? _eventCostColorDefault : new Color(1f, 0.42f, 0.42f);
            if (!s.CostAlignDefault.HasValue) s.CostAlignDefault = s.CostText.alignment;
            s.CostText.alignment = s.CostAlignDefault.Value;
            PurchasePriceStyle.Apply(s.CostText);
        }
        if (s.ShortfallText != null)
        {
            bool show = !used && eligible && !affordable;
            s.ShortfallText.gameObject.SetActive(show);
            if (show) s.ShortfallText.text = $"还差 {BattleEventSystem.Price - coins}";
        }
        if (s.CoinIcon != null)
        {
            bool show = !used && affordable && s.CoinIcon.sprite != null;
            if (s.CoinIcon.gameObject.activeSelf != show) s.CoinIcon.gameObject.SetActive(show);
        }
    }

    /// <summary>
    /// 刷新价格与可用状态：池子空或币不够 → 置灰，绝不自动扣钱。
    /// <para>⚠ <paramref name="focusPrice"/> <b>已不再使用</b>（2026-10-07）：定向价改由循环里按
    /// <c>slot.Cat</c> 各自的币种算（佣兵 = 佣兵币价，装备 / 技能 = 抽奖币价），
    /// 参数保留只是为了不动三个调用点的签名。<paramref name="coins"/> 只用于「普通」随机按钮。</para>
    /// </summary>
    void Refresh(int randomPrice, int focusPrice, List<DraftCategory> cats, long coins, int freeLeft = 0)
    {
        // 【2026-12-02 · B3】本场事件模式：面板只剩一个按钮，走独立的价格/额度/置灰口径，
        // 不掺旧抽奖的免费次数、定向限额、保底与「再来一次」（那些整条留在下面旧路径里可回退）。
        if (BattleEventSystem.Enabled)
        {
            RefreshBattleEvent(coins);
            return;
        }

        // 记下这一组参数：抽完锁按钮时要按同一组重刷，绝不另算一套（2026-10-06）
        _lastRandomPrice = randomPrice;
        _lastFocusPrice = focusPrice;
        _lastFreeLeft = freeLeft;
        _lastCoins = coins;
        _lastCats = cats;

        // 【2026-10-21 主人拍板「抽奖数都在顶部」】原按钮上方 _poolChipText 刷新已拆，
        // 余额显示只在顶栏 DraftDisplay（NotifyPoolGoldChanged → BattleUI.UpdateDraftCoin）。

        // 2026-10-05：金币本开局送的免费抽 —— 还有额度时「普通」按钮上写「免费」，不看余额也能点。
        // 【2026-10-19 主人拍板】免费次数只惠及普通随机抽；三个定向（佣兵/装备/技能）永远按价扣币。
        // 🔴【2026-10-31 主人拍板「金币也不用了 改成剩余几次」】竞技场例外：四类按钮统一吃
        // 5 次额度、不吃金币 —— 价格位显示「剩余N次」，额度用完整排置灰（真源 = FreeDrawsLeft）。
        // 【2026-11-10 补】三个定向另受每场 1 次限制（真源 ActivityFocusLeft），抽过即变灰显示「-」。
        bool free = freeLeft > 0;
        bool arenaQuotaMode = BattleManager.Instance != null && BattleManager.Instance.IsArena;
        // 【2026-11-09 主人拍板「活动副本抽奖统一」】资源副本（金币/徽记/卷轴/礼物）全免费：
        // 所有抽奖（随机 + 三个定向）共用模式给的 5 次总名额，定向另受每类 1 次限制
        //（真源 SlotMachineSystem.ActivityFocusLeft）；名额用完即置灰，全程不显示币价/币图标/「还差N」。
        bool activityQuotaMode = BattleManager.Instance != null && BattleManager.Instance.IsResourceDungeon;
        for (int i = 0; i < _slots.Count; i++)
        {
            var s = _slots[i];
            if (s.Btn == null) continue;
            bool isRandom = !s.Cat.HasValue;
            bool has = isRandom || (cats != null && cats.Contains(s.Cat.Value));
            // 【2026-11-10】免费额度模式（资源副本 / 竞技场）的三个定向每场各限 1 次，抽过即不可再抽；
            // 付费模式恒 true（那里 ActivityFocusLeft 返回 0，不能拿它判，否则定向全锁死）。
            bool focusOk = isRandom || !(arenaQuotaMode || activityQuotaMode)
                           || SlotMachineSystem.ActivityFocusLeft(s.Cat.Value) > 0;
            bool slotFree = activityQuotaMode
                ? has && freeLeft > 0 && focusOk
                : free && (arenaQuotaMode ? focusOk : isRandom);
            // 价格与余额都按<b>各自币种</b>算：
            // 佣兵定向 = 佣兵币的价与余额；装备/技能定向 = 抽奖币的价与余额。
            int price = isRandom ? randomPrice : SlotMachineSystem.FocusPrice(s.Cat.Value);
            // 【2026-10-20 修·主人报「抽奖金币不足 直接就开始了」】余额一律用调用方传进来的
            // coins（= BattleManager.currentGold 局内抽奖币池）—— 真扣费唯一出口是
            // SpendBattleGold(currentGold)，面板判「买得起吗」必须跟它同一本账。
            // 旧写法走 SlotMachineSystem.Balance(FocusCurrency(cat)) = 局外存档金币，
            // 局外有钱 → 定向按钮没置灰，玩家一点 → BattleManager 查局内不够 → toast 后面板被收、直接开战。
            long wallet = coins;
            // 2026-10-06：本拍已抽完（引导局一次一抽）→ 全部置灰，玩家只剩「继续」可点。
            // 【2026-10-29 实时抽 CD】LiveMode 的 CD 进行中同样全部置灰（防连点，主人拍板 5 秒）。
            // 【2026-10-31 竞技场】额度模式下只认剩余次数（金币余额无关），用完即置灰。
            bool on = !_drawLocked && !_cdActive && has
                      && (activityQuotaMode ? slotFree
                      : arenaQuotaMode ? (freeLeft > 0 && focusOk)
                      : (slotFree || wallet >= price));
            // 置灰交给 Button.interactable —— 它会按 disabledColor 作用在 icon 上；
            // 不去改 name/金额 的文字颜色，那是主人调好的美术。
            s.Btn.interactable = on;
            if (s.NameText != null) s.NameText.text = Name(s.Cat);
            bool insufficient = !arenaQuotaMode && !activityQuotaMode && !slotFree && wallet < price;
            if (s.CostText != null)
            {
                // 【2026-10-18 主人拍板】免费抽按钮只写「免费」两字：后面不带次数（×N / 一次都不要），
                // 且「免费」要居中显示（见下方对齐处理）；有价数字仍按原样显示。
                // 【2026-11-09】资源副本用完的方向显示「-」（已置灰，无价可显）。
                s.CostText.text = !has ? "-"
                               : arenaQuotaMode ? (focusOk ? $"剩余{freeLeft}次" : "-")
                               : activityQuotaMode ? (slotFree ? "免费" : "-")
                               : slotFree ? "免费"
                               : price.ToString();
                // 【2026-10-18 主人拍板】「免费」居中；非免费恢复预制体原对齐（懒缓存，不永久覆盖美术）。
                if (!s.CostAlignDefault.HasValue) s.CostAlignDefault = s.CostText.alignment;
                s.CostText.alignment = slotFree ? TextAnchor.MiddleCenter : s.CostAlignDefault.Value;
                // 【2026-10-13 #7】币不够：价格数字变红；够了恢复主人调好的原色（懒缓存，不永久覆盖）。
                if (!s.CostColorDefault.HasValue) s.CostColorDefault = s.CostText.color;
                s.CostText.color = insufficient ? new Color(1f, 0.42f, 0.42f) : s.CostColorDefault.Value;
                PurchasePriceStyle.Apply(s.CostText);   // 2026-11-08：抽取消耗统一描边；颜色仍走懒缓存原色 / 不足红，不覆盖美术
            }
            // 【2026-10-13 #7】币不够：价格下方红字「还差 N」（与价格数字三态互斥思路一致）。
            if (s.ShortfallText != null)
            {
                bool showSf = insufficient && has;
                s.ShortfallText.gameObject.SetActive(showSf);
                if (showSf) s.ShortfallText.text = $"还差 {price - wallet}";
            }
            // 免费抽不扣任何币 → 货币图标跟着一起隐（要改成「一直显示」只改这一处）。
            // 竞技场额度模式全程不显示货币图标（不吃金币，主人 2026-10-31 拍板）。
            if (s.CoinIcon != null)
            {
                bool showIcon = has && !slotFree && !arenaQuotaMode && !activityQuotaMode && s.CoinIcon.sprite != null;
                if (s.CoinIcon.gameObject.activeSelf != showIcon)
                    s.CoinIcon.gameObject.SetActive(showIcon);
            }
        }
    }

    void OnDraftClicked(int idx)
    {
        // 【2026-12-02 · B3】事件模式：唯一按钮直接掷事件，不走旧 _onPick 回调链。
        // 顺手把「币够了没抽」引导与 idle 计时收掉（与旧抽完的口径一致，别让玩家被手指追着点）。
        if (BattleEventSystem.Enabled)
        {
            _liveDrawnThisStage = true;
            _liveDrawHintTimer = 0f;
            if (_liveDrawHintShown)
            {
                _liveDrawHintShown = false;
                TutorialHintUI.Instance?.Hide();
            }
            _hasDrawnThisPanel = true;
            RestartIdleTimerKeepState();
            BattleManager.Instance?.TryBattleEvent();
            return;
        }

        // 🔴【2026-10-29 主人拍板·实时抽改版】LiveMode 下按钮直连 BattleManager.TryLiveDraw：
        // 点抽即抽、不冻结、立即生效（防连点 CD / 扣币 / 保底全在 BattleManager 侧统一管）。
        // 不走旧面板的 _onPick 回调链（那是 Begin/倒计时/继续那套，裂隙与引导局还在用）。
        if (_liveMode)
        {
            if (idx < 0 || idx >= _slots.Count) return;
            // 【2026-10-31 主人拍板】点了抽奖 → 「币够了没抽」引导立刻收掉、本场不再弹
            //（不等出货结果；就算这一抽没生效，也不再追着提示）
            _liveDrawnThisStage = true;
            _liveDrawHintTimer = 0f;
            if (_liveDrawHintShown)
            {
                _liveDrawHintShown = false;
                TutorialHintUI.Instance?.Hide();
            }
            BattleManager.Instance?.TryLiveDraw(_slots[idx].Cat);
            return;
        }
        if (!_draftActive || idx < 0 || idx >= _slots.Count) return;
        _comboCount++;            // 【2026-10-13 #9】每点一次抽奖 +1
        RefreshCombo();
        // 【2026-10-18 二次拍板】玩家抽了：收掉当前手指（可能还指着抽奖按钮）、重走 5 秒计时——
        // 抽完后又间隔 5 秒无操作，才再指引点「继续」；不是抽完立刻切目标。
        _hasDrawnThisPanel = true;
        RestartIdleTimerKeepState();
        var cb = _onPick;
        var cat = _slots[idx].Cat;
        cb?.Invoke(cat);
    }

    /// <summary>
    /// 玩家抽了：收掉当前手指、重走 5 秒计时（不清 _hasDrawnThisPanel，归零后按「抽过」口径指「继续」）。
    /// 引导局不启这套（新手引导还是原来的设计，与 RestartIdleGuide 同一口径）。
    /// </summary>
    void RestartIdleTimerKeepState()
    {
        var bm = BattleManager.Instance;
        if (bm != null && bm.IsTutorialRun) return;
        StopIdleGuide();
    }

    void OnContinueClicked()
    {
        DoContinue();
    }

    /// <summary>
    /// 「继续」的<b>唯一出口</b> —— 玩家点按钮、倒计时归零，两条路都走这里。
    /// <para>2026-10-06 主人拍板：抽完奖励<b>不许自动继续</b>，必须有明确动作；
    /// 倒计时只是「玩家挂着不动」的兜底，不是第二条流程。</para>
    /// </summary>
    void DoContinue()
    {
        // 🔴【2026-10-29 主人拍板·实时抽改版】LiveMode 的「继续」= 开始战斗（进关阶段手动开打）：
        // 点一次即失效（_onFight 清空防重复触发首波），抽奖按钮**保持常显**（战斗中实时抽）。
        if (_liveMode)
        {
            if (_onFight == null) return;
            var liveCb = _onFight;
            _onFight = null;
            if (_continueBtn != null) _continueBtn.gameObject.SetActive(false);
            ClearNewLootBadges();
            liveCb?.Invoke();
            return;
        }
        // 【2026-12-30 修】仅开战模式（BeginFightOnly：_liveMode=false 且 _draftActive=false）：
        // 原代码在这里直接 return，点「开始战斗」无反应（首波永不刷）；补一条与 LiveMode 同构的回调出口。
        if (!_draftActive)
        {
            if (_onFight == null) return;
            var fightOnlyCb = _onFight;
            _onFight = null;
            if (_continueBtn != null) _continueBtn.gameObject.SetActive(false);
            ClearNewLootBadges();
            fightOnlyCb?.Invoke();
            return;
        }
        StopContinueCountdown();
        // 【2026-10-06 主人拍板】点「继续」→ 本拍抽奖打上的「新」标记一次性清掉，角标跟着消失。
        ClearNewLootBadges();
        var cb = _onFight;
        cb?.Invoke();
    }

    /// <summary>
    /// 【2026-10-06 主人拍板】清「新」的<b>唯一出口</b>：玩家点「继续」、倒计时归零两条路都走
    /// <see cref="DoContinue"/> → 这里。别处一律不许清，免得「新」字提前消失（或永远不消失）。
    /// <para>顺序不能反：<b>先清标记，再刷 UI</b> —— 反了刷出来的还是带标记的那一版。</para>
    /// <para>没有标记就什么都不做（不无故刷 UI）。</para>
    /// </summary>
    void ClearNewLootBadges()
    {
        if (NewLootMarks.Count <= 0) return;
        NewLootMarks.ClearAll();
        var ui = BattleUI.Instance;
        if (ui == null) return;
        ui.UpdateRunSkillSlots();
        ui.UpdateMercSkillSlots();
        ui.UpdateEquipQuickSlots();
    }

    /// <summary>
    /// 抽完之后锁住抽奖按钮（<b>只置灰，不动显隐 / 不动美术</b>），这一拍玩家只剩「继续」可点。
    /// 正式关连抽本身就是玩法 → <b>不要拿它锁「抽完一拍」</b>（主人 2026-10-06：正式关抽完也要点继续，但还能接着抽）。
    /// 【2026-11-14】进关剧情冻结是另一回事：由 BattleStartSequenceCoroutine 在进关第一帧锁、剧情播完解锁，
    /// 同一出口、同一语义（不让点抽），不新增第二个开关。
    /// </summary>
    public void SetDrawLocked(bool locked)
    {
        _drawLocked = locked;
        // 【2026-11-14】LiveMode（常显实时抽）下 _draftActive 恒为 false（BeginLive 置的），
        // 只写字段不刷新的话四个按钮仍是可点态 —— 进关剧情冻结等于没冻。
        // 走 RefreshLive 现算出价/余额同一口径，不另算一套。
        if (_liveMode) { RefreshLive(); return; }
        if (!_draftActive) return;
        // 按上一次 Refresh 的同一组参数重刷，不另算一套
        Refresh(_lastRandomPrice, _lastFocusPrice, _lastCats, _lastCoins, _lastFreeLeft);
    }

}
