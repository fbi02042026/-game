// 战斗编排器 partial —— 波次推进核心（2026-12-06 瘦身：开战序列/剧情单位/帧更新已拆出）
// 剩余职责：波次状态字段、关卡加载、波次生命周期（停协程/重置/调度首波）、波间推进（倒计时/三选一/播报/治疗）。
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

// 战斗编排器 partial —— 2026-10-17 由 BattleManager.cs 纯位移拆出（手法 B，无逻辑改动）；
// 2026-12-06 按职责再拆：RescueEvents / BattleStart / StageFlow 各归各位，本文件只留波次核心。
public partial class BattleManager
{
    // === 波次系统（规划/出怪在 WavePlanner；此处只留本局状态） ===
    WavePlanner _wavePlanner;
    internal WavePlanner Planner => _wavePlanner ?? (_wavePlanner = new WavePlanner(this));
    /// <summary>本关抽到的关卡模式名；空 = 没走模式逻辑（仍是旧均分波次）。UI 播报用。</summary>
    public string StageModeName => _wavePlanner != null ? _wavePlanner.StageModeName : "";
    /// <summary>本关模式的播报文案（如「两侧都有敌人」），给玩家 3 秒读条时间。</summary>
    public string StageModeTelegraph => _wavePlanner != null ? _wavePlanner.StageModeTelegraph : "";

    internal List<WaveData> _waves = new List<WaveData>();
    internal int _totalWaves = 0;
    internal bool _allWavesSpawned = false;
    private bool _stageCleared = false;
    internal int _totalMonstersSpawnedThisStage = 0;
    // 2026-09-26 主人拍板：按本关击杀的物理/魔法怪数量推导「主导怪物类型」，用于掉落按类型分池。
    int _physicalKills, _magicKills;
    /// <summary>当前进行中的波次下标；-1=尚未开刷</summary>
    internal int _activeWaveIndex = -1;
    private bool _waveAnnounceRunning;
    Coroutine _waveAnnounceCo;
    /// <summary>跨大波三选一正在等玩家选：挡住 BeginNextWaveCountdown 每帧重入（2026-11-24）。</summary>
    bool _waveDraftPending;
    /// <summary>已为哪个 nextIdx 弹过 crossRound 三选一：防选完卡后 wave 还没刷、Emergency Update 又调 TryShowWaveClearDraft 重复弹（2026-11-24）。
    /// 每波 isRoundEnd 都该弹（路线 B 下每波都是回合末），故按 nextIdx 区分而非本关只弹一次；wave 刷出后 nextIdx 自然变化，无需手动重置。换关在 ResetWaveProgress 清回 -1。</summary>
    int _waveDraftDoneForNextIdx = -1;
    // 【2026-11-14 撤除】_waveGatePlayed「全关只播一次 Gate」的闸门已由「跨大波才播」取代，
    // 字段本身没有读取方了，按不留死字段的口径整段删掉（播报条件见波清链 crossRound）。
    // 【2026-10-17 主人报「切屏回来战斗卡住，人物站着不动」】波次闸门看门狗计时（真实时间）
    float _waveGateStuckSec;
    // 【2026-11-30 主人「什么时候都不要卡住关卡」】关卡流转看门狗计时（真实时间，见 TickStageFlowWatchdog）
    float _stageSettleStuckSec;
    float _cutsceneReleaseStuckSec;
    /// <summary>场清波尽却没人结算，连续多少秒判定为流程卡死（只兜卡死，不兜挂机：场上必须有怪才不累计）。</summary>
    const float STAGE_SETTLE_STUCK_SEC = 3f;
    /// <summary>演出占用战场却迟迟不释放的容忍秒数（正常狗营救全程 10s 内，30s 说明协程被切/异常）。</summary>
    const float CUTSCENE_RELEASE_STUCK_SEC = 30f;
    /// <summary>连杀计数</summary>
    private int _killCombo;
    private float _lastKillTime;
    /// <summary>
    /// 【2026-11-13 主人拍板】波流式衔接协程句柄：上一波出完后隔 WAVE_STREAM_GAP_SEC 秒
    /// 直接刷下一波（不等清场）。收口点：StopBattleSpawnCoroutines / ResetWaveProgress / StopWaveStream。
    /// </summary>
    Coroutine _waveStreamCo;
    /// <summary>友军连杀加速倍率（1~1.5）。</summary>
    public float KillComboSpeedMul { get; private set; } = 1f;

    void SyncKillComboHaste()
    {
        KillComboSpeedMul = GameConfig.GetKillComboSpeedMul(_killCombo);
    }

    // === 技能能量 ===
    /// <summary>
    /// 玩家技能能量 0~1，<b>每个技能槽各一条</b>（V6）。索引 = RunLoadout 的技能槽序。
    /// 只在盟友受击时按「伤害/最大生命」回充（见 AddCombatSkillEnergy），<b>冷却中的槽不充能</b> —— 这条是天然错峰的关键。
    /// 槽序同时是自动释放优先级：SkillSystem.GetReadyPlayerSkill 取第一个「能量满且不在冷却」的技能。
    /// </summary>
    #region 关卡加载与波次推进核心

    // —— 本关掉落快照基线（冒险页获得奖励弹窗用，见 AdventureRewardNotice）——
    long _stageGoldEarnedAtStart;
    int _stageTalentAtStart;
    int _stageEnchantAtStart;
    int _stageMatsAtStart;
    int _stageEquipCountAtStart;

    /// <summary>进关时记一次 RunStats 基线；关末差值 = 本关实际掉落（唯一口径，别处不要再算一遍）。</summary>
    void SnapshotStageRewardBaseline()
    {
        _stageGoldEarnedAtStart = RunStats != null ? RunStats.GoldEarned : 0;
        _stageTalentAtStart = RunStats != null ? RunStats.TalentGained : 0;
        _stageEnchantAtStart = RunStats != null ? RunStats.EnchantStoneDelta : 0;
        _stageMatsAtStart = RunStats != null ? RunStats.DecomposeMatDelta : 0;
        _stageEquipCountAtStart = RunStats != null && RunStats.EquipGains != null ? RunStats.EquipGains.Count : 0;
    }

    public void LoadStage(StageData stage)
    {
        MonsterStatsTable.Reload();
        StageDropTable.Reload();
        StageSpawnTable.Reload();
        TutorialBattleTable.Reload();
        MonsterAttackStyleTable.Reload();
        BattleQuestTable.Reload();
        SpritePickWeightTable.Reload();
        WaveSlotTable.Reload();
        ChapterStatScaleTable.Reload();
        ChapterRouteTable.Reload();
        StageEventTable.Reload(); // 事件层 V1.0：每关重载（缺表/关闭时 Draw 返回 null，回退无事件）
        BossStageVariantTable.Reload(); // Boss 关变体 V1.0：每关重载（缺表/关闭时回退「只有 Boss 本体」）

        currentStage = stage;
        // 【2026-10-22 新增】本关掉落快照基线：关末用「现值 − 基线」算本关实际掉落，
        // 供冒险页「获得奖励」弹窗（AdventureRewardNotice，与结算同账不新造数值）。
        SnapshotStageRewardBaseline();
        ClearAllMonsters();
        // 【2026-11-14 主人报「怪物信息也带到了下一关」】进关唯一出口统一清零：
        // 词条怪图标栈 / 本场去重表 / 还开着的怪物信息弹窗（原地换关不切场景，不在这里清就会跟过去）。
        AffixMonsterNoticeUI.ResetForNewStage();
        _waves.Clear();
        _totalWaves = 0;
        _allWavesSpawned = false;
        _stageCleared = false;
        _portalActive = false;
        _rewardSequenceStarted = false;
        ResetPortalGateState();
        _totalMonstersSpawnedThisStage = 0;
        // 【2026-10-05 波次排查】一局内连打多关时，任务金币只发第一关：
        // _stageQuestGoldGranted 原先只在 StartNewRun 复位，LoadStage 没复位，
        // 第 1 关领过之后永久为 true → 第 2 关起 TryGrantStageQuestGold 直接 return。
        _stageQuestGoldGranted = false;
        _physicalKills = 0;
        _magicKills = 0;
        _eliteToastShownThisStage = false;
        AllowMonsterMapEnter = false;
        // 纯冷却制：清能量换成「解除间隔 + 按槽位错峰上初始 CD」
        ResetPlayerSkillGcd();
        PrimePlayerSkillOpeningCooldowns();
        // 上一局/上一关残留的攻击/防御/暴击增益（定时增益层）必须清掉，否则会跨关带着走
        Hero.Instance?.attr?.ClearTimedBuffs();
        // 🔴【2026-11-12 主人拍板「必须是单关的」】上一关 Boss 三选一的战意在开场撤销：
        // run 三件套回第一章存档基线、tempBuffs 只按引用摘掉本关那一条（石像赐福等整局 buff 不动）。
        // 必须放在下面读取 heroMaxHp 之前，否则进关回血还会按上一关加过属性的上限算。
        RevertBossStageBlessing();
        // 【战斗白夜天气 T5】本关天气 debuff 挂摘（BattleManager.WeatherBuff.cs，独立引用字段）：
        // 订阅 BattleAtmosphere.OnChanged，与下方 T2 的 ApplyForStage 同步；同时装配 T3/T6 表现控制器（懒创建，随场景销毁）。
        BindWeatherBuffToAtmosphere();
        ResetMpForNewStage();
        HeroThunderUltimate.Instance?.ResetForBattle();
        // 2026-11-13 职业自带技能：每关重新送 30% 起步槽，攒槽不跨关继承。
        // 2026-11-13：ApplyForBattle 不是每关都走，这里兜住组件与事件订阅（幂等）。
        PlayerPassiveCombat.EnsureCareerAttached(Hero.Instance);
        PlayerPassiveCombat.Instance?.ResetCareerChargeForStage();

        float startX = GetStageStartX();
        float z = unitRoot != null ? unitRoot.position.z : 0f;
        // 只摆玩家/佣兵，不要改写用户的 SpawnPoint 坐标
        GameConfig.SetWorldPosition(hero.gameObject, GridArena.Place(startX, 0f, z));
        // 【2026-10-20 主人拍板·方案C】进关不再满血：血量跨关延续 + 基础回复 30%（STAGE_ENTRY_HEAL_PCT），
        // 恢复关回血 / 抽奖「回血N」卡 / 老虎机回血才有意义。开局满血由 Hero.InitNewRun 保证，此处对满血无副作用。
        float heroMaxHp = hero.attr.GetAttr(AttrType.MaxHp);
        hero.currentHp = Mathf.Min(heroMaxHp, hero.currentHp + heroMaxHp * GameConfig.STAGE_ENTRY_HEAL_PCT);
        GameConfig.AttachToUnitRoot(hero.transform);
        Vector3 mercBasePos = GridArena.Place(startX, 0f, z);
        MercenaryManager.Instance?.ResetMercenaries(mercBasePos);
        // 【2026-10-17】阵亡佣兵下一关复活（兑现 2026-10-06 拍板；只在新一关生效，反复重打同一关不白刷
        // —— fallenStages 由「通关」TickFallenMercsStagePassed 推进）
        ReviveFallenMercsForStage();
        // 镜头先对齐；偏左显示
        var follow = Camera.main != null ? Camera.main.GetComponent<CameraFollow>() : null;
        if (follow != null)
        {
            follow.offset = new Vector2(GameConfig.CAMERA_FOLLOW_OFFSET_X, 0f);
            follow.SetTarget(hero.transform);
        }
        isInBattle = true;
        Time.timeScale = 1f;
        FocusMarkSystem.Ensure()?.ResetForBattle();
        BattleUI.Instance?.EnsureBattleControls();
        // 【2026-10-11 主人拍板】**点装备弹出来的那几层同样要自动关掉** ——
        // 主人原话「点击装备出来的弹窗 开始战斗要自动关闭 跟背包一样」。
        // BackpackItemActionUI = 点装备后浮出的「装备 / 分解 / 丢弃」操作层；
        // EquipStatTipUI = 装备属性浮字。开打了还糊在屏幕上会挡住战斗 UI。
        BackpackItemActionUI.Instance?.Hide();
        EquipStatTipUI.Instance?.Hide();
        BattleUI.Instance?.EnsureRunSkillSlotsRepaired();
        // 【2026-10-05 主人拍板「不要摇杆了」→ 整条链路停用，先注释不删】
        // BattleJoystick.Instance?.SetVisible(true);

        // 触发章节背景切换
        SwitchBattleBackground(CurrentChapter);

        // 【2026-11-19 战斗昼夜天气 T2】按章节解析一次相位/天气，引导局强制白日晴（不受表影响）。
        {
            DayPhase phase = DayPhase.Day;
            WeatherType weather = WeatherType.Clear;
            if (Mode == null || Mode.Id != BattleModeId.Tutorial)
            {
                phase = ChapterThemeMapTable.GetAmbience(CurrentChapter);
                weather = ChapterThemeMapTable.GetWeather(CurrentChapter);
                if (AdventureUI.PendingGridWeather >= 0)
                {
                    // 【2026-12-03】格子地图战斗：天气用踩格时的格子天气（雪/雨 debuff 由 WeatherBuff 自动挂），读后即清
                    weather = (WeatherType)AdventureUI.PendingGridWeather;
                    AdventureUI.PendingGridWeather = -1;
                }
            }
            if (BattleAtmosphere.Instance != null)
                BattleAtmosphere.Instance.ApplyForStage(phase, weather);
        }

        // 按关卡类型切 BGM（Loading 中会记 pending，结束后再播）。
        // 【2026-10-31 主人拍板】竞技场对战与首领/精英同用 bgm_boss（新曲「boss战」）；普通关维持 bgm_battle。
        // 【2026-11-14 主人报「背景音乐还是重叠了」】胜负 jingle 原本只在 sceneLoaded 停，
        // 「点下一关」是原地换关不切场景 → 胜利曲还在响、新关 BGM 又起 = 两首叠在一起。
        // 进关是唯一出口，这里统一停一次（幂等，没在播时什么都不做），再切 BGM。
        GameSting.Stop();
        // 【2026-11-15 主人拍板「只在精英或者 boss 出现的波次里才换 boss 背景音乐」】
        // 进关先把波级选曲状态清零，必须放在下面所有切曲分支之前：
        // 不清会带着上一关的残留，让新关第一波小怪就响 boss 曲。
        GameBgm.SetBattleStrongWave(false);
        // 【2026-11-14 主人拍板「只有 BOSS 响 boss 曲」】裂隙精英层不再共用 bgm_boss：
        // 全局 TrackForStage(Elite) = Boss 的口径给主线/活动本留着，这里只给裂隙单独分流，
        // 于是第 2 层（现为普通层）与第 5/15 层（精英）都播 bgm_battle，只有 10/20/30 层播 boss 曲。
        if (IsEndlessRift)
        {
            // 【保留 11-14「只有 BOSS 层整层响 boss 曲」】裂隙曲目在进关一次性定死，不参与波级切曲；
            // 状态同步置位，保证静音/场景恢复（GuessTrackFromScene → TrackForStage）也按整层曲走，
            // 否则会把整层 boss 曲换成普通曲。裂隙 OffersRevive=false（11-02「死亡只能返回」），
            // 没有复活恢复这条路径，别按复活去理解这里。
            bool bossLayer = stage.type == StageType.Boss;
            GameBgm.SetBattleStrongWave(bossLayer);
            GameBgm.Play(bossLayer ? GameBgm.Track.Boss : GameBgm.Track.Battle);
        }
        else if (IsArena)
            GameBgm.Play(GameBgm.Track.Boss);
        else
            GameBgm.PlayForStage(stage.type);

        // 进关即写一次中断存档（后续由 BattleStateSaver 心跳续写退出时刻）
        BattleStateSaver.Instance?.SaveBattleState();

        if (Mode != null && Mode.Id == BattleModeId.Arena)
        {
            // 竞技场（2026-10-30 主人拍板「竞技场真战斗」）：不规划常规怪波——
            // 敌方 = 机器人佣兵镜像小队，开战过场结束后由 TrySpawnFirstWaveOnce 的 Arena 分支
            // 一次性生成（ArenaEnemySpawner.SpawnSquad），清场判定走 Update 的 Arena 分支。
            ArenaEnemySpawner.ResetForStage();
            Debug.Log($"[BattleManager] 竞技场建关：第{CurrentChapter}章地图（无常规怪波，敌=佣兵镜像小队）");
        }
        else if (Mode != null && Mode.Id == BattleModeId.LicenceExam)
        {
            // 执照考核（2026-12-11）：波表照常规划（1 波考官，怪物考官走 arena_elite_boss 模板）；
            // 人形考官的开场复位挂这里——首波口 TrySpawnFirstWaveOnce 起「首领来袭」播报协程，
            // 播完再生成（LicenceExamSpawner，见 CoLicenceExamBossAnnounceThenSpawn）。
            LicenceExamSpawner.ResetForStage();
            _licenceExamAnnounced = false;   // 复位播报标记，防上一局残留
            Debug.Log($"[BattleManager] 执照考核建关：第{CurrentChapter}章地图（1 波考官，{LicenceDefs.ExamTitleOf(LicenceExamIdx)}）");
        }
        else switch (stage.type)
        {
            case StageType.Normal:
                Planner.SetupNormalWaves(stage.stageIndex);
                break;
            case StageType.Elite:
                Planner.SetupEliteWaves(stage.stageIndex);
                break;
            case StageType.Boss:
                Planner.SetupBossWave(stage.stageIndex);
                break;
            case StageType.Rest:
                isInBattle = false;
                LoadRestStage();
                break;
            default:
                // 商人/诅咒/锻造/附魔等：静默当普通战斗关
                stage.type = StageType.Normal;
                Planner.SetupNormalWaves(stage.stageIndex);
                break;
        }

        ResetWaveProgress();

        BattleUI.Instance?.UpdateCharacterSlots();
        BattleUI.Instance?.UpdateSkillEnergy(0, 0f);
        BattleUI.Instance?.RefreshBattleHud();
        // 进关把进度条归零：【2026-10-21 主人拍板】顶部进度条改按当前关波次推进，进关 = 0 进度
        if (currentStage != null)
            BattleUI.Instance?.UpdateWaveProgress(0, _waves?.Count ?? 0);
        int monsterGoal = GetStageMonsterGoal();
        var stageQuest = BattleQuestConfig.GetStageQuest(CurrentChapter, stage.type, IsGoldDungeon, BattleDifficulty);
        // 【2026-10-31 主人拍板「没有任务通关金这个」】任务不再承诺金币：StageQuestClearGold 恒 0。
        // 连带效果（都是想要的）：TryGrantStageQuestGold 因 grant<=0 自然早退（:85 / 撤离 / 引导三条路都不发）、
        // BeginRewardSequence 的 bonusGold 回落到 GetClearGold 只给无限裂隙宝箱用、HUD 任务奖励区
        // 由 BattleUI.RefreshQuestReward 按 0 隐藏（不再显示「×N」）。
        // 任务文案（stageQuest.objective）照旧，只有奖励金没了。
        StageQuestClearGold = 0;
        // 下面三行（徽记/卷轴/礼物、支线岛、竞技场 清零）在上面恒 0 后已成冗余，
        // 按「下线≠删除」保留，将来要恢复任务通关金时它们仍是各自模式的豁免口径。
        // 徽记副本（2026-10-23 主人拍板「徽记副本不给金币」）：通关金清零，产出只有徽记
        // （BattleManager.Settlement → MercGrowInventory.GrantBadgeDungeonDrops）。
        // 不清会走普通 Elite 分支拿几十块通关金，HUD 也会显示 +N 金。
        // 卷轴副本（2026-10-24）：照徽记口径，通关金清零，产出只有招募卷轴。
        if (IsBadgeDungeon || IsScrollDungeon || IsGiftDungeon) StageQuestClearGold = 0;
        // 支线岛（2026-10-23 合并方案）：不发关卡任务金，HUD 不显示 +N 金（岛金=goldReward，走岛结算链）
        if (IsSideIsland) StageQuestClearGold = 0;
        // 竞技场挑战（2026-10-30 主人拍板「打赢不发金币，只获得积分和更高的排名」）：任务通关金一并清零
        if (IsArena) StageQuestClearGold = 0;
        _stageQuestObjective = stageQuest.objective;
        BattleUI.Instance?.UpdateQuest(_stageQuestObjective, 0, monsterGoal, StageQuestClearGold);

        if (isInBattle)
        {
            if (Rules.DirectorOwnsWaves)
                Planner.PrepareTutorialWaves();
            PlacePartyAt(startX, z);
            UnitsCanAct = false;
            _battleIntroFinished = false;
            _battleStartTime = Time.unscaledTime;
            _reviveUsedThisStage = false;   // 【2026-10-24】复活每关一次，关卡开始重置
            _revivedThisStage = false;      // 【2026-11-15】二次失败界面标记，同样随关卡开始重置
            EnsureMonsterPrefabReady();
            Analytics.StageStart(CurrentChapter, stage.stageIndex); // 埋点：关卡开始

            Debug.Log($"[BattleManager] LoadStage 战斗关 type={stage.type} waves={_waves?.Count ?? 0} heroX={UnitBase.GetCombatX(hero):F2}");

            if (Instance != this)
                Debug.LogError("[BattleManager] 当前实例不是单例实例！说明存在重复 BattleManager，Update/协程不会在本实例上运行");
            if (!gameObject.activeInHierarchy)
                Debug.LogError($"[BattleManager] 宿主 {gameObject.name} 未激活，协程与 Update 不会执行");

            StopBattleSpawnCoroutines();
            _battleStartCo = StartCoroutine(BattleStartSequenceCoroutine());
            MercBattleBanter.EnsureOn(this);
            // 教程关由 TutorialDirector 控刷怪，禁止硬性首波/紧急刷怪抢跑
            if (!Rules.SkipFirstWaveAuto)
                _firstWaveHardFallbackCo = StartCoroutine(CoFirstWaveHardFallback());
        }
        else
        {
            UnitsCanAct = true;
            Debug.LogWarning($"[BattleManager] 非战斗关 type={stage.type}，不刷怪");
        }
    }

    Coroutine _firstWaveHardFallbackCo;
    Coroutine _battleStartCo;   // 开战序列协程句柄（原为字符串版 StartCoroutine/StopCoroutine，难维护且走反射找方法）
    /// <summary>
    /// 战前剧情（TryPlayPreBattle）或进关抽奖进行中：硬刷兜底须等它结束，防止剧透/选卡时刷怪抢跑。
    /// 2026-09-29 起进关抽奖也复用这个标志，见 <see cref="CoStageEntryDraft"/>。
    /// </summary>
    bool _preBattleStoryPlaying;

    // 【2026-10-29 实时抽改版】正式关/金币本进关阶段「开始战斗」待办的队伍出发参数：
    // BattleStartSequenceCoroutine 暂存（那时还不能出发，要等玩家点「开始战斗」），
    // OnLiveStartFight 消费；撤离/重载经 StopBattleSpawnCoroutines 清掉，不残留。
    bool _liveStartAdvancePending;
    CameraFollow _liveStartFollow;
    /// <summary>
    /// 【2026-11-14 修「1-5 点开始战斗无反应」】玩家**已经点过**「开始战斗」的持久标记。
    /// <para>根因：Boss 关的 <c>CoBossStageBlessingChoice</c>（三选一）阻塞在「置 _liveStartAdvancePending」
    /// 之前，玩家在那一段里点开战 → <see cref="DoStartFight"/> 当场消费不到 pending → 之后协程把 pending
    /// 置上却没人再点按钮 → 队伍永久停在开战位（Editor.log 实证：怪已刷 monsters=1，全程零「出发采样」）。</para>
    /// <para>本标记只做一件事：协程走到出发点（Waves.cs 置 pending 那处）时补消费一次。
    /// 正常流程（玩家等按钮亮着点）里它同样为 true，但那时 pending 已当场消费、这里无 pending 可消费，
    /// 行为与改动前一致，不会二次出发。</para>
    /// </summary>
    bool _liveStartRequested;

    /// <summary>停掉开战/硬刷协程，避免连续 LoadStage 叠多个兜底。</summary>
    public void StopBattleSpawnCoroutines()
    {
        if (_battleStartCo != null)
        {
            StopCoroutine(_battleStartCo);
            _battleStartCo = null;
        }
        StopWaveAnnounce();
        // 【2026-11-13】波流式衔接协程一并停掉（换关/撤离/重载不残留，防旧计时串台刷怪）
        StopWaveStream();
        // 战前剧情若在播放中被打断，标志位必须复位，否则 CoFirstWaveHardFallback 会永久卡在等待里
        _preBattleStoryPlaying = false;
        // 【2026-10-29 实时抽改版】待出发的「开始战斗」一并作废（撤离/重载不残留）
        _liveStartAdvancePending = false;
        // 【2026-11-14】玩家已点标记同源作废：换关/撤离/重载后不该沿用上一关的点击意图
        _liveStartRequested = false;
        if (_firstWaveSpawnCo != null)
        {
            StopCoroutine(_firstWaveSpawnCo);
            _firstWaveSpawnCo = null;
        }
        if (_firstWaveHardFallbackCo != null)
        {
            StopCoroutine(_firstWaveHardFallbackCo);
            _firstWaveHardFallbackCo = null;
        }
        // 修点①：首波乱入剧情协程一并停（换关/撤离不残留）；_preBattleStoryPlaying 上面已复位，
        // _intruderStoryShownThisStage 由 ResetWaveProgress 清（StopCoroutine 不跑 finally，此处必须手动置空句柄）
        if (_intruderStoryCo != null)
        {
            StopCoroutine(_intruderStoryCo);
            _intruderStoryCo = null;
        }
        // 批次4（T5/T6 撤场兜底）：救场小队随换关/撤离/收尾撤场——🔴 不带到结算/下一关。
        // 正常路径已在波末收口（TickRescueSquadWaveEnd）撤过，这里幂等兜住中断路径。
        DespawnRescueSquad();
    }
    /// <summary>无视走路门槛，立刻刷下一波；失败则紧急造怪（不依赖配置/图集）</summary>
    void ForceSpawnFirstWaveNow() => Planner.ForceSpawnFirstWaveNow();

    void EmergencySpawnVisibleMonsters(int count) => Planner.EmergencySpawnVisibleMonsters(count);


    void ResetWaveProgress()
    {
        _activeWaveIndex = -1;
        _allWavesSpawned = false;
        _waveDraftPending = false;
        _waveDraftDoneForNextIdx = -1;
        // 【2026-11-13】换关重置波次时把流式衔接计时一并清掉，防上一关的协程串台
        StopWaveStream();
        _killCombo = 0;
        _lastKillTime = 0f;
        SyncKillComboHaste();
        CombatJuice.ResetComboToast();
        _firstWaveSpawned = false;
        _intruderStoryShownThisStage = false;   // 修点①（T8 关卡级口径）：换关允许下一关的首波乱入剧情再播
        _rescueShownThisStage = false;          // 批次4 T8（关卡级）：换关允许下一关再触发友军救场
        _rescueWaveEndHandled = false;          // 批次4 T8（关卡级）：波末成败/撤场闸随换关复位
        _petRescueStageActive = false;          // 【2026-11-23】换关允许关 3 未通关时再演狗剧情
        ResetBattleCutscene();                  // 【2026-11-23 统一编排器】停演出协程 + 清占用标志，防串台
        // 【2026-11-30】关卡流转看门狗计时随换关清零，防上一关的静止秒数带进新一关
        _stageSettleStuckSec = 0f;
        _cutsceneReleaseStuckSec = 0f;
        _battleIntroFinished = false;
        _battleStartTime = Time.unscaledTime;
        _reviveUsedThisStage = false;   // 【2026-10-24】复活每关一次，关卡开始重置
        _revivedThisStage = false;      // 【2026-11-15】二次失败界面标记，同样随关卡开始重置
        // 【2026-10-19 主人拍板】「击败」累计计数跨关卡不重置（原 ResetCombo 已删），新一局才在 StartNewRun 归零
        BattleSideHud.Instance?.SetWaveCountdown(false, 0f, false);
    }
    /// <summary>波次为空时强制补一波（兜底）</summary>
    void EnsureAtLeastOneWave() => Planner.EnsureAtLeastOneWave();


    void ScheduleFirstWaveSpawn()
    {
        if (_firstWaveSpawned) return;
        // ===== 修点①（2026-11-20 二次拍板④）首波链剧情钩子 =====
        // 首波（triggerNode=wave1 的 EV03）走本链同步刷出，不经 CoAnnounceThenSpawnNextWave
        //（那只管第 2 波起，:1134）——在此插同类三件套剧情，播完才刷首波。
        // 命中时协程接管本次调度（含失败重试），这里直接让路；_intruderStoryCo 进行中也幂等让路。
        if (_intruderStoryCo != null) return;
        if (TryStartIntruderStoryBeforeFirstWave()) return;
        TrySpawnFirstWaveOnce();
        if (_firstWaveSpawned || _firstWaveSpawnCo != null) return;
        _firstWaveSpawnCo = StartCoroutine(FirstWaveSpawnRetry());
    }

    IEnumerator FirstWaveSpawnRetry()
    {
        yield return new WaitForSecondsRealtime(0.35f);
        _firstWaveSpawnCo = null;
        TrySpawnFirstWaveOnce();
    }

    /// <summary>
    /// 立即刷下一波未刷出的波次（定时/加速共用）。怪刷在玩家前方并朝玩家移动。
    /// </summary>
    void SpawnNextPendingWave() => Planner.SpawnNextPendingWave();


    /// <summary>
    /// 【2026-11-23 主人拍板·狗营救分镜】整数制关 3 精英关的精英末波要不要当「首领来袭」播：
    /// 狗被打跑后先弹首领大图、再出精英。只认剧情已激活（_petRescueStageActive）的那一关的末波，
    /// 其它精英关 / 其它波恒 false，别处不用另写判定。
    /// </summary>
    internal bool IsPetRescueEliteWaveAnnounce(int waveIdx)
    {
        if (!_petRescueStageActive) return false;
        if (_waves == null || waveIdx < 0 || waveIdx >= _waves.Count) return false;
        if (waveIdx != _waves.Count - 1) return false;      // 只末波（精英关末波 = 精英波）
        var w = _waves[waveIdx];
        if (w == null || w.isBossWave) return false;
        // 【2026-11-26 二修】强盗波已按 Boss 打标（WavePlanner.Plan 写 isBossWave=true），
        // 上方 `w.isBossWave` 已早退，「首领来袭」由 Boss 主链播；本行退役保留（不删）。
        if (!string.IsNullOrEmpty(w.intruderEventId)) return false;
        return true;
    }

    /// <summary>清完当前波后出下一波：第 1 波清场播全关唯一一次「下一波来袭」Gate，其余普通波清完直接出兵，Boss 波仍走 CoAnnounceThenSpawnNextWave 播「首领来袭」再出兵（2026-11-13 v5 口径）</summary>
    void BeginNextWaveCountdown()
    {
        if (Rules.SkipWaveAnnounce) return;
        // 【2026-11-24 主人拍板】跨大波三选一没选完不许推进。本方法由 Update 每帧调用，
        // 弹层期间 _waveAnnounceCo 还是 null，必须自己挡重入，否则会重复弹。
        if (_waveDraftPending) return;
        // 【2026-11-23 主人「狗剧情在前一波播完、处理完再出首领来袭」】剧情播放期间不推进下一波。
        // 旧版这里没闸：Update 的 Emergency 每帧调本方法，狗插叙把 _preBattleStoryPlaying 置 true
        // 后，下一帧 hook 已 fired 返回 false → 直接排 CoAnnounceThenSpawnNextWave（首领来袭+刷 Boss），
        // 与狗剧情并行。剧情收窗后标志还原，下一帧从这里自然推进，狗已 DeployRescuedPet 归队助战。
        if (_preBattleStoryPlaying) return;
        // 【2026-11-23 统一编排器】演出占用战场期间一律不推进波次（唯一真源 = IsOccupyingBattlefield）。
        // 旧版散落的 phase=1/3 判断已随 4 个并发协程一起删除；演出结束由 finally 释放标志，
        // 下一帧 Update Emergency 自然补上首领来袭，无自锁、无抢跑。
        if (CutsceneOccupyingBattlefield) return;
        if (_allWavesSpawned || _portalActive || _stageCleared) return;
        int nextIdx = FindNextUnspawnedWaveIndex();
        if (nextIdx < 0)
        {
            _allWavesSpawned = true;
            StopWaveCountdown();
            return;
        }
        if (CountAliveMonsters() > 0) return;
        if (_waveAnnounceCo != null) return;

        // 【2026-11-23 统一编排器】第一波清完只"激活"判定（不插叙、照常刷第二波）；
        // 第二波刷出时由 Update → TryPlayDogRescueCutscene 启动单协程演出，占用标志自动拦本方法。
        TryPetRescueActivate();

        // 【2026-10-21 主人拍板】恢复关下线后血线口子消失 → 普通战斗波清完时全队回血（WaveClearHealRatio）。
        // 本方法是权威波清点：MonsterDeath.CoCheckWaveClearNextFrame 与 Update 清波检测两路都汇聚到这里，
        // _waveAnnounceCo 闸门保证每波只回一次；末波/Boss 波清完走 StartStageClearRewardSequence 通关链，
        // 不进本方法，不与通关链上的 TickFallenMercsStagePassed 回血叠加。死亡单位不复活、满血无操作。
        // 引导局波次由 TutorialDirector 直刷、不走本方法（按拍板不做特判）。
        // 【2026-10-22 主人拍板 v4.1】波清不回血：治疗出口只剩石像恢复事件（BattleStatueEventUI）、
        // 佣兵复活（护符/石像/下一关 fallen 养血）、通关链原有恢复（进关基础回复 STAGE_ENTRY_HEAL_PCT 等）。
        // HealPartyOnWaveCleared() 调用停用（注释保留）；函数与 WaveClearHealRatio 常量保留不删（下线≠删除）。
        // HealPartyOnWaveCleared();

        // 【2026-10-21 主人拍板】顶部进度条改按当前关波次推进：已清波数 = 下一个未刷波索引
        //（FindNextUnspawnedWaveIndex 返回第一个未刷波的下标 = 已刷完的波数，见 WavePlanner.Advance.cs:216）
        BattleUI.Instance?.UpdateWaveProgress(Mathf.Max(0, nextIdx), _waves != null ? _waves.Count : 0);
        // 【2026-11-23 主人拍板】黄昏关（以 Phase==Dusk 判定）清完第 1 波后渐变到夜晚；末波/白天关/夜关/引导局由方法内部判定自然不推进。
        BattleAtmosphere.Instance?.OnWaveCleared(Mathf.Max(0, nextIdx), _waves != null ? _waves.Count : 0);

        // 【2026-11-01 主人拍板】抽奖只在每层开始（CoStageEntryDraft），波清一律不弹抽奖窗：
        // 无限裂隙与正式关/金币本同款 —— 旧口径：5 秒倒计时（不冻结）→「下一波来袭」预告出兵（2026-11-12 起停用）。
        // 旧「裂隙每波清完弹连抽窗」（2026-10-21/26 口径）作废。整段在 _waveAnnounceCo 里，
        // :671 `if (_waveAnnounceCo != null) return;` 的防重入语义不变。
        // 【2026-11-13 v5 覆盖 11-12 口径】普通波仅第 1 波清场播一次「下一波来袭」Gate（复用现成播报链），
        // 其余普通波清完仍直接 SpawnNextPendingWave() 出兵；5 秒倒计时与「下一波来袭」旧链保持停用（只恢复一次 Gate 播报，不恢复倒计时）。
        // 旧 5 秒倒计时 + 下一波来袭预告整段停用，函数保留不删（下线≠删除）；
        // Boss 波仍走 CoAnnounceThenSpawnNextWave 播「首领来袭」，羁绊本 Boss 前剧情保留。
        bool boss = _waves != null && nextIdx < _waves.Count && _waves[nextIdx] != null && _waves[nextIdx].isBossWave;
        // 【2026-11-23 主人拍板·狗营救分镜】关 3 精英末波也走「首领来袭」大图：狗被打跑后先弹大图再出精英。
        if (!boss && IsPetRescueEliteWaveAnnounce(nextIdx))
        {
            _waveAnnounceCo = StartCoroutine(CoAnnounceThenSpawnNextWave());
            return;
        }
        // 【2026-11-14 主人拍板·覆盖 2026-11-13 v5「全关唯一一次 Gate」】
        // 「下一波来袭」只在**跨大波**那一拍播：下一个待刷波是另一个回合（大波）的首波时才播，
        // 同一大波里的小波之间一律直刷（配合 WAVE_STREAM_GAP_SEC=1 秒流式压上）——
        // 就是植物大战僵尸那种「一波跟一波涌上来，只有新的一大波才亮旗」的节奏。
        // 大波边界真源 = 上一波的 WaveData.isRoundEnd（FormalRoundEndFlags 铺的回合末标记）。
        if (!boss)
        {
            bool crossRound = nextIdx > 0
                && _waves != null && nextIdx - 1 < _waves.Count
                && _waves[nextIdx - 1] != null && _waves[nextIdx - 1].isRoundEnd;
            if (crossRound)
            {
                // 【2026-11-24 主人拍板·下线】原「跨大波先冻场三选一」已下线（TryShowWaveClearDraft 恒 false），
                // 跨大波直接播「下一波来袭」+ 出兵；同一大波内的小波仍是流式直刷。
                if (TryShowWaveClearDraft()) return;
                _waveAnnounceCo = StartCoroutine(CoAnnounceThenSpawnNextWave());
                return;
            }
            SpawnNextPendingWave();
            return;
        }
        _waveAnnounceCo = StartCoroutine(CoAnnounceThenSpawnNextWave());
    }

    /// <summary>
    /// 跨大波「三选一」（2026-11-24 主人拍板）：
    /// 冻场 → 按<b>抽奖的概率</b>掷一个类别 → 该类三选一 → 玩家选完（或倒计时随机选）才出下一波。
    ///
    /// <para>为什么用抽奖那套：主人要求「三选一的概率按抽奖的概率来」。<c>AvailableCategories()</c>
    /// 本身就是「有内容才进候选」——<b>佣兵满了 / 技能槽满了会自动从候选里消失</b>，
    /// 所以不用另写「满了怎么办」的分支；权重也只认 <see cref="SlotMachineDefs"/> 那一份。</para>
    ///
    /// <para>抽奖币方向传 <c>allowGold: false</c>：白送的奖励再抽回币没有意义（与老虎机免费三选一同口径）。</para>
    ///
    /// <para>返回 true = 已弹出，调用方不要再推进波次；false = 条件不满足，调用方走原流程。</para>
    /// </summary>
    bool TryShowWaveClearDraft()
    {
        // 【2026-11-24 主人拍板·下线】去掉波次间三选一（弹了但看不见，主人决定不要了）。
        // 跨大波直接走原流程：CoAnnounceThenSpawnNextWave 播「下一波来袭」+ 出兵。
        // 方法体保留不删（下线≠删除），老虎机抽奖 / 通关奖励的三选一仍走 LevelUpDraftUI，不受影响。
        return false;
#pragma warning disable CS0162 //  unreachable code 保留，方便日后恢复
        if (IsTutorialRun) { Debug.Log("[WaveClearDraft] SKIP: IsTutorialRun"); return false; }
        if (_waveDraftPending) { Debug.Log("[WaveClearDraft] SKIP: _waveDraftPending"); return false; }
        int draftNextIdx = FindNextUnspawnedWaveIndex();
        if (_waveDraftDoneForNextIdx == draftNextIdx) { Debug.Log("[WaveClearDraft] SKIP: already drafted for nextIdx=" + draftNextIdx); return false; }
        if (LevelUpDraftUI.IsShowing) { Debug.Log("[WaveClearDraft] SKIP: LevelUpDraftUI.IsShowing"); return false; }

        // 类别候选 & 权重复用抽奖系统（唯一真源，不另写一份概率）
        // 【2026-11-24】满员也给佣兵方向：这是免费奖励，选中后弹「换下谁」，不是花钱买到空包。
        var cats = SlotMachineSystem.AvailableCategories(allowMercWhenFull: true);
        if (cats == null || cats.Count == 0) { Debug.Log("[WaveClearDraft] SKIP: cats empty (skills=" + DraftPool.HasSkillContent() + " merc=" + DraftPool.HasMercContent(true) + " equip=" + DraftPool.HasEquipContent() + ")"); return false; }

        var cat = SlotMachineSystem.RollCategory(cats, allowGold: false);
        var cards = DraftPool.BuildCards(cat, true, allowMercWhenFull: true);
        if (cards == null || cards.Count == 0) { Debug.Log("[WaveClearDraft] SKIP: cards empty (cat=" + cat + ")"); return false; }

        var rd = RunDraftDirector.Instance ?? RunDraftDirector.Ensure(this);
        if (rd == null) { Debug.LogError("[WaveClearDraft] FATAL: RunDraftDirector.Ensure 也返回 null"); return false; }

        _waveDraftPending = true;
        Debug.Log("[WaveClearDraft] OK: cats=" + cats.Count + " cat=" + cat + " cards=" + cards.Count);
        LevelUpDraftUI.Show(cards, "波次奖励 · 选一个", card =>
        {
            _waveDraftPending = false;
            // 记录为哪个 nextIdx 弹过：wave 刷出前 Emergency Update 重复进来时被挡住；wave 刷出后 nextIdx 变化，下一个 crossRound 窗口可再弹。
            _waveDraftDoneForNextIdx = draftNextIdx;
            // 统一出口：生效 + 存档 + 刷 HUD + toast（与抽奖面板同一条链）
            if (card.IsValid) rd.OnCardPicked(card);

            // 【2026-11-24】满员选中佣兵卡会接着弹「换下谁」：等它收场再推进下一波，
            // 否则下一波会在替换弹窗底下刷出来。
            if (MercReplaceConfirmUI.IsOpen)
                StartCoroutine(CoAdvanceWaveAfterMercReplace());
            else
                AdvanceNextWaveAfterDraft();
        }, null, true, GameConfig.WAVE_CLEAR_DRAFT_SEC);
        return true;
#pragma warning restore CS0162
    }

    /// <summary>波间奖励收场后推进下一波（含通关/传送门/已在排队的拦截，口径与原来那段一致）。</summary>
    void AdvanceNextWaveAfterDraft()
    {
        if (_allWavesSpawned || _portalActive || _stageCleared || _waveAnnounceCo != null) return;
        _waveAnnounceCo = StartCoroutine(CoAnnounceThenSpawnNextWave());
    }

    /// <summary>满员替换弹窗收场后才推进下一波。</summary>
    IEnumerator CoAdvanceWaveAfterMercReplace()
    {
        while (MercReplaceConfirmUI.IsOpen) yield return null;
        AdvanceNextWaveAfterDraft();
    }

    // ============================================================
    // 【2026-11-13 主人拍板】波流式衔接：两拨合成一波
    // ============================================================
    // 原节奏 = 清一波 → 才来下一波（普通波 2026-11-12 起已无「下一波来袭」过场，但两拨仍分开）。
    // 现改为：上一波**出完**（出海协程结束）后隔 WAVE_STREAM_GAP_SEC=1 秒，下一波直接压上来，
    // 不等清场、允许场上叠怪 —— 玩家面前始终有足够的怪，升级成长感与紧张感都在。
    // 怪量口径不变（每波仍按既有表摇 10-15 等，只是衔接更紧）；Boss 波不参与流式，
    // 仍等场上清空后走「首领来袭」过场（2026-11-12 拍板保留）。

    /// <summary>上一波出完后调用：排 1 秒后的下一波。重复调用会重排（顺延），不叠协程。</summary>
    internal void ScheduleWaveStreamNext()
    {
        StopWaveStream();
        _waveStreamCo = StartCoroutine(CoWaveStreamNext());
    }

    IEnumerator CoWaveStreamNext()
    {
        // 用缩放时间：抽奖面板 / 剧情冻结时计时跟着停，不会在冻结里偷跑出怪
        yield return new WaitForSeconds(GameConfig.WAVE_STREAM_GAP_SEC);
        _waveStreamCo = null;
        TickWaveStreamSpawn();
    }

    /// <summary>流式衔接到点：能刷就刷（允许叠刷），不能刷就按原因顺延或放弃。</summary>
    void TickWaveStreamSpawn()
    {
        if (!isInBattle || _stageCleared || _runClosed || BattleLootMode.Active) return;
        if (_preBattleStoryPlaying) return;
        // 【2026-11-23 统一编排器】演出占用战场期间不流式刷怪，避免 WaitWaveCleared 永远清不完。
        if (CutsceneOccupyingBattlefield) return;
        // 2026-11-23 主人「下一波和剧情不要同时出现」：任何剧情正在播（timeScale=0 的全屏对白，
        // 或战场内不冻结时间的插叙演出）都顺延流式刷怪，绝不放弃——剧情收窗后下一拍自然补上。
        // 旧版只看 _preBattleStoryPlaying，覆盖不到羁绊本 Boss 前剧情/敌对乱入等未置该位的剧情。
        if (StoryDirector.Instance != null && StoryDirector.Instance.IsPlaying)
        {
            ScheduleWaveStreamNext();
            return;
        }
        int nextIdx = FindNextUnspawnedWaveIndex();
        if (nextIdx < 0) return;
        var next = _waves != null && nextIdx < _waves.Count ? _waves[nextIdx] : null;
        if (next == null || next.isBossWave) return;                    // Boss 波仍走清场 + 首领来袭
        if (_waveAnnounceCo != null || _waveAnnounceRunning) return;    // 「首领来袭」播报中不抢跑
        // 【2026-11-14 主人拍板「只有跨回合才播下一波来袭」】上一波是回合末（大波边界）时流式不抢跑：
        // 交给波清链 BeginNextWaveCountdown 的跨回合横幅（CoAnnounceThenSpawnNextWave）出兵。
        // 不加这道闸，1 秒流式会把 ch2 [2,2] / ch3+ [2,2,2] 的跨回合横幅全部吃掉（实测零横幅）。
        if (nextIdx > 0 && _waves != null && nextIdx - 1 < _waves.Count
            && _waves[nextIdx - 1] != null && _waves[nextIdx - 1].isRoundEnd)
            return;
        // 上一波还在出海（SpawnWave 会掐掉上一个出海协程，直接刷会截断上一波）→ 顺延再等 1 秒
        if (_spawnWaveCo != null) { ScheduleWaveStreamNext(); return; }
        Planner.SpawnNextPendingWave(allowStackWhileAlive: true);
    }

    void StopWaveStream()
    {
        if (_waveStreamCo != null)
        {
            StopCoroutine(_waveStreamCo);
            _waveStreamCo = null;
        }
    }

    /// <summary>
    /// 波清 → 倒计时 → 预告+出兵链。
    /// 🔴【2026-11-01 主人拍板】波清**不弹抽奖窗**，无限裂隙与正式关/金币本统一口径：
    /// 5 秒倒计时（不冻结，玩家可趁机实时抽——裂隙实时抽仍被 TryLiveDraw 守卫拦着，
    /// 裂隙的抽奖只发生在每层开始的 CoStageEntryDraft）→「下一波来袭」预告出兵。
    /// 旧「裂隙每波清完弹连抽窗」（2026-10-21/26 口径）随本拍板整体作废。
    /// 末波/Boss 波清完走 StartStageClearRewardSequence 通关链，不进本方法 → 末波后无波间流程。
    /// </summary>
    IEnumerator CoWaveIntermissionDraftThenNextWave()
    {
        // 【2026-10-22 主人拍板】石像未点 → 一并收起，不结转（原裂隙波清口径保留；
        // 正式关石像挂在旧波间抽奖窗上，实时抽改版后本就不弹，此处对裂隙兜一把）
        if (IsEndlessRift)
            BattleStatueEventUI.ForceCollapse();

        yield return CoWaveCountdown(5f);
        // 防撤离/死亡/通关后旧协程串台：当场退场（协程被外部 StopWaveAnnounce 停时同样安全）
        if (_runClosed || !isInBattle || _stageCleared) yield break;
        yield return CoAnnounceThenSpawnNextWave();
    }

    /// <summary>
    /// 【2026-10-29 主人拍板·实时抽改版】波清后的 5 秒倒计时：
    /// 复用侧栏「下一波 N」倒计时 UI（<c>BattleSideHud.SetWaveCountdown</c>，原定时波专用、
    /// 当前闲置，canSkip=false 不可点加速，显示「下一波 N / 即将出兵…」）。
    /// 期间<b>不冻结</b>战斗 —— 玩家可趁机点常显按钮实时抽。走完由调用方播预告出兵。
    /// 撤离/死亡/通关随时收显示退场。
    /// </summary>
    IEnumerator CoWaveCountdown(float sec)
    {
        float left = sec;
        while (left > 0f)
        {
            if (_runClosed || !isInBattle || _stageCleared)
            {
                BattleSideHud.Instance?.SetWaveCountdown(false, 0f, false);
                yield break;
            }
            BattleSideHud.Instance?.SetWaveCountdown(true, left, false);
            left -= Time.unscaledDeltaTime;
            yield return null;
        }
        BattleSideHud.Instance?.SetWaveCountdown(false, 0f, false);
    }

    /// <summary>
    /// 【2026-10-21 主人拍板】每个战斗波清完时的全队回血比例（占各自最大生命，可调）。
    /// 恢复关（RestStagePopupUI 流程）下线后补上的血线口子（P1-3 方案②）。
    /// </summary>
    internal const float WaveClearHealRatio = 0.10f;

    /// <summary>
    /// 【2026-10-21 主人拍板】波清回血：主角 + 全体存活佣兵各回 最大生命 × WaveClearHealRatio。
    /// 复用佣兵治疗技同款回血原语 SkillCastService.ApplyHealToUnit（钳上限 + 治疗飘字 + 治疗量统计），
    /// 不新建第二份回血、不额外加 UI。
    /// 【2026-10-22 主人拍板 v4.1】停用：唯一调用点（BeginNextWaveCountdown）已注释；函数与常量保留不删（下线≠删除）。
    /// </summary>
    void HealPartyOnWaveCleared()
    {
        HealUnitOnWaveCleared(hero);
        var mercs = MercenaryManager.Instance != null ? MercenaryManager.Instance.GetActiveMercs() : null;
        if (mercs != null)
        {
            for (int i = 0; i < mercs.Count; i++)
                HealUnitOnWaveCleared(mercs[i]);
        }
        // 【2026-11-28 主人拍板「让加血也给宠物加」】宠物不在 GetActiveMercs，波清回血也带到
        ForEachAlivePet(p => HealUnitOnWaveCleared(p));
    }

    void HealUnitOnWaveCleared(UnitBase unit)
    {
        // 死亡单位不复活；满血时 ApplyHealToUnit 内 gained≤0 自然无操作、无飘字
        if (unit == null || unit.isDead || unit.attr == null) return;
        SkillCast.ApplyHealToUnit(unit, unit.attr.GetAttr(AttrType.MaxHp) * WaveClearHealRatio);
    }

    void StopWaveAnnounce()
    {
        if (_waveAnnounceCo != null)
        {
            StopCoroutine(_waveAnnounceCo);
            _waveAnnounceCo = null;
        }
        BattleWaveAnnounceUI.Cancel();
        _waveAnnounceRunning = false;
    }

    internal void StopWaveCountdown()
    {
        BattleSideHud.Instance?.SetWaveCountdown(false, 0f, false);
    }

    void TickWaveAnnounceInterrupt()
    {
        if (!_waveAnnounceRunning || !UnitsCanAct || _stageCleared || _portalActive)
            return;

        if (CountAliveMonsters() > 0)
        {
            StopWaveAnnounce();
            StopWaveCountdown();
        }
    }

    IEnumerator CoAnnounceThenSpawnNextWave()
    {
        if (_waveAnnounceRunning || _stageCleared || _portalActive) yield break;
        if (FindNextUnspawnedWaveIndex() < 0) yield break;

        // 【2026-10-17 主人报「切屏回来战斗卡住，人物站着不动」】_waveAnnounceRunning / _waveAnnounceCo
        // 是「有借有还」闸门：预告协程若在播放中被中断（协程被停 / 播放链抛异常 / 切后台恢复首帧异常），
        // 标志没人清 → Update 里 `if (_waveAnnounceCo != null) return` 永远进不去，
        // 下一波永远不刷，英雄干站着没怪可打。与 2026-10-05 中途抽奖 UnitsCanAct 卡死同形态，
        // 同样用 try/finally 兜住归还。
        try
        {
            _waveAnnounceRunning = true;
            int nextIdx = FindNextUnspawnedWaveIndex();
            bool boss = nextIdx >= 0 && _waves != null && nextIdx < _waves.Count
                        && _waves[nextIdx] != null && _waves[nextIdx].isBossWave;
            // 【2026-11-23 主人拍板·狗营救分镜】关 3 精英末波按 Boss 播报（「首领来袭」大图 + 不叠下面那行字）
            bool bossLook = boss || IsPetRescueEliteWaveAnnounce(nextIdx);
            var kind = bossLook ? BattleWaveAnnounceUI.Kind.Boss : BattleWaveAnnounceUI.Kind.NextWave;
            // 带上本波原型播报（箭雨 / 夹击 / 围杀…），让玩家知道这波跟上一波不一样。
            // 【2026-10-07 主人拍板】Boss 波已经有「首领来袭」大图，下面不再叠一行字。
            string announce = (bossLook || Planner == null) ? "" : Planner.WaveAnnounceText(nextIdx);

            // 【T10】羁绊副本 Boss 前剧情：Boss 波刷出前播，播完再走「首领来袭」大图 + 刷怪。
            // 本协程期间 _waveAnnounceRunning=true，SpawnNextPendingWave 不会被提前触发（沿用既有闸门）。
            if (boss && IsBondDungeon)
            {
                bool bondDone = false;
                BondDungeonStoryBeats.PlayBeforeBoss(() => bondDone = true);
                float watchdog = 0f;
                while (!bondDone && watchdog < 300f)
                {
                    watchdog += Time.unscaledDeltaTime;
                    yield return null;
                }
                if (!bondDone) Debug.LogWarning("[BattleManager] 羁绊副本 Boss 前剧情 5 分钟未完成，强制放行 Boss 波");
            }

            // 【2026-11-26 主人拍板】友军助阵改到 Boss 战斗前就位，不再等 Boss 波打到 40% 血中途乱入。
            // 放在「首领来袭」播报前：三人先走进场说完话，播报后 Boss 立刻刷出，时序干净。
            if (boss)
                yield return CoPreBossRescueArrival();

            // ===== T3 敌对乱入：目标波开打前播剧情，播完才刷怪 =====
            // 门禁复用现成出口：只在线性正式主线放行；引导 / 羁绊 / 竞技场 / 活动副本 / 裂隙 零触发。
            bool intruderWave = nextIdx >= 0 && _waves != null && nextIdx < _waves.Count
                                && _waves[nextIdx] != null
                                && !string.IsNullOrEmpty(_waves[nextIdx].intruderEventId)
                                && _waves[nextIdx].intruderSlotCount > 0;
            bool intruderGate = IsFormalMainRun && !IsTutorialRun && !IsBondDungeon
                                && !IsArena && !IsActivityDungeon && !IsEndlessRift
                                && NormalOnlyContentAllowed(BattleDifficulty);   // 剧情只普通难度：困难/噩梦不播（与主线剧情统一口径）
            // 【2026-11-26 主人拍板】强盗原挪到关3/关7、替换末波；同日改回：关3 恢复本章怪物末波，只留关7。
            // 门禁仍读多关位真源（Plan 打标同款双保险）；关3 狗营救剧情照旧，不再有强盗抢时序。
            int curIntruderStageIdx = ChapterManager.Instance != null ? ChapterManager.Instance.currentStageIndex : -1;
            // 【2026-11-26】剧情一次性下沉到这里：强盗怪每关必刷（Plan 不再用旗挡打标），
            // 但对话仍按 eventId 全篇只播一次；老档在旧第6关播过 → 关7 照样刷强盗、只跳过台词。
            var intruderSave = SaveSystem.Instance?.Data;
            bool intruderStorySeen = false;
            if (intruderWave && intruderSave != null)
                intruderStorySeen = intruderSave.HasIntruderStorySeen(_waves[nextIdx].intruderEventId);
            if (intruderWave && intruderGate
                && IntruderEventDirector.IsBanditFlavorStage(curIntruderStageIdx)
                && !IntruderEventDirector.IsDogRescueBanditStage(curIntruderStageIdx)
                && !intruderStorySeen)
            {
                bool done = false;
                BattleEntryDraftPanel.Hide();   // 幂等：防抽奖按钮盖住对话窗（Settlement.cs:387 同款）
                bool playing = false;
                try
                {
                    // eventId 仅作 storyKey 传入（本批剧情只有一种，按章节分派台词）
                    playing = IntruderStoryBeats.TryPlayIntruder(CurrentChapter, _waves[nextIdx].intruderEventId, () => done = true);
                }
                catch (System.Exception e)
                {
                    Debug.LogWarning("[BattleManager] 敌对乱入剧情播放异常，放行本波: " + e.Message);
                    // 剧情可能已开播（timeScale 被压 0 / 对话窗停在半句）：强制收掉再放行，绝不卡 timeScale=0
                    StoryDirector.Ensure().StopPlaying();
                    var dlg = DialogueUI.Instance;
                    if (dlg != null) dlg.Hide();
                    playing = false;
                }
                if (playing)
                {
                    // 批次5 修2：开播即 Mark（防同关重进重播；多周目由 Plan 不打标兜底）
                    SaveSystem.Instance?.Data?.MarkIntruderStorySeen(_waves[nextIdx].intruderEventId);
                    float intruderWatchdog = 0f;
                    while (!done && intruderWatchdog < 300f)
                    {
                        intruderWatchdog += Time.unscaledDeltaTime;
                        yield return null;
                    }
                    if (!done) Debug.LogWarning("[BattleManager] 敌对乱入剧情 5 分钟未完成，强制放行本波");
                }
                // 【2026-11-30 修·强盗波一开打抽奖按钮整组消失】上面那次 Hide() 走的是 Finish()：
                // 它把 _liveMode 置 false + SetDraftVisible(false) 整组收掉（语义只是「别压住剧情窗」），
                // 而剧情播完这里原本没有任何还原 → 这一波从开打一路到结算都没有抽奖入口（1-7 实机反馈）。
                // 还原出口 = EnterLiveStart(null)：onFight == null 表示已经开打，不会再挂一个点了没反应的
                // 「开始战斗」（BeginLive 注释同口径）。本局本来就是 LiveMode 常显（intruderGate 限定正式主线）。
                // 【2026-12-10 主人拍板「抽奖只留挂机一个入口」】正式主线已改走「仅开战」，
                // 这里必须按本局形态还原：仅开战局恢复成「无抽奖」的面板，绝不能把抽奖按钮还原回来。
                if (BattleEntryDraftPanel.IsFightOnlyMode)
                    BattleEntryDraftPanel.EnterFightOnly(null, hideFightButton: true);
                else
                    BattleEntryDraftPanel.EnterLiveStart(null);
            }

            yield return BattleWaveAnnounceUI.CoPlay(kind, announce);
        }
        finally
        {
            _waveAnnounceRunning = false;
            _waveAnnounceCo = null;
            StopWaveCountdown();
        }

        // 【2026-11-23 统一编排器】演出占用战场期间不补刷下一波（本条出口是唯一没走
        // BeginNextWaveCountdown 闸的路径）：直接跳过，下一帧 Update Emergency 在演出释放后自然补上。
        if (!_stageCleared && !_portalActive && CountAliveMonsters() <= 0 && !CutsceneOccupyingBattlefield)
            SpawnNextPendingWave();
    }

    IEnumerator CoPlayWaveAnnounceOnly()
    {
        if (_waveAnnounceRunning || _stageCleared || _portalActive) yield break;
        if (FindNextUnspawnedWaveIndex() < 0) yield break;

        _waveAnnounceRunning = true;
        int nextIdx = FindNextUnspawnedWaveIndex();
        bool boss = nextIdx >= 0 && _waves != null && nextIdx < _waves.Count
                    && _waves[nextIdx] != null && _waves[nextIdx].isBossWave;
        var kind = (boss || IsPetRescueEliteWaveAnnounce(nextIdx)) ? BattleWaveAnnounceUI.Kind.Boss : BattleWaveAnnounceUI.Kind.NextWave;
        // 带上本波原型播报（箭雨 / 夹击 / 围杀…），让玩家知道这波跟上一波不一样。
        // 【2026-10-07 主人拍板】Boss 波已经有「首领来袭」大图，下面不再叠一行字。
        string announce = (kind == BattleWaveAnnounceUI.Kind.Boss || Planner == null) ? "" : Planner.WaveAnnounceText(nextIdx);
        yield return BattleWaveAnnounceUI.CoPlay(kind, announce);
        _waveAnnounceRunning = false;
    }

    [System.Obsolete("Countdown end spawns directly; announce runs at countdown start.")]
    IEnumerator CoAnnounceAndSpawnNextWave()
    {
        yield return CoPlayWaveAnnounceOnly();
        if (!_stageCleared && !_portalActive && CountAliveMonsters() <= 0)
            SpawnNextPendingWave();
    }

    /// <summary>预告播放中点击加速：立刻出兵</summary>
    public bool TrySkipToNextWave()
    {
        if (!isInBattle || _stageCleared || _portalActive) return false;
        if (!_waveAnnounceRunning) return false;
        if (CountAliveMonsters() > 0) return false;
        if (FindNextUnspawnedWaveIndex() < 0) return false;

        UIManager.Instance?.ShowToast("加速出兵");
        GamePerf.Log("[BattleManager] 加速下一波");

        StopWaveAnnounce();
        StopWaveCountdown();
        SpawnNextPendingWave();
        return true;
    }

    /// <summary>兼容旧调用名</summary>
    void TrySpawnWaveByProgress() => SpawnNextPendingWave();
    void TrySpawnWavesApproachingScreen() => SpawnNextPendingWave();
    int FindNextUnspawnedWaveIndex() => Planner.FindNextUnspawnedWaveIndex();


    int _aliveMonsterCache = -1;
    int _aliveMonsterCacheFrame = -1;

    internal int CountAliveMonsters()
    {
        int frame = Time.frameCount;
        if (_aliveMonsterCacheFrame == frame && _aliveMonsterCache >= 0)
            return _aliveMonsterCache;

        int n = 0;
        for (int i = 0; i < monsters.Count; i++)
            if (monsters[i] != null && !monsters[i].isDead) n++;
        _aliveMonsterCache = n;
        _aliveMonsterCacheFrame = frame;
        return n;
    }

    /// <summary>
    /// 生成/移除怪物后必须调用：CountAliveMonsters 的缓存只按帧失效，
    /// 同一帧内刷完怪立刻再读会拿到刷怪前的旧值（曾导致引导关误判"没刷出来"而补刷一整波）。
    /// </summary>
    internal void InvalidateAliveMonsterCache()
    {
        _aliveMonsterCacheFrame = -1;
        _aliveMonsterCache = -1;
    }

    int GetStageMonsterGoal()
    {
        int goal = 0;
        if (_waves != null)
        {
            for (int i = 0; i < _waves.Count; i++)
            {
                var w = _waves[i];
                if (w == null) continue;
                if (Rules.QuestCountsOnlySpawnedWaves && !w.spawned) continue;
                goal += w.monsterCount;
            }
        }
        return Mathf.Max(1, goal);
    }

    public void RefreshStageQuestProgress()
    {
        int goal = GetStageMonsterGoal();
        int defeated = Mathf.Clamp(_defeatedMonsterKills, 0, goal);
        BattleUI.Instance?.UpdateQuest(_stageQuestObjective, defeated, goal, StageQuestClearGold);
    }

    public static void GetBattleVisibleX(out float minX, out float maxX, float pad = 0.7f)
    {
        var cam = Camera.main;
        if (cam == null || !cam.orthographic)
        {
            minX = -6f;
            maxX = 6f;
            return;
        }
        // 【2026-11-24】判定锁现状：读不随动态视野缩放变化的基准，点击落点 / 刷怪点不漂移。
        // 【2026-12-03 俯视竞技场】可视"逻辑 X"范围 = 世界 Y 向（半跨 = ArenaOrthoSize）
        float halfW = GridArena.Active
            ? (float.IsNaN(TopDownArenaPresenter.ArenaOrthoSize)
                ? GameConfig.CombatJudgeOrthoSize()
                : TopDownArenaPresenter.ArenaOrthoSize)
            : GameConfig.CombatJudgeOrthoSize() * cam.aspect;
        float cx = GridArena.Active ? cam.transform.position.y : cam.transform.position.x;
        minX = cx - halfW + pad;
        maxX = cx + halfW - pad;
        if (maxX - minX < 1.5f)
        {
            minX = cx - 2f;
            maxX = cx + 2f;
        }
    }

    internal void EnsureMonsterPrefabReady()
    {
        // 【2026-10-05 主人拍板「资源层 fail fast」】原先 PoolManager 为空是静默 return，
        // 怪刷不出来后波次层只会无限重播「下一波来袭」。这里必须报出来。
        if (PoolManager.Instance == null)
        {
            Debug.LogError("[BattleManager] PoolManager 未就绪，怪物预制体无从加载");
            return;
        }
        if (PoolManager.Instance._monsterPrefab != null) return;
        var prefab = Resources.Load<GameObject>("Prefabs/Monster/Monstersmoban")
                  ?? Resources.Load<GameObject>("Prefabs/Monster/Monster");
        if (prefab != null)
        {
            PoolManager.Instance.Preload("Monster", prefab, 8);
            PoolManager.Instance._monsterPrefab = prefab;
            Debug.Log("[BattleManager] 补载怪物预制体: " + prefab.name);
        }
        else
            Debug.LogError("[BattleManager] 找不到怪物预制体 Prefabs/Monster/Monstersmoban");
    }

    /// <summary>
    /// 切换战斗背景：根据章节加载对应的视差背景
    /// </summary>
    void SwitchBattleBackground(int chapter)
    {
        ParallaxBackground parallax = FindObjectOfType<ParallaxBackground>();
        if (parallax != null)
        {
            parallax.SwitchBackground(chapter);
            parallax.ResetHeroOrigin();
        }
        else
        {
            Debug.LogWarning("[BattleManager] ParallaxBackground未找到，跳过背景切换");
        }
    }

    #endregion
}
