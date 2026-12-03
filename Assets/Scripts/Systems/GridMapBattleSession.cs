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
        _run = GridMapRun.Generate(chapterId, seed);
        _fog = new GridMapFog(_run.Data);
        _chapterId = chapterId;
        _pendingCellIndex = -1;
        _awaitingResult = false;
        _resultConsumed = false;
        _returningToTown = false;
        // 新开一章：背包里有装备就用背包（例如刚打完仗直接进下一章），
        // 否则按当前职业生成开局展示快照（初始装备/已带出的持久装备），不再裸 SPUM。
        _costumeSnapshot = BuildInitialCostumeSnapshot();
        RefreshHook();
        // 【2026-12-03】只有首次进图播入场过场；战斗返回 / 体力不足恢复走 Show 默认 false。
        GridMapUI.Show(_run, _fog, playIntro: true);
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
        if (!StaminaSystem.TrySpendForGridBattle(cost))
        {
            GridMapUI.Show(_run, _fog,
                costume: _costumeSnapshot ?? BuildInitialCostumeSnapshot());   // 体力不足：不进战斗，地图继续可走
            ShowStaminaShortPopup(cost);
            Debug.LogWarning("[GridMapSession] 体力不足，遭遇战取消 cost=" + cost);
            return;
        }

        _pendingCellIndex = ask.cellIndex;
        _awaitingResult = true;
        _resultConsumed = false;
        _returningToTown = false;
        GridMapUI.Instance?.Hide();       // 地图 UI 在 Town 场景 Canvas 下，进战斗前收起；run 由本类持有不销毁

        // 借既有主线入口进本：清标记后设章号 + 普通难度，保证 ResolveMode 走 Normal。
        // 【2026-12-03】精英格 → 俯视竞技场模式；其余战斗格保持原主线入口一字不变。
        AdventureUI.ResetPendingFlags();
        AdventureUI.PendingBattleChapter = _chapterId;
        AdventureUI.PendingBattleDifficulty = 0;
        AdventureUI.PendingGridEliteArena = ask.elite;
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
        // 已消费的本场重复调用也要短路（返回 true 但不再回传），否则会漏进主线结算链。
        if (_resultConsumed) return true;
        if (!IsGridBattle) return false;
        _awaitingResult = false;
        _resultConsumed = true;
        _returningToTown = true;
        int cell = _pendingCellIndex;
        _pendingCellIndex = -1;
        if (_run != null) _run.ReportBattleResult(cell, won);
        // 🔴 在离开战斗场景前抓穿戴快照：地图棋子要"战斗中什么样就什么样"。
        // 用 InstanceQuiet 避免在收尾期误建单例；拿不到就保持旧快照，不造假装。
        var bag = BattleBagSystem.InstanceQuiet;
        if (bag != null)
        {
            var snap = GridMapCostumeSnapshot.Capture(bag);
            _costumeSnapshot = snap != null && snap.HasAnyEquip ? snap : null;
        }
        Debug.Log($"[GridMapSession] 遭遇战结束 cell={cell} won={won}，回格子地图");

        // 回城场景加载完成后恢复 UI（sceneLoaded 单一出口，见 WireOnce）。
        // 统一走异步切场景，恢复只在 sceneLoaded 里做——避免同帧调用栈里 _resultConsumed 被提前归位。
        GameSceneManager.Instance?.LoadTownScene();
        return true;
    }

    static void RestoreOnTown()
    {
        if (!_returningToTown) return;
        _returningToTown = false;
        _resultConsumed = false;   // 回程完成：本场已消费标志归位，避免后续正常主线结算被误短路
        RefreshHook();
        // 战斗里没抓到装备（异常/空背包）就回退职业开局套，别让棋子裸着回来。
        // 【2026-12-03 主人拍板「出来也要加载 用 loading03」】回图也走一遍 loading 遮罩
        //（图用 loading03，与进图的 loading02 区分），盖住回城后的地图重建重活。
        GridMapEntryLoading.RunWithLoading(
            () => GridMapUI.Show(_run, _fog, costume: _costumeSnapshot ?? BuildInitialCostumeSnapshot()),
            GridMapEntryLoading.ReturnBgResource);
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
        SaveSystem.Instance?.Save();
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
