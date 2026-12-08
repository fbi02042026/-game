using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 一局格子地图状态机（纯运行时，不碰 UI / 存档 / 战斗实现）。
/// <para>· 通行判定只有一处：<see cref="GridMapData.CanEnter"/>（kind != Blocked），迷雾/天气/遇敌掷点一概不读；</para>
/// <para>· 只沿 4 条边走；走一步 = 0 体力；普通遇敌按 <see cref="GridMapDefs.EncounterChance"/> 掷点；</para>
/// <para>· 战斗只发 <see cref="OnBattleRequested"/> 回调，胜负由外部调用 <see cref="ReportBattleResult"/> 回传；</para>
/// <para>· 任务链按 questIndices 顺序推进，最后一环恒为 Boss，打赢 Boss 才发 <see cref="OnChapterCompleted"/>。</para>
/// </summary>
public partial class GridMapRun
{
    /// <summary>战斗桥接请求（只带参数，不含任何战斗实现）。</summary>
    public struct BattleAsk
    {
        public int cellIndex;
        public int col;
        public int row;
        /// <summary>必要战斗 / Boss：未通关不放行</summary>
        public bool required;
        /// <summary>可选战斗 / 精英：弹「打 / 绕开」</summary>
        public bool optional;
        public bool elite;
        public bool boss;
        /// <summary>1~2 波，给战斗侧的参数</summary>
        public int waves;
        public GridWeather weather;
        public int seed;
        /// <summary>
        /// 【2026-12-04 主人提醒「其他挑战类的boss或精英也会出现在格子地图上」】
        /// 本格挑战怪的 monster_stats id（精英竞技场用）；空 = 用 arena_elite_boss 本章表默认。
        /// 挑战类 Boss/精英各有各的怪，生成侧按格填它，波表优先解析它。
        /// </summary>
        public string eliteMonsterId;
    }

    /// <summary>每走多少格推进一个时段（🔴 只有 Day/Dusk/Night 三值，没有 Dawn）。</summary>
    public const int StepsPerPhase = 25;
    const int DefaultCorruptEveryNSteps = 12;

    readonly GridMapData _data;
    readonly int _chapterId;
    readonly int _seed;
    /// <summary>独立的掷点流，与生成流分离，避免改生成器影响运行时手感。</summary>
    readonly System.Random _rollRnd;
    readonly HashSet<int> _battleCleared = new HashSet<int>();

    int _curCol;
    int _curRow;
    int _questIndex;
    int _steps;
    int _stepsInPhase;
    DayPhase _phase = DayPhase.Day;

    int _pendingOptional = -1;
    int _pendingGamble = -1;
    int _pendingCamp = -1;
    int _pendingBattleIndex = -1;
    BattleAsk _pendingBattle;
    int _checkpointIndex = -1;
    bool _completed;

    /// <summary>侵蚀开关（配表，默认关）。扩散只改 Walkable 格，不吞锚点。</summary>
    public bool EnableCorruption = false;
    /// <summary>每走 N 步扩散一格。</summary>
    public int CorruptEveryNSteps = DefaultCorruptEveryNSteps;

    /// <summary>【2026-12-05 遭遇战概率道具】遇敌概率乘数（1.0=正常，0.5=罗盘减半，2.0=诱饵翻倍）。</summary>
    public float EncounterChanceMultiplier = 1.0f;
    /// <summary>【2026-12-06 主人拍板】罗盘剩余秒数（0=未生效）。购买后限时生效，期间遇敌概率 ×0.5。</summary>
    public float CompassRemain = 0f;
    /// <summary>【2026-12-06 主人拍板】诱饵剩余秒数（0=未生效）。购买后限时生效，期间遇敌概率 ×2.0。</summary>
    public float BaitRemain = 0f;

    /// <summary>
    /// 「已探索」查询钩子，由 GridMapUI 注入 GridMapFog.IsExplored（传送点只跳已探索格）。
    /// 🔴 仅用于 Portal 传送；不进 CanEnter，也不影响走格。
    /// </summary>
    public Func<int, bool> IsExplored { get; set; }

    // ── 事件（UI 只读订阅，不回写领域数据）──
    public event Action<int, int, GridCell> OnCellEntered;
    public event Action<BattleAsk> OnBattleRequested;
    public event Action<int, bool> OnBattleResolved;
    public event Action<BattleAsk> OnOptionalBattleOffered;
    public event Action<int> OnOptionalBattleDeclined;
    public event Action<int> OnGambleOffered;
    public event Action<int, bool, int> OnGambleResolved;
    public event Action<int> OnCampOffered;
    public event Action<int> OnCampRested;
    public event Action<int> OnQuestNodeCompleted;
    public event Action<int> OnQuestNodeUnlocked;
    public event Action OnChapterCompleted;
    public event Action<DayPhase> OnDayPhaseChanged;
    public event Action<int, int> OnCellCorrupted;

    GridMapRun(GridMapData data, int chapterId, int seed)
    {
        _data = data;
        _chapterId = chapterId;
        _seed = seed;
        _rollRnd = new System.Random(unchecked(seed * 104729 ^ chapterId * 6151 ^ (int)0x5f3759df));

        _curCol = data.startCol;
        _curRow = data.startRow;
        var start = data.Get(_curCol, _curRow);
        start.visited = true;
        data.Set(_curCol, _curRow, start);
    }

    /// <summary>生成并开启一局：内部调 GridMapDefs.Generate，落点为起点，任务索引从 0 起。</summary>
    public static GridMapRun Generate(int chapterId, int seed)
    {
        var data = GridMapDefs.Generate(chapterId, seed);
        // 【2026-12-08 地图编辑器】可选：用编辑器导出的表现层覆盖地面/装饰（无文件则保持程序生成）
        GridMapEditLoader.Apply(data, chapterId);
        var run = new GridMapRun(data, chapterId, seed);
        run.InitWander();   // 【2026-12-03 探索层】游荡精英初始落点：离起点远、避开主路与锚点
        run.InitCritters();   // 【2026-12-03 小生物】按 critter_spawn 表全图撒 8~12 只装饰小动物（避开游荡格）
        run.InitMonsters();   // 【2026-12-07 地块小怪】主线可见怪（按区域/等级分档，越深越强）+ 探索区隐形伏击
        return run;
    }

    // ─────────────────────────────────────────────────────────────
    // 走位
    // ─────────────────────────────────────────────────────────────

    /// <summary>
    /// 尝试走到四邻格。🔴 通行只认 CanEnter；迷雾/遇敌/侵蚀都不参与判定。
    /// 走成功顺序：更新坐标 → visited → 派格子事件 → 普通格掷遇敌 → 推进昼夜 → 侵蚀扩散（先走位后扩散）。
    /// </summary>
    public bool TryWalk(int col, int row)
    {
        if (_completed) return false;
        if (!IsFourNeighbour(col, row)) return false;
        if (!_data.CanEnter(col, row)) return false;

        // 必打格 / Boss 未通关不放行（只能先打，不能绕过）
        int curIdx = _data.Index(_curCol, _curRow);
        GridCell cur = _data.Get(_curCol, _curRow);
        if ((cur.kind == GridCellKind.BattleRequired || cur.kind == GridCellKind.Boss)
            && !_battleCleared.Contains(curIdx))
        {
            if (_pendingBattleIndex >= 0)
            {
                var again = OnBattleRequested;
                if (again != null) again(_pendingBattle);
            }
            return false;
        }

        _curCol = col;
        _curRow = row;
        int idx = _data.Index(col, row);
        var cell = _data.Get(col, row);
        cell.visited = true;
        _data.Set(col, row, cell);

        _steps++;
        _stepsInPhase++;

        var entered = OnCellEntered;
        if (entered != null) entered(col, row, cell);

        DispatchCell(idx, cell);
        TickWander(idx);   // 【2026-12-03 探索层】游荡怪：靠近就跑 / 步数到了自走换位
        TickMonsters(idx);   // 【2026-12-07 地块小怪】周围一圈有可见怪→扑击进战斗；踩中隐形伏击→直接遭遇战

        // 【2026-12-05 主人拍板】去掉随机遭遇战：不再走 Walkable 掷点。
        // 怪物已经以可见地块形式存在（BattleRequired/BattleOptional/Elite/Boss），
        // 玩家点格走过去打，不需要随机冒出来挡路。

        AdvancePhaseIfNeeded();
        SpreadCorruptionIfNeeded();
        return true;
    }

    /// <summary>严格四邻接：不允许斜走 / 八方向。</summary>
    bool IsFourNeighbour(int col, int row)
    {
        int dc = col - _curCol;
        int dr = row - _curRow;
        return (dc == 0 && (dr == 1 || dr == -1)) || (dr == 0 && (dc == 1 || dc == -1));
    }

    void DispatchCell(int idx, GridCell cell)
    {
        // 任务链：完成当前节点才推进（顺序必达）
        TryCompleteQuest(idx);

        // 【2026-12-03 探索层】游荡怪蹲在这：走可选战斗通道（按精英算），绕开可再踩再弹
        if (idx == _wanderCellIndex && !_battleCleared.Contains(idx))
        {
            OfferWanderBattle(idx);
            return;
        }

        switch (cell.kind)
        {
            case GridCellKind.BattleOptional:
            case GridCellKind.Elite:
                OfferOptionalBattle(idx, cell);
                break;
            case GridCellKind.BattleRequired:
                if (!_battleCleared.Contains(idx)) FireBattle(MakeAsk(idx, cell, true, false, false));
                break;
            case GridCellKind.Boss:
                if (!_battleCleared.Contains(idx))
                {
                    // Boss 是任务链最后一环：踏上来时 TryCompleteQuest 已推进，
                    // 这里判「最后一环已完成 / 正当前」，避免推进后 CurrentQuestCellIndex 变 -1 而打不起来。
                    if (_questIndex >= _data.questIndices.Count - 1)
                        FireBattle(MakeAsk(idx, cell, true, false, true));
                }
                break;
            case GridCellKind.Gamble:
                if (!cell.consumed)
                {
                    _pendingGamble = idx;
                    var g = OnGambleOffered;
                    if (g != null) g(idx);
                }
                break;
            case GridCellKind.Camp:
                _pendingCamp = idx;
                var c = OnCampOffered;
                if (c != null) c(idx);
                break;
            default:
                // Walkable / Shop / Rest / Story / Event / Chest / Portal / Corrupt / Blocked
                // 由 UI 自行表现；本状态机不写任何实现
                break;
        }
    }

    void RollEncounter(int idx, GridCell cell)
    {
        float chance = GridMapDefs.EncounterChance(_chapterId, (int)_phase) * EncounterChanceMultiplier;
        if (chance <= 0f) return;
        if (_rollRnd.NextDouble() < chance)
            FireBattle(MakeAsk(idx, cell, true, false, false));
    }

    BattleAsk MakeAsk(int idx, GridCell cell, bool required, bool optional, bool boss)
    {
        var ask = new BattleAsk();
        ask.cellIndex = idx;
        ask.col = idx % _data.cols;
        ask.row = idx / _data.cols;
        ask.required = required;
        ask.optional = optional;
        ask.elite = cell.kind == GridCellKind.Elite;
        ask.boss = boss;
        ask.waves = boss ? 2 : 1;
        ask.weather = cell.weather;
        ask.seed = _seed;
        return ask;
    }

    void FireBattle(BattleAsk ask)
    {
        _pendingBattleIndex = ask.cellIndex;
        _pendingBattle = ask;
        var h = OnBattleRequested;
        if (h != null) h(ask);
    }

    void OfferOptionalBattle(int idx, GridCell cell)
    {
        if (cell.consumed || _battleCleared.Contains(idx)) return;
        _pendingOptional = idx;
        var ask = MakeAsk(idx, cell, false, true, false);
        var h = OnOptionalBattleOffered;
        if (h != null) h(ask);
    }

    /// <summary>可选战斗选「打」：转战斗桥接（回调，不实现战斗）。</summary>
    public bool AcceptOptionalBattle(int cellIndex)
    {
        if (cellIndex != _pendingOptional) return false;
        _pendingOptional = -1;
        var cell = _data.Get(cellIndex % _data.cols, cellIndex / _data.cols);
        var ask = MakeAsk(cellIndex, cell, false, true, false);
        if (IsWanderPending) ask.elite = true;   // 【2026-12-03 探索层】游荡怪那把按精英算（高奖励+竞技场）
        FireBattle(ask);
        return true;
    }

    /// <summary>可选战斗选「绕开」：格子置 consumed（UI 据此置灰），不再弹。</summary>
    public bool DeclineOptionalBattle(int cellIndex)
    {
        if (cellIndex != _pendingOptional) return false;
        _pendingOptional = -1;
        _wanderPending = false;
        var cell = _data.Get(cellIndex % _data.cols, cellIndex / _data.cols);
        cell.consumed = true;
        _data.Set(cellIndex % _data.cols, cellIndex / _data.cols, cell);
        var h = OnOptionalBattleDeclined;
        if (h != null) h(cellIndex);
        return true;
    }

    /// <summary>
    /// 【2026-12-03】宝箱等非战斗格领取后的消耗标记唯一出口。
    /// 🔴 战斗格不许从这里消耗：必经/Boss 只能走 ReportBattleResult，可选战斗走 Accept/Decline。
    /// </summary>
    public bool ConsumeCell(int cellIndex)
    {
        if (cellIndex < 0 || cellIndex >= _data.cells.Length) return false;
        var cell = _data.cells[cellIndex];
        if (cell.consumed) return false;
        if (cell.kind == GridCellKind.BattleRequired || cell.kind == GridCellKind.Boss
            || cell.kind == GridCellKind.BattleOptional || cell.kind == GridCellKind.Elite) return false;
        cell.consumed = true;
        _data.cells[cellIndex] = cell;
        return true;
    }

    /// <summary>
    /// 战斗桥接回传结果。won=false 保留 pending 供重试；won=true 才放行必打格 / 完成 Boss。
    /// </summary>
    public void ReportBattleResult(int cellIndex, bool won)
    {
        if (_pendingBattleIndex < 0 || cellIndex != _pendingBattleIndex) return;
        if (!won)
        {
            var f = OnBattleResolved;
            if (f != null) f(cellIndex, false);
            return;
        }

        BattleAsk ask = _pendingBattle;
        _pendingBattleIndex = -1;
        _pendingBattle = default(BattleAsk);
        _battleCleared.Add(cellIndex);
        // 【2026-12-06 支线线索链】打赢的是线索目标 → 发奖、支线格消耗、回图播收尾剧情
        OnSideQuestBattleWon(cellIndex);
        ClearWanderIfDefeated(cellIndex);   // 【2026-12-03 探索层】游荡怪被打赢：清位，图标消失
        ClearMonsterIfDefeated(cellIndex);   // 【2026-12-07 地块小怪】被打赢：gone，回图不再画

        var cell = _data.Get(ask.col, ask.row);
        cell.consumed = true;
        _data.Set(ask.col, ask.row, cell);

        if (ask.boss)
        {
            TryCompleteQuest(cellIndex);
            CompleteChapter();
        }

        // 【2026-12-04 格子地图任务触发】打赢一场 → 密度行 clear_stages 进度 +1（横版不经过此处）
        MainQuestSystem.NotifyGridBattleWon(_chapterId);

        var h = OnBattleResolved;
        if (h != null) h(cellIndex, true);
    }

    /// <summary>未通关退回当前格时，UI 可主动重发同一条战斗请求。</summary>
    public bool RetryPendingBattle()
    {
        if (_pendingBattleIndex < 0) return false;
        var h = OnBattleRequested;
        if (h != null) h(_pendingBattle);
        return true;
    }

    // ─────────────────────────────────────────────────────────────
    // 赌格 / 营地 / 传送
    // ─────────────────────────────────────────────────────────────

    /// <summary>
    /// 赌格结算接口。押注扣费与奖励发放复用现有奖励出口（ResourceWallet.TrySpend / Add，
    /// 赔率与押注物由经济侧配表定）——TODO：经济侧接线；本批只留调用点，不实现结算。
    /// </summary>
    public bool ResolveGamble(int cellIndex, bool win, int stake)
    {
        if (cellIndex != _pendingGamble) return false;
        _pendingGamble = -1;
        var cell = _data.Get(cellIndex % _data.cols, cellIndex / _data.cols);
        cell.consumed = true;
        _data.Set(cellIndex % _data.cols, cellIndex / _data.cols, cell);
        var h = OnGambleResolved;
        if (h != null) h(cellIndex, win, stake);
        return true;
    }

    /// <summary>
    /// 营地过夜：体力回满（走现有 ResourceWallet.Add 出口，不改 StaminaSystem 任何数值）
    /// + 设检查点 + 跳回白天。UI 在「休息到天亮」按钮里调。
    /// </summary>
    public bool RestAtCamp()
    {
        if (_pendingCamp < 0) return false;
        int idx = _pendingCamp;
        _pendingCamp = -1;

        int need = StaminaSystem.Max - StaminaSystem.Current;
        if (need > 0)
            ResourceWallet.Add(ResourceWallet.ResourceType.Stamina, need);

        _checkpointIndex = idx;
        _phase = DayPhase.Day;
        var p = OnDayPhaseChanged;
        if (p != null) p(_phase);
        var h = OnCampRested;
        if (h != null) h(idx);
        return true;
    }

    /// <summary>
    /// 【2026-12-06】重进同一张地图时把棋子放回上次格子：只写坐标 + visited，
    /// 不派 OnCellEntered、不掷遇敌、不推进昼夜、不碰任务链（和 TryPortal 的"不算走格"同口径）。
    /// 只在同 seed 的存档恢复路径调用；格子不可进入时直接拒绝，不硬塞。
    /// </summary>
    public bool RestorePosition(int cellIndex)
    {
        if (_completed || cellIndex < 0 || cellIndex >= _data.cells.Length) return false;
        int col = cellIndex % _data.cols;
        int row = cellIndex / _data.cols;
        if (!_data.CanEnter(col, row)) return false;
        _curCol = col;
        _curRow = row;
        var cell = _data.Get(col, row);
        cell.visited = true;
        _data.Set(col, row, cell);
        return true;
    }

    /// <summary>
    /// 【2026-12-07 主人「任务点的位置要固定」】同 seed 重进地图时恢复主线推进位：
    /// 不恢复的话 _questIndex 回到 0，罗盘/任务卡「前往」会指回第一个任务节点，看着像任务点换位置了。
    /// 只接受 [0, questIndices.Count]（= Count 表示整条链走完，Boss 尚未打赢）。
    /// </summary>
    public void RestoreQuestIndex(int index)
    {
        if (index < 0) index = 0;
        if (index > _data.questIndices.Count) index = _data.questIndices.Count;
        _questIndex = index;
    }

    /// <summary>
    /// 传送点互跳：目标必须是 Portal 且「已探索」（由 IsExplored 钩子查迷雾位图；
    /// 未注入时退回 cell.visited）。传送不算走格，不掷遇敌、不推进昼夜。
    /// </summary>
    public bool TryPortal(int targetCellIndex)
    {
        if (_completed || targetCellIndex < 0 || targetCellIndex >= _data.cells.Length) return false;
        if (!_data.portalIndices.Contains(targetCellIndex)) return false;
        if (targetCellIndex == _data.Index(_curCol, _curRow)) return false;

        int col = targetCellIndex % _data.cols;
        int row = targetCellIndex / _data.cols;
        if (!_data.CanEnter(col, row)) return false;

        bool explored = IsExplored != null ? IsExplored(targetCellIndex) : _data.cells[targetCellIndex].visited;
        if (!explored) return false;

        _curCol = col;
        _curRow = row;
        var cell = _data.Get(col, row);
        cell.visited = true;
        _data.Set(col, row, cell);

        var h = OnCellEntered;
        if (h != null) h(col, row, cell);
        return true;
    }

    // ─────────────────────────────────────────────────────────────
    // 任务链 / 章节
    // ─────────────────────────────────────────────────────────────

    void TryCompleteQuest(int cellIndex)
    {
        if (_questIndex < 0 || _questIndex >= _data.questIndices.Count) return;
        if (_data.questIndices[_questIndex] != cellIndex) return;

        _questIndex++;
        var done = OnQuestNodeCompleted;
        if (done != null) done(cellIndex);
        if (_questIndex < _data.questIndices.Count)
        {
            var next = OnQuestNodeUnlocked;
            if (next != null) next(_data.questIndices[_questIndex]);
        }
    }

    void CompleteChapter()
    {
        if (_completed) return;
        _completed = true;
        var h = OnChapterCompleted;
        if (h != null) h();
    }

    // ─────────────────────────────────────────────────────────────
    // 昼夜 / 侵蚀
    // ─────────────────────────────────────────────────────────────

    void AdvancePhaseIfNeeded()
    {
        if (_stepsInPhase < StepsPerPhase) return;
        _stepsInPhase -= StepsPerPhase;
        // 🔴 DayPhase 只有三值：Day → Dusk → Night → Day，没有 Dawn
        if (_phase == DayPhase.Day) _phase = DayPhase.Dusk;
        else if (_phase == DayPhase.Dusk) _phase = DayPhase.Night;
        else _phase = DayPhase.Day;
        var h = OnDayPhaseChanged;
        if (h != null) h(_phase);
    }

    void SpreadCorruptionIfNeeded()
    {
        if (!EnableCorruption || CorruptEveryNSteps <= 0) return;
        if (_steps <= 0 || _steps % CorruptEveryNSteps != 0) return;

        var candidates = new List<int>();
        for (int i = 0; i < _data.cells.Length; i++)
        {
            if (_data.cells[i].kind != GridCellKind.Walkable) continue;
            if (IsAnchor(i)) continue;
            int col = i % _data.cols;
            int row = i / _data.cols;
            if (!HasCorruptNeighbour(col, row)) continue;
            candidates.Add(i);
        }
        if (candidates.Count == 0) return; // 没有侵蚀种子就不凭空生成

        int pick = candidates[_rollRnd.Next(candidates.Count)];
        var cell = _data.cells[pick];
        cell.kind = GridCellKind.Corrupt;
        _data.cells[pick] = cell;
        var h = OnCellCorrupted;
        if (h != null) h(pick % _data.cols, pick / _data.cols);
    }

    bool HasCorruptNeighbour(int col, int row)
    {
        for (int d = 0; d < 4; d++)
        {
            int nc = col + GridMapDefs.DirCol[d];
            int nr = row + GridMapDefs.DirRow[d];
            if (!_data.InBounds(nc, nr)) continue;
            if (_data.Get(nc, nr).kind == GridCellKind.Corrupt) return true;
        }
        return false;
    }

    /// <summary>🔴 侵蚀绝不吞：起点 / Boss / 任务节点 / 营地 / 传送点 / 玩家当前格。</summary>
    bool IsAnchor(int idx)
    {
        if (idx == _data.Index(_data.startCol, _data.startRow)) return true;
        if (idx == _data.Index(_data.bossCol, _data.bossRow)) return true;
        if (idx == _data.Index(_curCol, _curRow)) return true;
        if (idx == _wanderCellIndex) return true;   // 【2026-12-03 探索层】游荡怪蹲的格也别吞（侵蚀默认关，开着时不吃它）
        if (_data.campIndices.Contains(idx)) return true;
        if (_data.portalIndices.Contains(idx)) return true;
        if (_data.questIndices.Contains(idx)) return true;
        return false;
    }

    // ─────────────────────────────────────────────────────────────
    // 只读查询（给 UI）
    // ─────────────────────────────────────────────────────────────

    public GridMapData Data { get { return _data; } }
    public int ChapterId { get { return _chapterId; } }
    public int Seed { get { return _seed; } }
    public int CurCol { get { return _curCol; } }
    public int CurRow { get { return _curRow; } }
    public int CurCellIndex { get { return _data.Index(_curCol, _curRow); } }
    public GridCell CurCell { get { return _data.Get(_curCol, _curRow); } }
    public int QuestIndex { get { return _questIndex; } }
    public int QuestCount { get { return _data.questIndices.Count; } }
    public bool IsChapterCompleted { get { return _completed; } }
    public DayPhase Phase { get { return _phase; } }
    public int Steps { get { return _steps; } }
    public int StepsToNextPhase { get { return StepsPerPhase - _stepsInPhase; } }
    public int CheckpointIndex { get { return _checkpointIndex; } }
    public BattleAsk PendingBattle { get { return _pendingBattle; } }
    public int PendingBattleIndex { get { return _pendingBattleIndex; } }
    public int PendingOptionalIndex { get { return _pendingOptional; } }
    public int PendingGambleIndex { get { return _pendingGamble; } }
    public int PendingCampIndex { get { return _pendingCamp; } }

    public int CurrentQuestCellIndex
    {
        get
        {
            if (_questIndex < 0 || _questIndex >= _data.questIndices.Count) return -1;
            return _data.questIndices[_questIndex];
        }
    }

    public bool CurrentQuestCell(out int col, out int row)
    {
        int idx = CurrentQuestCellIndex;
        if (idx < 0)
        {
            col = -1;
            row = -1;
            return false;
        }
        col = idx % _data.cols;
        row = idx / _data.cols;
        return true;
    }

    public GridCell CellAt(int col, int row) { return _data.Get(col, row); }
    public bool WasVisited(int col, int row) { return _data.Get(col, row).visited; }
    public bool IsConsumed(int col, int row) { return _data.Get(col, row).consumed; }
    public bool IsBattleCleared(int cellIndex) { return _battleCleared.Contains(cellIndex); }
    public bool IsQuestCell(int cellIndex) { return _data.questIndices.Contains(cellIndex); }
    /// <summary>该格是第几个任务节点（0 起，按 questIndices 顺序）；不是节点返回 -1。</summary>
    public int QuestOrderIndexOf(int cellIndex)
    {
        for (int i = 0; i < _data.questIndices.Count; i++)
            if (_data.questIndices[i] == cellIndex) return i;
        return -1;
    }
    public bool IsCompletedQuestCell(int cellIndex)
    {
        for (int i = 0; i < _questIndex && i < _data.questIndices.Count; i++)
            if (_data.questIndices[i] == cellIndex) return true;
        return false;
    }
}
