using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

// 怪物单位 partial —— 2026-10-17 由 Monster.cs 纯位移拆出（无逻辑改动）
// 职责：入场走位（BeginMapEnter/AIUpdate 入场段）、索敌策略、交战循环
public partial class Monster
{
    // 【2026-10-14 主人拍板】索敌多策略：近战按距离 / 远程先打脆皮职业 / 部分怪挑血少的打。
    // 策略在 Init 里 style 定稿后抽一次；评分与选择在 MonsterTargeting.Pick。
    MonsterTargetingPolicy _targetingPolicy = MonsterTargetingPolicy.Distance;
    public MonsterTargetingPolicy TargetingPolicy => _targetingPolicy;

    // 【2026-11-20 主人拍板】词条怪吐槽改「进屏后再说」：刷怪时 Arm，AIUpdate 检测进屏消费一次。
    bool _affixBanterArmed;
    public void ArmAffixBanter() => _affixBanterArmed = true;

    // 【2026-11-20 主人拍板】近战小怪开打站定后稍微分散：复用 Hero 的车道容错偏移（换目标抽一次固定 ±Y，
    // 幅度 LANE_ALIGN_TOLERANCE=0.12 < 近战出手闸 MELEE_LANE_ALIGN_TOL=0.22，不影响普攻）。
    // 只给普通近战小怪开；精英/Boss 走原样，不碰其演出。
    protected override bool UseLaneAlignTolerance => !_isBossUnit && !_eliteWave;

    // 【2026-10-14 主人拍板】Boss 多段切换索敌策略：每隔 BOSS_TARGET_SHIFT_INTERVAL 按
    // Distance→SquishyJob→LowHp 轮换；目标真变了就在新目标头顶弹红色「锁」（BossTargetMark）。
    float _bossTargetShiftCd;
    UnitBase _lastBossMarkTarget;
    private bool _isEnteringMap;
    /// <summary>
    /// 剧情前置暂停（UnitsCanAct=false 且 AllowMonsterMapEnter=true）时，怪只走到屏幕边缘就停，
    /// 此时 _isEnteringMap 仍为 true（要等「！」之后才继续推进到交战点）。
    /// 引导流程要「最后一只怪站定就弹对白」，靠这个标志判断，不能只等 _isEnteringMap 变 false。
    /// </summary>
    private bool _enterAtPauseStop;
    private Vector3 _enterTargetPos;
    private float _enterSpeed = 1.6f;

    /// <summary>是否仍在从屏外走进交战点。</summary>
    public bool IsEnteringMap => _isEnteringMap;

    /// <summary>已走到「剧情暂停位」（屏幕边缘）并站定；对引导来说等于「这只怪已入场完毕」。</summary>
    public bool EnterAtPauseStop => _enterAtPauseStop;

    /// <summary>从地图边缘缓步走向交战点；faceDir 为入场朝向（左进场朝右=1，右进场朝左=-1）</summary>
    public void BeginMapEnter(Vector3 engagePos, int faceDir = -1)
    {
        // 【2026-10-11 主人拍板】入场不再飞：速度挂钩自身 MoveSpeed（旧常量 MONSTER_ENTER_SPEED=1.0 是正常移速的 2.9 倍）。
        float moveSpeed = attr.GetAttr(AttrType.MoveSpeed);
        if (moveSpeed <= 0f)
        {
            Debug.LogError($"[Monster] {gameObject.name} MoveSpeed={moveSpeed}，入场无法推进。");
            return;
        }
        float enterMul = _isBossUnit ? 1f : Random.Range(0.9f, 1.15f);
        _enterTargetPos = engagePos;
        _enterSpeed = moveSpeed * GameConfig.MONSTER_ENTER_SPEED_MUL * enterMul;
        _isEnteringMap = true;
        if (_isBossUnit)
            BattleBossHpBar.PlayBossIntro(this); // BOSS 出场：血条入场演出，与走进场同时进行
        else if (_eliteWave)
            BattleBossHpBar.RefreshFromField();  // 【2026-10-14 主人拍板】精英出场也弹屏幕血条
                                                 //（原来要等第一次受击才刷新出来，引导宿敌战一直没血条）
        _enterAtPauseStop = false;
        // 【2026-12-03 俯视竞技场】游走型冲锋状态复位（每场入场必经，兼顾回池复用残留）
        _arenaChargePhase = 0;
        _arenaChargeCd = GridArena.BossChargeInterval * 0.7f;   // 首冲别太急，先打一轮
        _arenaChargeDown = true;
        facingDir = faceDir > 0 ? 1 : -1;
        ApplyFacing(facingDir);
        if (rb != null) rb.velocity = Vector2.zero;
    }

    UnitBase _forcedTarget;

    /// <summary>?????????????????????/summary>
    public void SetForcedTarget(UnitBase t) => _forcedTarget = t;

    protected override void AIUpdate()
    {
        // 【2026-12-30 俯视待命】怪已站在场上，玩家走近前原地待命：不冲锋、不追人、不出手
        if (GridArena.Active && GridArena.ContactPending)
        {
            target = null;
            if (rb != null) rb.velocity = Vector2.zero;
            if (unitAnim != null) unitAnim.SetMove(false, facingDir);
            return;
        }
        // 【2026-12-03 俯视竞技场】冲锋型怪：来回冲锋（主人 2026-12-04 拍板「有两种形态的BOSS，
        // 精英也是这种」——冲锋/施法是怪种类自带属性，Boss 与精英都有冲锋型种类）。
        // 冲锋帧接管 AI（不索敌不放技能），撞到人按普攻管线结算一次；冲完歇脚交还自动战斗。
        // （施法型「站桩」闸门在 RunForcedCombat 追击分支与无目标分支——Monster 没调 base.AIUpdate，
        //   在顶上清速度会被下方追击写入覆盖，必须挡在追击写入之前。）
        if (GridArena.Active && !arenaIsCaster && (_isBossUnit || _eliteWave) && !_knockbackBusy
            && !_isEnteringMap
            && !_skillTelegraphing && !_bossCharging && !_leaping && !_teleporting && !_bossPhaseShiftBusy)
        {
            if (StepArenaCharge())
                return;
        }
        // 【2026-11-20 主人拍板】词条怪吐槽等进屏再说：刷出瞬间怪还在屏外，立刻说会「说完半天没看见怪」。
        // 每帧检测：已武装且身体进入可视区（pad=0，贴边即算）→ 说一次并卸下武装，之后不再触发。
        if (_affixBanterArmed)
        {
            BattleManager.GetBattleVisibleX(out float affixVMin, out float affixVMax, 0f);
            float ax = MoveRoot != null ? MoveRoot.position.x : transform.position.x;
            if (ax <= affixVMax && ax >= affixVMin)
            {
                _affixBanterArmed = false;
                MonsterAffixBanter.OnAffixMonsterEnterScreen(this);
            }
        }

        // 【2026-10-20 主人拍板】瞬移遁走冷却倒计时：放最开头，入场/冻场/演出各分支都照常流动
        if (_blinkCd > 0f)
            _blinkCd = Mathf.Max(0f, _blinkCd - Time.deltaTime);

        // 【2026-10-20 主人拍板】远程精英/Boss 双弹幕技（扇形/追踪）冷却倒计时：与瞬移同口径
        if (_fanVolleyCd > 0f)
            _fanVolleyCd = Mathf.Max(0f, _fanVolleyCd - Time.deltaTime);
        if (_homingBarrageCd > 0f)
            _homingBarrageCd = Mathf.Max(0f, _homingBarrageCd - Time.deltaTime);

        // 入场：默认剧情冻结时暂停；仅 AllowMonsterMapEnter 窗口可继续走进
        var bmEnter = BattleManager.Instance;
        bool preFightPause = bmEnter != null && bmEnter.AllowMonsterMapEnter && !bmEnter.UnitsCanAct;
        if (_isEnteringMap)
        {
            bool canEnter = bmEnter == null
                || bmEnter.UnitsCanAct
                || bmEnter.AllowMonsterMapEnter;
            if (!canEnter)
            {
                if (rb != null) rb.velocity = Vector2.zero;
                if (unitAnim != null) unitAnim.SetMove(false, facingDir);
                ApplyLaneY(Time.deltaTime);
                return;
            }

            bool arenaEnter = GridArena.Active;
            float dx = arenaEnter ? (_enterTargetPos.y - MoveRoot.position.y) : (_enterTargetPos.x - MoveRoot.position.x);
            // 进场途中若已贴近英雄，提前结束进场并开打，避免穿身跑到对面
            // 2026-09-28：距离改二维（X+Y），别在别的车道就提前停步「站原地开打」
            if (Hero.Instance != null && !Hero.Instance.isDead
                && bmEnter != null && bmEnter.UnitsCanAct && !bmEnter.AllowMonsterMapEnter)
            {
                float distHero = GetCombatDist(this, Hero.Instance);
                if (distHero <= GetEffectiveAttackRange() + 0.4f)
                {
                    _isEnteringMap = false;
                    _enterAtPauseStop = false;
                    SyncLaneYFromWorld();
                    target = Hero.Instance;
                    FaceToward(Hero.Instance);
                }
            }
            if (_isEnteringMap && Mathf.Abs(dx) <= 0.08f)
            {
                Vector3 arrivePos = arenaEnter
                    ? new Vector3(MoveRoot.position.x, _enterTargetPos.y, MoveRoot.position.z)
                    : new Vector3(_enterTargetPos.x, FootY, MoveRoot.position.z);
                GameConfig.SetWorldPosition(MoveRoot, arrivePos);
                _isEnteringMap = false;
                _enterAtPauseStop = false;
                SyncLaneYFromWorld();
                UnitBase enterFoe = FindNearestEnemyOnField();
                if (enterFoe == null && Hero.Instance != null && !Hero.Instance.isDead)
                    enterFoe = Hero.Instance;
                if (enterFoe != null)
                {
                    target = enterFoe;
                    FaceToward(enterFoe);
                }
                // 进场结束若仍在剧情窗：站住等「！」再开打
                if (bmEnter != null && (!bmEnter.UnitsCanAct || bmEnter.AllowMonsterMapEnter))
                {
                    if (rb != null) rb.velocity = Vector2.zero;
                    if (unitAnim != null) unitAnim.SetMove(false, facingDir);
                    ApplyLaneY(Time.deltaTime);
                    return;
                }
            }
            else if (_isEnteringMap)
            {
                float curF = arenaEnter ? MoveRoot.position.y : MoveRoot.position.x;
                float tgtF = arenaEnter ? _enterTargetPos.y : _enterTargetPos.x;
                int enterFace = tgtF >= curF ? 1 : -1;
                facingDir = enterFace;
                ApplyFacing(facingDir);
                // 剧情前置暂停：只走到屏幕边缘即停，不深入；等「！」后 _isEnteringMap 仍未结束，继续推进到交战点
                float effTargetX = tgtF;
                if (preFightPause && !arenaEnter)
                {
                    BattleManager.GetBattleVisibleX(out float vMin, out float vMax);
                    effTargetX = enterFace > 0 ? vMin + GameConfig.MONSTER_PAUSE_STOP_MARGIN
                                              : vMax - GameConfig.MONSTER_PAUSE_STOP_MARGIN;
                }
                float step = _enterSpeed * Time.deltaTime;
                float nx = Mathf.MoveTowards(curF, effTargetX, step);
                Vector3 stepPos = arenaEnter
                    ? new Vector3(MoveRoot.position.x, nx, MoveRoot.position.z)
                    : new Vector3(nx, FootY, MoveRoot.position.z);
                GameConfig.SetWorldPosition(MoveRoot, stepPos);
                bool stillWalking = Mathf.Abs(effTargetX - nx) > 0.02f;
                // 剧情暂停窗内走到屏幕边缘即算「入场完毕」，供引导立即接管（否则要等到超时）
                _enterAtPauseStop = preFightPause && !stillWalking;
                if (unitAnim != null) unitAnim.SetMove(stillWalking, facingDir);
                ApplyLaneY(Time.deltaTime);
                return;
            }
        }

        // 剧情前置暂停：所有怪（含强制目标）原地等待玩家「！」，杜绝某怪绕过暂停直接冲向英雄
        if (preFightPause)
        {
            if (rb != null) rb.velocity = Vector2.zero;
            if (unitAnim != null) unitAnim.SetMove(false, facingDir);
            ApplyLaneY(Time.deltaTime);
            return;
        }

        // 【2026-10-14 主人拍板】Boss 多段切换索敌策略：定时轮换（Distance→SquishyJob→LowHp）。
        // 换完不在这里直接选人——下一帧 FindNearestEnemyOnField 按新策略重选，
        // 目标真的变了由下面「换目标弹锁」检测统一提示。入场/剧情暂停/技能预警期间不计时。
        if (_isBossUnit)
        {
            _bossTargetShiftCd -= Time.deltaTime;
            if (_bossTargetShiftCd <= 0f)
            {
                _bossTargetShiftCd = GameConfig.BOSS_TARGET_SHIFT_INTERVAL;
                _targetingPolicy = NextBossPolicy(_targetingPolicy);
            }
        }

        // 【2026-11-18 看门狗】演出标志超时自愈：协程被强停（切场景/SetActive(false)/StopAllCoroutines）时 finally 不执行，
        // 标志残留 true 会让下面这道闸门永久 SetMove(false)+return（石灵红圈完发呆 / Boss 不动）。
        // 沿用 CareerSkillExecutor._chargeBusyUntil、UnitBase._pushHoldUntil 的过期自愈范式，不靠 finally。
        if (_skillBusySince > 0f
            && Time.time - _skillBusySince > SKILL_BUSY_WATCHDOG_SEC)
        {
            Debug.LogWarning($"[Monster.Skills] {gameObject.name} 演出标志超时自愈（协程疑似被强停）：telegraph={_skillTelegraphing} leap={_leaping} blink={_teleporting} phase2={_bossPhaseShiftBusy} charge={_bossCharging}");
            _skillTelegraphing = false;
            _leaping = false;
            _teleporting = false;
            _bossPhaseShiftBusy = false;
            _bossCharging = false;   // 【2026-11-28】冲撞协程被强停时一并自愈，防永久站桩
            _skillBusySince = 0f;
            ClearHpChargeTelegraph();   // 收掉可能残留的攒槽预铺圈 / 冲撞长条
        }
        if (_skillTelegraphing || _bossPhaseShiftBusy || _leaping || _teleporting || _bossCharging)
        {
            if (rb != null) rb.velocity = Vector2.zero;
            if (unitAnim != null) unitAnim.SetMove(false, facingDir);
            // 【2026-10-17】精英蓄力跳滞空期间不走归道：ApplyLaneY 每帧把 Y 拉回 FootY，跳不起来。
            // 【2026-10-20】瞬移遁走演出期间同样跳过归道（Y 保持 FootY 原样，不被拉扯）。
            if (!_leaping && !_teleporting)
                ApplyLaneY(Time.deltaTime);
            return;
        }

        if (_forcedTarget != null)
        {
            if (_forcedTarget.isDead)
                _forcedTarget = null;
            else
            {
                target = _forcedTarget;
                if (TryHoldDuringAttack())
                    return;
                RunForcedCombat();
                return;
            }
        }

        // 攻击中不换目标、不滑步
        if (TryHoldDuringAttack())
            return;

        // 场上最近友军（交战寻敌）
        target = FindNearestEnemyOnField();
        if (target != null && target.isAlly == isAlly)
            target = null;
        if (target == null)
        {
            // 【2026-12-03 俯视竞技场】施法型怪：无目标也站桩，不推进（技能冷却照走）。
            if (GridArena.Active && arenaIsCaster && (_isBossUnit || _eliteWave))
            {
                if (rb != null) rb.velocity = Vector2.zero;
                if (unitAnim != null) unitAnim.SetMove(false, facingDir);
                ApplyLaneY(Time.deltaTime);
                return;
            }
            AdvanceTowardEnemies();
            return;
        }

        // 【2026-10-14 主人拍板】Boss 换目标提示：目标变更（策略轮换 / 原目标死亡）→ 头顶弹「锁」
        if (_isBossUnit && target != _lastBossMarkTarget)
        {
            _lastBossMarkTarget = target;
            BossTargetMark.Show(target, this);
        }

        RunForcedCombat();
    }

    // —— 【2026-12-03 俯视竞技场】游走型 Boss 来回冲锋（主人拍板两种 Boss 形式之二）——
    int _arenaChargePhase;          // 0=待命 1=冲锋中
    float _arenaChargeTimer;        // 冲锋计时（超时兜底）
    float _arenaChargeCd;           // 起冲冷却
    bool _arenaChargeDown = true;   // 来回交替：这趟往玩家线冲、下趟往 Boss 线回
    Vector2 _arenaChargeTarget;
    List<UnitBase> _arenaChargeHits;

    /// <summary>冲锋帧接管：true=本帧已接管（跳过索敌/技能/归道），false=交还常规 AI。</summary>
    bool StepArenaCharge()
    {
        var bm = BattleManager.Instance;
        if (bm == null || !bm.UnitsCanAct) return false;   // 开战前/演出冻结不冲

        if (_arenaChargePhase == 1)
        {
            _arenaChargeTimer += Time.deltaTime;
            Vector2 pos = rb != null ? rb.position : (Vector2)transform.position;
            Vector2 to = _arenaChargeTarget - pos;
            if (to.magnitude <= 0.55f || _arenaChargeTimer > GridArena.BossChargeMaxTime)
            {
                EndArenaCharge();
                return false;   // 冲完歇脚，交还自动战斗（正常索敌攻击）
            }
            if (rb != null) rb.velocity = to.normalized * GridArena.BossChargeSpeed;
            if (unitAnim != null) unitAnim.SetMove(true, facingDir);
            ArenaChargeContactHits();
            return true;
        }

        // 待命：攻击锁定中不起冲（冲出去会打断出手演出）
        if (unitAnim != null && unitAnim.InAttackLock) return false;
        _arenaChargeCd -= Time.deltaTime;
        if (_arenaChargeCd > 0f) return false;

        // 起冲：横向随机换一条走廊，纵向来回交替（主人：来回冲锋）
        float laneSpan = Mathf.Max(0.5f, GridArena.LaneHalf - 0.8f);
        float targetY = _arenaChargeDown
            ? GridArena.MinForward - 0.6f      // 冲过玩家线一点，把队伍扫一遍
            : GridArena.MaxForward - 1.0f;     // 冲回 Boss 线前收住
        _arenaChargeTarget = new Vector2(GridArena.CenterX + Random.Range(-laneSpan, laneSpan), targetY);
        _arenaChargePhase = 1;
        _arenaChargeTimer = 0f;
        _arenaChargeDown = !_arenaChargeDown;
        if (_arenaChargeHits != null) _arenaChargeHits.Clear();
        return true;
    }

    void EndArenaCharge()
    {
        _arenaChargePhase = 0;
        _arenaChargeCd = GridArena.BossChargeInterval;
        if (rb != null) rb.velocity = Vector2.zero;
        if (unitAnim != null) unitAnim.SetMove(false, facingDir);
    }

    /// <summary>冲锋途中撞到人：按普攻伤害管线结算（Boss 攻击自带击退，冲锋把人撞飞）。
    /// 一趟冲锋每人只结算一次；伤害=Boss 攻击力走 TakeDamage（防御/闪避/飘字全同普攻）。</summary>
    void ArenaChargeContactHits()
    {
        var bm = BattleManager.Instance;
        if (bm == null || bm.allyUnits == null) return;
        float dmg = attr != null ? attr.GetAttr(AttrType.Attack) : 0f;
        if (dmg <= 0f) return;
        Vector2 pos = rb != null ? rb.position : (Vector2)transform.position;
        float hitR = GridArena.BossChargeHitRadius;
        for (int i = 0; i < bm.allyUnits.Count; i++)
        {
            var u = bm.allyUnits[i];
            if (u == null || u.isDead) continue;
            if (_arenaChargeHits == null) _arenaChargeHits = new List<UnitBase>();
            if (_arenaChargeHits.Contains(u)) continue;   // 一趟冲锋每人只结算一次
            if ((u.transform.position - (Vector3)pos).sqrMagnitude > hitR * hitR) continue;
            _arenaChargeHits.Add(u);
            u.TakeDamage(dmg, false, false, true, 0, this);
        }
    }

    /// <summary>场上最近友军（交战寻敌）。距离用二维（X+Y），与 UnitBase 索敌同尺（2026-09-28）。
    /// 【2026-10-14 主人拍板】改为按本单位策略选目标（近战距离/远程脆皮/部分怪挑血少的）；
    /// Distance 策略与旧「取最近」逐字节等价（同过滤、同 GetCombatDist）。</summary>
    public override UnitBase FindNearestEnemyOnField()
    {
        if (BattleManager.Instance == null) return null;
        var allies = BattleManager.Instance.allyUnits;
        if (allies == null) return null;
        return MonsterTargeting.Pick(this, allies);
    }

    protected override bool UsesMeleeBasicAttack()
    {
        return !MonsterAttackStyleTable.IsRanged(_attackStyle);
    }

    /// <summary>Boss 策略轮换顺序：按距离 → 打脆皮 → 收割残血 → 回到按距离，循环可被玩家学习。</summary>
    MonsterTargetingPolicy NextBossPolicy(MonsterTargetingPolicy cur)
    {
        switch (cur)
        {
            case MonsterTargetingPolicy.SquishyJob: return MonsterTargetingPolicy.LowHp;
            case MonsterTargetingPolicy.LowHp: return MonsterTargetingPolicy.Distance;
            default: return MonsterTargetingPolicy.SquishyJob;
        }
    }

    /// <summary>攻击风格是否为远程（弓/法球）。教程关按「近战厚 / 远程脆」分档配血用。</summary>
    public bool IsRangedStyle => MonsterAttackStyleTable.IsRanged(_attackStyle);

    void RunForcedCombat()
    {
        if (_isEnteringMap) return;
        if (_skillTelegraphing)
        {
            if (rb != null) rb.velocity = Vector2.zero;
            if (unitAnim != null) unitAnim.SetMove(false, facingDir);
            ApplyLaneY(Time.deltaTime);
            return;
        }
        if (BattleManager.Instance != null
            && (!BattleManager.Instance.UnitsCanAct || BattleManager.Instance.AllowMonsterMapEnter))
        {
            if (rb != null) rb.velocity = Vector2.zero;
            if (unitAnim != null) unitAnim.SetMove(false, facingDir);
            ApplyLaneY(Time.deltaTime);
            return;
        }
        if (target == null || target.isDead)
        {
            ApplyLaneY(Time.deltaTime);
            return;
        }

        // 【2026-11-06 二修】击退推进窗口内：AI 一律不写速度（追击/停步都会覆盖击退速度），
        // 动画按移动播（被打得踉跄后退的观感），窗口结束由下方逻辑自然接管走回继续打。
        if (_knockbackBusy)
        {
            if (unitAnim != null) unitAnim.SetMove(true, facingDir);
            ApplyLaneY(Time.deltaTime);
            return;
        }

        if (TryHoldDuringAttack())
            return;

        // 【2026-10-20 主人拍板】远程专属反应技「瞬移遁走」：被玩家/佣兵贴脸时压扁消失、
        // 远处复原（仅远程精英/Boss 携带，冷却控频；近战怪与远程小怪均无此技）。判定与演出在 Monster.Skills.cs。
        if (TryBlinkAwayIfCrowded())
            return;

        // 【2026-10-20 主人拍板】远程精英/Boss 双弹幕技：扇形弹幕 / 追踪弹幕（各 20s 冷却，进射程才放）
        if (TryCastRangedVolleySkill(target))
            return;

        float distance = Mathf.Abs(GetCombatX(this) - GetCombatX(target));
        float attackRange = GetEffectiveAttackRange();
        bool melee = UsesMeleeBasicAttack();
        // 【2026-10-16 主人拍板】停走只认一条线：够得着（IsInBasicAttackRange = range+0.12）才站定，
        // 够不着就一直走进去打 —— 任何情况都不允许「停下来却出不了手」的站桩死区。
        // 旧版远程把站定线画在 range+0.4、出手线却只有 range+0.12（UnitBase.Attack 的进距闸），
        // 从远处走来的怪停在 2.7 永远够不着 2.42，只能干站着（引导大波最后两只远程即此）。
        // 代价：玩家微移时远程会跟着小幅挪步 —— 主人拍板「会去找着打」优先于「防滑步」。
        bool inHoldRange = IsInBasicAttackRange(target);
        var affix = MonsterAffix.Get(this);

        // 【2026-11-12 主人拍板】迅捷表定词缀怪：打一下拉开距离，再走回来打（打带跑）。
        // 保持面向目标倒退，不转身；窗口结束由下方常规追击自然接管，不新增一套位移系统。
        if (affix != null && affix.IsKiting)
        {
            float away = GetCombatX(target) >= GetCombatX(this) ? -1f : 1f;
            float kiteSpd = attr.GetAttr(AttrType.MoveSpeed) * 1.5f;
            if (rb != null) rb.velocity = GridArena.Vel(away * kiteSpd, rb.velocity);
            if (unitAnim != null) unitAnim.SetMove(true, facingDir);
            ApplyLaneY(Time.deltaTime);
            return;
        }

        if (melee)
        {
            // 【2026-10-14 修复】上面的怪不下来找玩家：未贴脸时恢复并道——追击阶段一边沿 X 追
            // 一边沉到目标车道，并到同排后站桩开打。敌方仍受 MONSTER_LANE_CHASE_MAX 上限约束。
            // 2026-10-11 拍板的「站定后继续下沉/上浮」不会复发：inHoldRange（已能开打）时跳过并道，
            // 站桩期间 Y 一动不动。
            FaceToward(target);
            // 【2026-12-03 俯视竞技场】施法型怪站桩：也不并道追人。
            if (!inHoldRange
                && !(GridArena.Active && arenaIsCaster && (_isBossUnit || _eliteWave)))
                AdjustLaneTowardTarget(target, Time.deltaTime);
        }

        bool isMoving = false;
        if (inHoldRange)
        {
            if (rb != null) rb.velocity = Vector2.zero;
            if (!melee)
                FaceToward(target);
            if (attackCd <= 0 && (unitAnim == null || !unitAnim.InAttackLock))
            {
                Attack(target);
                attackCd = GetAttackCooldown();
                if (affix != null) affix.NotifyAttackForKite();
            }
        }
        else if (melee && distance <= attackRange)
        {
            if (rb != null) rb.velocity = Vector2.zero;
            isMoving = true;
        }
        else
        {
            FaceToward(target);
            // 【2026-12-03 俯视竞技场】施法型怪（主人 2026-12-04 拍板两种形态种类之一）：站桩以技能为主，
            // 够不着就原地待机等目标进射程；瞬移/弹幕技上方已照常判定，进射程照常出手。
            if (GridArena.Active && arenaIsCaster && (_isBossUnit || _eliteWave))
            {
                if (rb != null) rb.velocity = Vector2.zero;
                if (unitAnim != null) unitAnim.SetMove(false, facingDir);
                ApplyLaneY(Time.deltaTime);
                return;
            }
            float spd = attr.GetAttr(AttrType.MoveSpeed);
            if (rb != null) rb.velocity = GridArena.Vel(facingDir * spd, rb.velocity);
            isMoving = true;
        }

        if (unitAnim != null) unitAnim.SetMove(isMoving, facingDir);
        ApplyLaneY(Time.deltaTime);
    }

    void AdvanceTowardEnemies()
    {
        if (BattleManager.Instance != null
            && (!BattleManager.Instance.UnitsCanAct || BattleManager.Instance.AllowMonsterMapEnter))
        {
            if (rb != null) rb.velocity = Vector2.zero;
            if (unitAnim != null) unitAnim.SetMove(false, facingDir);
            ApplyLaneY(Time.deltaTime);
            return;
        }

        UnitBase foe = FindNearestEnemyOnField();
        if (foe == null && Hero.Instance != null && !Hero.Instance.isDead)
            foe = Hero.Instance;

        if (foe == null)
        {
            // 无目标：停步，勿写死往左冲
            if (rb != null && !_knockbackBusy) rb.velocity = Vector2.zero;   // 击退推进中不清速度
            if (unitAnim != null) unitAnim.SetMove(false, facingDir);
            ApplyLaneY(Time.deltaTime);
            return;
        }

        // 【2026-11-06 二修】击退推进窗口内不写速度，逻辑=可视（与 RunForcedCombat 同口径）
        if (_knockbackBusy)
        {
            if (unitAnim != null) unitAnim.SetMove(true, facingDir);
            ApplyLaneY(Time.deltaTime);
            return;
        }

        target = foe;
        float dist = Mathf.Abs(GetCombatX(foe) - GetCombatX(this));
        float attackRange = GetEffectiveAttackRange();
        // 与 RunForcedCombat 一致：远程用离开迟滞，避免边界抖步
        float hold = UsesMeleeBasicAttack() ? attackRange : attackRange + 0.4f;
        if (dist <= hold)
        {
            RunForcedCombat();
            return;
        }

        float dir = GetCombatX(foe) > GetCombatX(this) ? 1f : -1f;
        facingDir = (int)dir;
        ApplyFacing(facingDir);

        float spd = attr.GetAttr(AttrType.MoveSpeed);
        if (rb != null) rb.velocity = GridArena.Vel(dir * spd, rb.velocity);
        if (unitAnim != null) unitAnim.SetMove(true, facingDir);
        ApplyLaneY(Time.deltaTime);
    }
}
