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

    /// <summary>当前是否有一场格子地图遭遇战在战斗场景中（胜负出口据此短路主线结算）。</summary>
    public static bool IsGridBattle => Enabled && _awaitingResult;

    /// <summary>
    /// 进入一章的开放地图：生成 run + fog 并显示。格子地图唯一开图入口，
    /// 由冒险页 NewStage 节点（主人接线）调用；不碰 AdventureUI 的进本标记。
    /// </summary>
    public static GridMapRun EnterChapter(int chapterId, int seed)
    {
        if (!Enabled)
        {
            Debug.LogWarning("[GridMapSession] 桥接开关关闭，EnterChapter 空转");
            return null;
        }
        WireOnce();
        _run = GridMapRun.Generate(chapterId, seed);
        _fog = new GridMapFog(_run.Data);
        _chapterId = chapterId;
        _pendingCellIndex = -1;
        _awaitingResult = false;
        _resultConsumed = false;
        _returningToTown = false;
        RefreshHook();
        GridMapUI.Show(_run, _fog);
        Debug.Log($"[GridMapSession] 进入第 {chapterId} 章格子地图");
        return _run;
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

        // 体力：沿用主线 ADVENTURE_COST 口径（格子地图方案 P0-5 细化时只改这一处）。
        if (!StaminaSystem.TrySpendForAdventure())
        {
            GridMapUI.Show(_run, _fog);   // 体力不足：不进战斗，地图继续可走
            Debug.LogWarning("[GridMapSession] 体力不足，遭遇战取消");
            return;
        }

        _pendingCellIndex = ask.cellIndex;
        _awaitingResult = true;
        _resultConsumed = false;
        _returningToTown = false;
        GridMapUI.Instance?.Hide();       // 地图 UI 在 Town 场景 Canvas 下，进战斗前收起；run 由本类持有不销毁

        // 借既有主线入口进本：清标记后设章号 + 普通难度，保证 ResolveMode 走 Normal。
        AdventureUI.ResetPendingFlags();
        AdventureUI.PendingBattleChapter = _chapterId;
        AdventureUI.PendingBattleDifficulty = 0;
        if (ChapterManager.Instance != null) ChapterManager.Instance.SetChapter(_chapterId);
        GameSceneManager.Instance?.LoadBattleScene();
        Debug.Log($"[GridMapSession] 遭遇战开打 cell={ask.cellIndex} boss={ask.boss} elite={ask.elite} waves={ask.waves}");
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
        GridMapUI.Show(_run, _fog);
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
