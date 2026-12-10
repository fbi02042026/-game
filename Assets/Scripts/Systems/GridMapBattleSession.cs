using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// 【2026-12-02 · B5】格子地图战斗桥接中枢（方案 P0-6 + §2.4）。
/// <para>职责单一：把「格子地图点战斗格」与「真实战斗开打/结算」接起来，并跨场景持有 GridMapRun 状态。
/// 战斗实现一概不碰——开战走既有 GameSceneManager，胜负回传走 GridMapRun.ReportBattleResult。</para>
/// <para>🔴 静态持有 run 是进程内跨场景中转（Town ↔ Battle），不是存档；方案 P0-8 的落盘另做。
/// 玩家中途杀进程会丢地图位置，这是过渡态，不是 bug。</para>
/// <para>回退：<see cref="Enabled"/> = false 时所有入口空转，现有主线流程零改动。</para>
/// </summary>
public static class GridMapBattleSession
{
    /// <summary>总开关。false = 桥接整条静默，格子地图点战斗格只留警告、不进战斗。</summary>
    public const bool Enabled = true;

    static GridMapRun _run;
    static GridMapFog _fog;
    static int _chapterId;
    /// <summary>【2026-12-06】本图生成 seed：存档按它认"同一张图"，seed 不同就不恢复格号。</summary>
    static int _seed;
    static int _pendingCellIndex = -1;
    static bool _awaitingResult;      // 战斗进行中，等胜负
    static bool _resultConsumed;      // 本场胜负已被消费（防同一场多次调用出口时误走正常结算）
    static bool _returningToTown;     // 胜负已回传、正切回 Town，待 sceneLoaded 恢复 UI
    static bool _hooked;
    static GridMapUI _hookedUi;
    /// <summary>
    /// 【2026-12-03】地图棋子的穿戴快照：首次进图 = 当前职业开局套；
    /// 战斗回城 = 战斗结束那一刻的穿戴。BattleBagSystem 在场景切换里可能被重置，
    /// 单靠它刷新棋子会变成"只有人没有装备"；这里把形象原样带给地图棋子。
    /// </summary>
    static GridMapCostumeSnapshot _costumeSnapshot;

    /// <summary>【2026-12-04】本场是否精英 / BOSS 俯视竞技场（胜利发装备、失败开重试窗口的判据）。
    /// 与 AdventureUI.PendingGridEliteArena 同源，但 session 侧独立记一份供胜负出口用，不读那个会被清的旗。</summary>
    static bool _arenaBattle;
    static bool _arenaIsBoss;
    /// <summary>胜利待发装备：回城 UI 恢复后再弹（避免被 loading03 遮罩盖住），弹完即清。</summary>
    static EquipInstance _pendingArenaEquip;
    /// <summary>【2026-12-04 章末剧情补播】Boss 胜利后待播的章号（0 = 无待播）。RestoreOnTown 遮罩收完后播一次。</summary>
    static int _pendingPostBossStory;

    /// <summary>当前地图棋子应使用的穿戴快照（首次进图为开局套，回城为上一场战斗的穿戴）。</summary>
    public static GridMapCostumeSnapshot CostumeSnapshot => _costumeSnapshot;

    /// <summary>
    /// 首次进图的穿戴来源：背包里已有装备（刚打完仗/已进过战斗）→ 原样抓背包；
    /// 背包空（刚开章、还没打过）→ 按当前职业生成开局展示套。
    /// </summary>
    static GridMapCostumeSnapshot BuildInitialCostumeSnapshot()
    {
        var bag = BattleBagSystem.InstanceQuiet;
        if (bag != null && bag.GetEquippedItems().Count > 0)
            return GridMapCostumeSnapshot.Capture(bag);
        return GridMapCostumeSnapshot.CaptureInitial(PlayerJobDefs.GetSelected());
    }

    /// <summary>当前是否有一场格子地图遭遇战在战斗场景中（胜负出口据此短路主线结算）。</summary>
    public static bool IsGridBattle => Enabled && _awaitingResult;

    /// <summary>
    /// 【2026-12-06】正在从格子地图战斗回城（TryFinish 置 true → RestoreOnTown 置 false）。
    /// TownHubController.CoWarmupPages 用它跳过预热——不依赖 GridMapUI/GridMapEntryLoading 的时序，
    /// 因为 _returningToTown 在切场景前就置好，协程跑不到"回城了但地图还没恢复"的窗口。
    /// </summary>
    public static bool IsReturningToTown => _returningToTown;

    /// <summary>
    /// 进入一章的开放地图：生成 run + fog 并显示。格子地图唯一开图入口，
    /// 由冒险页 NewStage 节点（主人接线）调用；不碰 AdventureUI 的进本标记。
    /// <para>【2026-12-03 主人拍板】先走一遍 loading02 遮罩（GridMapEntryLoading）再开图：
    /// 盖住开图重活（Generate + 建树 + 贴图首载），防「卡一下 / 图没刷出来」。
    /// 真正的开图逻辑挪到 <see cref="EnterChapterHeavy"/>，在遮罩可见后的下一帧执行。</para>
    /// </summary>
    public static void EnterChapter(int chapterId, int seed)
    {
        if (!Enabled)
        {
            Debug.LogWarning("[GridMapSession] 桥接开关关闭，EnterChapter 空转");
            return;
        }
        GridMapEntryLoading.RunWithLoading(() => EnterChapterHeavy(chapterId, seed));
    }

    static void EnterChapterHeavy(int chapterId, int seed)
    {
        WireOnce();
        // 【2026-12-06 主人反馈「重新进了地图又回到出生点，没有记录玩家上回的位置」】
        // 进图前先看存档：同章 + 同 seed 才沿用上次 seed/位置/迷雾位图（seed 是进图时随机给的，
        // 不沿用就会生成另一张图，旧格号落在新图的随机地形上）。没有记录时完全走原路径。
        var saved = SaveSystem.Instance?.Data?.GetGridExploreEntry(chapterId);
        bool resume = saved != null && saved.lastSeed != 0;
        _seed = resume ? saved.lastSeed : seed;
        _run = GridMapRun.Generate(chapterId, _seed);
        _fog = new GridMapFog(_run.Data);
        if (resume)
        {
            if (saved.exploredBits != null && saved.exploredBits.Count > 0)
                _fog.RestoreExplored(GridMapFog.FromBitList(saved.exploredBits, _run.Data.cells.Length));
            if (!_run.RestorePosition(saved.lastCellIndex))
                Debug.LogWarning($"[GridMapSession] 存档位置不可进入，落回出生点 cell={saved.lastCellIndex}");
            _run.RestoreQuestIndex(saved.lastQuestIndex);   // 【2026-12-07】任务节点推进位沿用存档
        }
        _chapterId = chapterId;
        _pendingCellIndex = -1;
        _awaitingResult = false;
        _resultConsumed = false;
        _returningToTown = false;
        GridMapRetryWindow.Clear();   // 【2026-12-04】新章开窗不继承上一章的失败重试状态
        _pendingArenaEquip = null;
        // 新开一章：背包里有装备就用背包（例如刚打完仗直接进下一章），
        // 否则按当前职业生成开局展示快照（初始装备/已带出的持久装备），不再裸 SPUM。
        _costumeSnapshot = BuildInitialCostumeSnapshot();
        // 【2026-12-07 主人「任务点的位置要固定 不要每次都换」】新开图立刻把 seed 落盘：
        // 原来只有「回城」才写档，直接杀进程 / 编辑器 Stop 后再进本章会拿到新的随机 seed，
        // 整张图（含任务点）重新生成、位置跟着变。生成即落盘，之后同章永远读回同一张图。
        if (!resume) SaveGridExploreState();
        // 【2026-12-04 修「遭遇战没进战斗」】RefreshHook 必须在 GridMapUI.Show() 之后：
        // Show 里 Ensure() 才创建 GridMapUI.Instance；原来在此处（Show 之前）调用时
        // Instance 恒为 null → BattleBridge 没订阅 → 点战斗格只走「桥接未接入」警告，不进战斗。
        // 【2026-12-03】只有首次进图播入场过场；战斗返回 / 体力不足恢复走 Show 默认 false。
        // 【2026-12-04 修复空手】🔴 必须把开局穿戴快照传进去：Show→ResetWalkActors→SetCostumeOverride
        // 靠它给离屏棋子的 HeroCostumeManager 当显示源；不传则 override=null，去读 BattleBagSystem
        // （城镇场景无战斗背包）→ 攻击件查不到 → 棋子空手。战斗返回/体力不足分支本来就传了。
        GridMapUI.Show(_run, _fog, playIntro: true, costume: _costumeSnapshot);
        RefreshHook();   // Show 之后才有 Instance，桥接在此订阅（幂等，重进不重复）
        Debug.Log($"[GridMapSession] 进入第 {chapterId} 章格子地图");
    }

    /// <summary>当前地图状态（供入口/存档读取）。</summary>
    public static GridMapRun CurrentRun => _run;

    /// <summary>
    /// 订阅 GridMapUI.BattleBridge —— 点战斗格时由 GridMapUI 转发进来。
    /// 只做三件事：记格号 → 置等待旗 → 切战斗场景；开战细节走既有主线口径。
    /// </summary>
    public static void OnBattleRequested(GridMapRun.BattleAsk ask)
    {
        if (!Enabled || _run == null) return;

        // 体力：分档扣费【2026-12-03 落地《玩法结构设计》§12】普通/必打 5、精英/挑战 10、Boss 20。
        int cost = ask.boss ? GridMapDefs.STAMINA_COST_BOSS
                 : ask.elite ? GridMapDefs.STAMINA_COST_ELITE
                 : GridMapDefs.STAMINA_COST_BATTLE;
        // 【2026-12-04 主人拍板】精英/BOSS 失败 10 分钟窗口内点同格重试**不重复扣体力**
        //（首次进战已扣）；窗口到期 / 非本格 / 小怪关一律照常扣。判据唯一出口 = GridMapRetryWindow。
        bool freeRetry = (ask.elite || ask.boss) && GridMapRetryWindow.AllowsFreeRetry(ask.cellIndex);
        if (!freeRetry && !StaminaSystem.TrySpendForGridBattle(cost))
        {
            GridMapUI.Show(_run, _fog,
                costume: _costumeSnapshot ?? BuildInitialCostumeSnapshot());   // 体力不足：不进战斗，地图继续可走
            ShowStaminaShortPopup(cost);
            Debug.LogWarning("[GridMapSession] 体力不足，遭遇战取消 cost=" + cost);
            return;
        }
        if (freeRetry) Debug.Log($"[GridMapSession] 重试窗口内免费重开 cell={ask.cellIndex}（不重复扣体力）");

        _pendingCellIndex = ask.cellIndex;
        _awaitingResult = true;
        _resultConsumed = false;
        _returningToTown = false;
        // 【2026-12-04】本场身份：精英 / BOSS 走俯视竞技场。胜负出口据此发装备 / 开重试窗口。
        _arenaBattle = ask.elite || ask.boss;
        _arenaIsBoss = ask.boss;
        GridMapUI.Instance?.Hide();       // 地图 UI 在 Town 场景 Canvas 下，进战斗前收起；run 由本类持有不销毁

        // 【2026-12-06 主人拍板】精英/Boss 战前三选一事件：从 8 个事件中随机抽 3 张、玩家必选 1 张。
        // 选完再进战斗；普通战斗不弹。
        if (_arenaBattle)
        {
            int seed = ask.cellIndex * 733 ^ _run.Seed * 31 ^ _chapterId * 104729;
            var picks = GridMapGambleDefs.RollPickAll(3, seed);
            GridMapEventChoiceUI.Show(picks, picked =>
            {
                Debug.Log($"[GridMapSession] 精英/Boss 战前选事件 {picked.Name}（{picked.BuffText} - {picked.CostText}）");
                // TODO: 注入战斗 buff（后续接战斗侧 buff 系统）
                StartGridBattle(ask);
            }, seed);
            return;
        }

        StartGridBattle(ask);
    }

    static void StartGridBattle(GridMapRun.BattleAsk ask)
    {
        // 借既有主线入口进本：清标记后设章号 + 普通难度，保证 ResolveMode 走 Normal。
        // 【2026-12-03】精英格 → 俯视竞技场模式；其余战斗格保持原主线入口一字不变。
        // 【2026-12-04 主人拍板分层】小怪/普通遭遇 = 横版；最终 Boss / 精英 / 挑战类 = 俯视上半区战斗。
        // 形式即难度信号（保持新鲜感）；挑战类以后进格按 elite/boss 旗走同一口径。
        AdventureUI.ResetPendingFlags();
        AdventureUI.PendingBattleChapter = _chapterId;
        AdventureUI.PendingBattleDifficulty = 0;
        AdventureUI.PendingGridEliteArena = ask.elite || ask.boss;
        AdventureUI.PendingGridMapBattle = true;   // 【2026-12-05】所有格子地图遭遇战都算非主线，不演章节卡
        // 【2026-12-05 主人拍板「回到冒险界面后当前章节的焦点并进格子地图前不一致」】
        // 战前选中的章存下来，回城后 AdventureUI 新建实例自动落位时恢复，不跳到别的章。
        AdventureUI.PendingReturnChapter = _chapterId;
        // 【2026-12-04】挑战格各自的怪 id 透传（空 = 本章表默认）；波表读后即清
        AdventureUI.PendingGridEliteArenaMonsterId = ask.eliteMonsterId;
        AdventureUI.PendingGridWeather = MapWeather(ask.weather);   // 【2026-12-03】格子天气带进战斗（雨/雪 debuff 由 WeatherBuff 自动挂）
        if (ChapterManager.Instance != null) ChapterManager.Instance.SetChapter(_chapterId);
        GameSceneManager.Instance?.LoadBattleScene();
        Debug.Log($"[GridMapSession] 遭遇战开打 cell={ask.cellIndex} boss={ask.boss} elite={ask.elite} waves={ask.waves}");
    }

    /// <summary>
    /// 体力不足弹窗（照主线 AdventureUI.Interaction 口径：单钮「购买体力」→ ResourceAdRewards.TryClaimStamina）。
    /// 地图里走路不耗体力，营地歇到天亮回满（RestAtCamp）——正文顺手提示这个免费出口。
    /// </summary>
    static void ShowStaminaShortPopup(int cost)
    {
        string body = "打这一场要 " + cost + " 体力，当前 " + StaminaSystem.Current + "/" + StaminaSystem.Max
                    + "\n走路不耗体力，找营地歇到天亮也能回满。";
        StaminaConfirmPopup.Show("体力不足", body, "购买体力", () => ResourceAdRewards.TryClaimStamina());
    }

    /// <summary>格子天气 → 战斗天气映射：雨/雪照搬（挂 debuff）；阴天纯氛围、雾只收地图视野，战斗内都按晴。</summary>
    static int MapWeather(GridWeather w)
    {
        switch (w)
        {
            case GridWeather.Rain: return (int)WeatherType.Rain;
            case GridWeather.Snow: return (int)WeatherType.Snow;
            default: return (int)WeatherType.Clear;
        }
    }

    /// <summary>
    /// 胜负出口回调（由 BattleManager 两个出口的最前面调用）。短路掉主线结算，只回传格子地图结果。
    /// 返回 true = 本桥接已消费、调用方须立即 return；false = 不是格子战、照旧结算。
    /// <para>🔴 必须放在 FinishStageAfterPortalReached / FinalizeHeroDeath 最前面——那里写档、推进章节、
    /// 发奖励，格子遭遇战不能碰。</para>
    /// </summary>
    public static bool TryFinish(bool won)
    {
        Debug.Log($"[GridMapDiag] TryFinish called won={won} _returningToTown={_returningToTown} _awaitingResult={_awaitingResult}");
        // 已消费的本场重复调用也要短路（返回 true 但不再回传），否则会漏进主线结算链。
        if (_resultConsumed) return true;
        if (!IsGridBattle) return false;
        _awaitingResult = false;
        _resultConsumed = true;
        _returningToTown = true;
        int cell = _pendingCellIndex;
        _pendingCellIndex = -1;
        if (_run != null) _run.ReportBattleResult(cell, won);

        // 【2026-12-05 钥匙制】遭遇战胜 → 发钥匙（15% 掉 1），刷新 HUD 钥匙计数
        if (won) GridMapUI.Instance?.NotifyGridBattleWon();

        // 【2026-12-06 主人拍板】战斗产出探索币：普通 +1、精英 +3、Boss +5（2026-12-10 起入 ResourceType.Mileage）。
        // 赌坊唯一产出口 = 战斗结算，商店买不到，形成「打→赚币→抽」闭环。
        if (won)
        {
            int coins = _arenaIsBoss ? 5 : _arenaBattle ? 3 : 1;
            GridMapUI.AddGambleCoins(coins);
        }

        // 【2026-12-04 主人拍板】精英 / BOSS 竞技场胜负收尾：
        // 胜 = 立刻清重试窗口 + 备好一件装备（回城后弹，见 RestoreOnTown）；
        // 败 = 开/续 10 分钟重试窗口（首次失败起计，见 GridMapRetryWindow）。小怪关全路径不碰。
        if (_arenaBattle)
        {
            if (won)
            {
                GridMapRetryWindow.Clear();
                _pendingArenaEquip = BuildArenaReward(_arenaIsBoss);
                // 【2026-12-09 探索任务】精英/Boss 战胜 → 探索任务 explore_kill_elite 进度 +1
                ExploreQuestSystem.NotifyExploreKill(_chapterId);
            }
            else
                GridMapRetryWindow.OnFailed(cell);
        }

        // 🔴 在离开战斗场景前抓穿戴快照：地图棋子要"战斗中什么样就什么样"。
        // 用 InstanceQuiet 避免在收尾期误建单例；拿不到就保持旧快照，不造假装。
        var bag = BattleBagSystem.InstanceQuiet;
        if (bag != null)
        {
            var snap = GridMapCostumeSnapshot.Capture(bag);
            _costumeSnapshot = snap != null && snap.HasAnyEquip ? snap : null;
        }
        Debug.Log($"[GridMapSession] 遭遇战结束 cell={cell} won={won}，回格子地图");

        // 【2026-12-05 主人拍板「里程奖励弹窗也去掉吧」】不再弹 BattleSettlementUI 里程奖励面板，
        // 直接回城恢复地图。奖励已在 ReportBattleResult / NotifyGridBattleWon 里落盘，不靠弹窗展示。
        // 【2026-12-06 修「战后回到冒险界面」】切场景前清掉回城自动开冒险的旗：
        // RestoreOnTown 里也清了一道，但 TownHubController.Start() 的 ConsumePendingAdventure
        // 可能先于 sceneLoaded 回调执行 → 旗还在 true → 自动开冒险页盖住地图。
        // 在源头（切场景前）清掉，两道保险。
        TownHubController.PendingOpenAdventure = false;
        // 【2026-12-08 主人报「战斗完没有出现战斗结果界面」】里程奖励面板 ≠ 战斗结果界面：
        // 胜利也要播 BattleResultScreen（战斗场景内播，看完点确定再回图），之前被整条短路掉了。
        if (won)
        {
            var stats = BattleManager.Instance != null ? BattleManager.Instance.RunStats : null;
            if (stats != null)
            {
                BattleResultScreen.Show(true, stats, () =>
                {
                    GameSceneManager.Instance?.LoadTownScene();
                }, battleSceneOnly: true);
                return true;
            }
            // RunStats 取不到（战斗管理器异常）：不硬播界面，直接回图
            GameSceneManager.Instance?.LoadTownScene();
            return true;
        }
        GameSceneManager.Instance?.LoadTownScene();
        return true;
    }

    /// <summary>
    /// 【2026-12-04】精英 / BOSS 竞技场胜利装备奖励：一件，走既有 RiftEquipGenerator + 存档发放，
    /// 不新造掉落系统、不发抽奖币。精英用 Elite 档概率、BOSS 用 Boss 档（下限更高，附8 口径）。
    /// 直接写存档（ItemGrantSystem.GrantEquipInstance）—— 不依赖任何弹窗交互，绝不漏发。
    /// </summary>
    static EquipInstance BuildArenaReward(bool isBoss)
    {
        StageType tier = isBoss ? StageType.Boss : StageType.Elite;
        var inst = RiftEquipGenerator.GenerateOne(
            tier, PlayerJobDefs.GetSelected(), chapter: _chapterId);
        if (inst == null)
        {
            Debug.LogError("[GridMapSession] 竞技场胜利奖励生成失败：RiftEquipGenerator 返回 null（tier=" + tier + "）");
            return null;
        }
        if (!ItemGrantSystem.GrantEquipInstance(inst))
        {
            Debug.LogError("[GridMapSession] 竞技场胜利奖励入存档失败：" + inst.equipName);
            return null;
        }
        Debug.Log($"[GridMapSession] 竞技场胜利发装备 tier={tier} name={inst.equipName} rarity={inst.rarity}");
        return inst;
    }

    static void RestoreOnTown()
    {
        Debug.Log("[GridMapDiag] RestoreOnTown called _returningToTown=" + _returningToTown);
        if (!_returningToTown) return;
        _returningToTown = false;
        RefreshHook();
        // 战斗里没抓到装备（异常/空背包）就回退职业开局套，别让棋子裸着回来。
        // 【2026-12-03 主人拍板「出来也要加载 用 loading03」】回图也走一遍 loading 遮罩
        //（图用 loading03，与进图的 loading02 区分），盖住回城后的地图重建重活。
        int storyChapter = _pendingPostBossStory;
        _pendingPostBossStory = 0;   // 先取后清，防重入
        // 【2026-12-06 主人反馈「战后怎么回到冒险界面，没有自动回地图」】格子战胜利出口已短路主线结算，
        // 但回城页默认会消费 PendingOpenAdventure 自动开冒险页盖住地图；这里在恢复地图前清掉它。
        TownHubController.PendingOpenAdventure = false;
        GridMapEntryLoading.RunWithLoading(
            () =>
            {
                GridMapUI.Show(_run, _fog, costume: _costumeSnapshot ?? BuildInitialCostumeSnapshot());
                // 🔴【2026-12-08 修「打完仗回图后点战斗格没反应」】方法上面的 RefreshHook 在 SceneLoaded
                // 回调里调，那时 GridMapUI 还是上一座 Town 场景销毁后的旧实例（Unity null）→ 直接 return，
                // 桥接没挂上；Show 重建的新实例上 BattleBridge 没有任何订阅者 → 回图后点战斗格只会
                // 打「战斗桥接未接入」警告、进不了战斗。必须在 Show 之后（新实例已建）再挂一次。
                RefreshHook();
                // 【2026-12-04】竞技场胜利奖励提示：toast 层级 11000 > loading 10000，遮罩期也能看见。
                // 装备已在 TryFinish 里写进存档，这里只播报，不依赖玩家点弹窗。
                if (_pendingArenaEquip != null)
                {
                    var eq = _pendingArenaEquip;
                    _pendingArenaEquip = null;
                    GlobalToastUI.Show($"恭喜获得【{eq.equipName}】，实力大增！", true);
                }
            },
            GridMapEntryLoading.ReturnBgResource,
            // 【2026-12-04 章末剧情补播】遮罩收完后播章末剧情（GridMapUI.MonoBehaviour 可起协程）
            () =>
            {
                // 预热/切页可能在这之后把 Town 页签拉到最前：遮罩收完再压一次，确保玩家看到的是地图。
                if (GridMapUI.Instance != null)
                    GridMapUI.Instance.transform.SetAsLastSibling();
                if (storyChapter > 0)
                {
                    var ui = GridMapUI.Instance;
                    if (ui != null)
                        ui.PlayPostBossStory(storyChapter);
                    else
                        Debug.LogWarning("[GridMapSession] 章末剧情补播：GridMapUI 未就绪，跳过");
                }
                // 【2026-12-06 支线线索链】战后回图：遮罩收完播收尾剧情（奖励已在 ReportBattleResult 落盘）
                var sqRun = _run;
                if (sqRun != null && sqRun.SideQuestOutroPending)
                {
                    var sqUi = GridMapUI.Instance;
                    if (sqUi != null)
                    {
                        sqRun.ClearSideQuestOutro();
                        sqUi.PlaySideQuestOutro();
                    }
                    else
                        Debug.LogWarning("[GridMapSession] 支线收尾剧情：GridMapUI 未就绪，待下次回图再播");
                }
            });
    }

    static void WireOnce()
    {
        if (_hooked) return;
        _hooked = true;
        // 回城场景就绪后恢复格子地图（只认 _returningToTown，避免误伤正常进/回城）。
        SceneManager.sceneLoaded += (scene, mode) =>
        {
            if (!Enabled || !_returningToTown || !GameSceneGate.IsTown) return;
            RestoreOnTown();
        };
    }

    /// <summary>GridMapUI.BattleBridge / OnChapterCompletedUI 是实例事件，UI 重建后要重挂（幂等）。</summary>
    static void RefreshHook()
    {
        var ui = GridMapUI.Instance;
        if (ui == null || ui == _hookedUi) return;
        if (_hookedUi != null)
        {
            _hookedUi.BattleBridge -= OnBattleRequested;
            _hookedUi.OnChapterCompletedUI -= OnChapterCleared;
        }
        ui.BattleBridge += OnBattleRequested;
        ui.OnChapterCompletedUI += OnChapterCleared;
        _hookedUi = ui;
    }

    /// <summary>
    /// 【12-05 主人拍板】格子地图探索度落盘：每章已走访可走格数 / 总可走格数。
    /// 在 ExitGridMap（玩家主动回城）和 OnChapterCleared（通关）时调用。
    /// 格子地图每次进图重新生成，visited 状态是运行时的，退出前必须落盘。
    /// </summary>
    public static void SaveGridExploreState()
    {
        if (!Enabled || _run == null || _chapterId <= 0) return;
        var data = SaveSystem.Instance?.Data;
        if (data == null)
        {
            Debug.LogError("[GridMapSession] 探索度写档失败：SaveSystem.Data 为空");
            return;
        }
        int visited = 0, total = 0;
        var cells = _run.Data.cells;
        for (int i = 0; i < cells.Length; i++)
        {
            if (cells[i].kind == GridCellKind.Blocked) continue;
            total++;
            if (cells[i].visited) visited++;
        }
        var entry = data.chapterGridExplore.Find(e => e.chapter == _chapterId);
        if (entry == null)
        {
            entry = new ChapterGridExploreEntry { chapter = _chapterId };
            data.chapterGridExplore.Add(entry);
        }
        entry.visitedCount = visited;
        entry.totalWalkable = total;
        // 【2026-12-06】位置 + seed + 已探索位图一并落盘，下次同 seed 重进才能接着上回走。
        entry.lastSeed = _seed;
        entry.lastCellIndex = _run != null ? _run.CurCellIndex : -1;
        entry.lastQuestIndex = _run != null ? _run.QuestIndex : 0;   // 【2026-12-07】任务节点推进位一并落盘
        entry.exploredBits = _fog != null ? _fog.ToBitList() : new List<int>();
        SaveSystem.Instance?.Save();
        Debug.Log($"[GridMapSession] 第 {_chapterId} 章探索度已保存：{visited}/{total}");
    }

    /// <summary>
    /// 【2026-12-02】格子地图打通最后一环 Boss → GridMapUI 转发本章完成 → 这里写解锁档。
    /// 单一出口：只在桥接中枢写，GridMapUI 不写档；格子地图强制普通难度，故走 MarkChapterCleared。
    /// 只写「解锁集合」（CanEnter 下一章的真源），不写 clearedStages / 真通关——格子图不等于主线整篇通关。
    /// </summary>
    static void OnChapterCleared()
    {
        if (!Enabled || _chapterId <= 0) return;
        var data = SaveSystem.Instance?.Data;
        if (data == null)
        {
            Debug.LogError("[GridMapSession] 章节通关写档失败：SaveSystem.Data 为空");
            return;
        }
        data.MarkChapterCleared(_chapterId);
        SaveGridExploreState();   // 【12-05】通关时也落盘探索度
        SaveSystem.Instance?.Save();
        // 【2026-12-04 章末剧情补播】置待播旗：RestoreOnTown 遮罩收完后播一次
        _pendingPostBossStory = _chapterId;
        Debug.Log($"[GridMapSession] 第 {_chapterId} 章通关，已写解锁档");
    }
}

/// <summary>
/// 格子战结束瞬间的"穿戴快照"：只供地图棋子显示换装，不写存档、不改背包。
/// <para>真源仍是战斗结束那一刻 BattleBagSystem 的生效穿戴；场景切换后即使背包被重置，
/// 地图上的 SPUM 形象也能和战斗里对得上。</para>
/// </summary>
public sealed class GridMapCostumeSnapshot
{
    readonly Dictionary<EquipSlotType, EquipInstance> _bySlot =
        new Dictionary<EquipSlotType, EquipInstance>();
    EquipInstance _mainHand;
    EquipInstance _offHand;

    /// <summary>true = 首次进图的职业开局快照（只填逻辑主/副手，需要按 HandRig 映射）。</summary>
    public bool IsInitial { get; private set; }

    /// <summary>在战斗出口调用：按所有槽位抓一次当前生效装备（含逻辑主/副手兜底）。</summary>
    public static GridMapCostumeSnapshot Capture(BattleBagSystem bag)
    {
        if (bag == null) return null;
        var snap = new GridMapCostumeSnapshot();
        foreach (EquipSlotType slot in System.Enum.GetValues(typeof(EquipSlotType)))
            snap._bySlot[slot] = bag.GetEquippedInSlot(slot);
        snap._mainHand = bag.GetEquippedInLogicalSlot(EquipSlotType.MainHand);
        snap._offHand = bag.GetEquippedInLogicalSlot(EquipSlotType.OffHand);
        return snap;
    }

    /// <summary>
    /// 【2026-12-03 首次进图】没有战斗背包时，按当前职业生成开局展示快照：
    /// 先取该职业已带出的持久装备（与角色页同口径），空槽回退起步套（含冠军/暮火/里程专属覆盖）。
    /// 只生成展示实例，不写存档、不碰 BattleBagSystem。
    /// </summary>
    public static GridMapCostumeSnapshot CaptureInitial(PlayerJobId job)
    {
        var snap = new GridMapCostumeSnapshot { IsInitial = true };
        var pool = SaveSystem.Instance?.Data?.legacyEquipPool;
        if (pool != null)
        {
            int jobInt = (int)job;
            for (int i = 0; i < pool.Count; i++)
            {
                var rec = pool[i];
                if (rec == null || rec.job != jobInt) continue;
                var inst = PersistentEquipConverter.FromPersistent(rec);
                if (inst == null) continue;   // 转换失败已由转换器 LogError
                var slot = WeaponLoadoutRules.ResolveLogicalSlot(inst);
                snap._bySlot[slot] = inst;    // 后者覆盖前者，与进战注入顺序一致
                if (slot == EquipSlotType.MainHand) snap._mainHand = inst;
                else if (slot == EquipSlotType.OffHand) snap._offHand = inst;
            }
        }
        if (snap._mainHand == null)
            snap._mainHand = PlayerJobDefs.CreateStarterEquipForDisplay(job, offHand: false);
        if (snap._offHand == null)
            snap._offHand = PlayerJobDefs.CreateStarterEquipForDisplay(job, offHand: true);
        snap._bySlot[EquipSlotType.MainHand] = snap._mainHand;
        snap._bySlot[EquipSlotType.OffHand] = snap._offHand;
        return snap;
    }

    /// <summary>快照里是否有任何一件装备（空快照不覆盖地图的初始职业套）。</summary>
    public bool HasAnyEquip
    {
        get
        {
            if (_mainHand != null || _offHand != null) return true;
            foreach (var kv in _bySlot)
                if (kv.Value != null) return true;
            return false;
        }
    }

    /// <summary>按穿戴槽取（HeroCostumeManager 原来的 GetEquippedInSlot 口径）。</summary>
    public EquipInstance Get(EquipSlotType slot)
    {
        EquipInstance e;
        return _bySlot.TryGetValue(slot, out e) ? e : null;
    }

    /// <summary>按逻辑主/副手取（HeroCostumeManager 的 rig 无效兜底口径）。</summary>
    public EquipInstance GetLogical(EquipSlotType slot)
    {
        if (slot == EquipSlotType.MainHand) return _mainHand;
        if (slot == EquipSlotType.OffHand) return _offHand;
        return null;
    }
}
