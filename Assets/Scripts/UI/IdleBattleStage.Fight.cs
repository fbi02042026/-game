using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// IdleBattleStage 的演出侧（partial，2026-12-11 v5）。
///
/// 🔴 节奏 = 真战斗那套：行进 → 怪从右侧屏外一步步走进来 → 双方站定对打 → 打完继续行进。
///   ① 怪从「整只都在屏外」的 rel 出生（主文件按身宽算），按固定步速走进站位；不再是 0.9 秒插值 4.5 格 = 瞬移。
///   ② 我方不再站死一排：各自挑一只射程内的怪，走到它身前（近战贴脸 / 远程后排）再出手 —— 主人「没有根据怪自己走动」。
///   ③ 出手并行：每人自己的 CD 与起手相位，各打各的目标 —— 主人「还是一起攻击，没有各自打各自的」。
///   ④ 怪死亡播 ani/dead 真动画（主人做的倒地），按片段真实时长等待，并沿前进轴被击退一小段。
///   ⑤ 硬门槛：怪没走进屏幕 / 没进射程，绝不出手 —— 主人「没看见怪就开始攻击」。
///
/// 🔴 坐标模型（单一真源）：所有单位只维护「相对镜头的 x」(rel)，localX = rel + _advance 每帧由 TickAdvance 写。
///   _advance 只在 _marching 时增长 → 停下打的时候，相机/地面/全部单位一起静止。
///   🔴 禁止：任何协程直接写单位 localX；任何一套 Lerp 每帧覆盖站位。
/// </summary>
public partial class IdleBattleStage
{
    // ===== 推进（世界单位/秒）=====
    const float MarchSpeed = 1.15f;
    /// <summary>我方走向目标的速度：略快于行军，肉眼能看出「追上去」。</summary>
    const float AllyWalkSpeed = 1.30f;
    /// <summary>怪进场相对镜头的步速（再叠我方 1.15 行军 = 迎面 ≈3.25，一屏约 1.9 秒，看得清是在走）。</summary>
    const float MonsterWalkSpeed = 2.10f;

    // ===== 我方站位（相对镜头 x；行军站位 = _allyHome，交战站位由目标现算）=====
    const float MeleeFrontX = -0.95f;        // 近战第一排
    const float RangedBackX = -1.85f;        // 远程第一排（法师/弓手站后排）
    const float MeleeRowStep = 0.40f;
    const float RangedRowStep = 0.42f;
    const float MeleeStandGap = 0.95f;       // 交战时近战站到目标左侧 0.95
    const float RangedStandGap = 1.90f;      // 远程站到目标左侧 1.90

    // ===== 攻击距离（「看见才打」的硬门槛）=====
    const float MeleeReach = 1.45f;
    const float RangedReach = 3.30f;
    /// <summary>索敌宽限：只锁「已进屏且不超 1.55×射程」的怪，防止隔半屏锁人。</summary>
    const float EngageLookMul = 1.55f;
    /// <summary>怪的反击距离：够不着的我方不打（与「看见才打」同口径）。</summary>
    const float MonsterHitReach = 1.95f;

    // ===== 怪到位后的相对站位（必须在我方右侧，且近战够得着）=====
    const float MonsterStandRelBase = -0.15f;   // 第一只怪停在近战身前 ~0.8
    const float MonsterStandRelStep = 0.95f;    // 后续依次往右排（真战斗怪间距 0.90，取 0.95 防重叠）

    // ===== 死亡 =====
    const float DeathKnockbackDist = 0.35f;     // 致死击退位移（沿前进轴向后 = rel 增大）
    const float DeathKnockbackSeconds = 0.18f;
    const float DeathFallbackSeconds = 0.8f;    // 取不到 dead 片段时长时的兜底等待

    // ===== 步态（行军 / 追目标时才生效；相位每人不同）=====
    const float GaitXAmp = 0.045f;
    const float GaitYAmp = 0.05f;

    // ===== 投射物 =====
    const string BowFlyPath = "VFX/Shared/Ally/Bow/vfx_ally_bow_fly";
    const string OrbFlyPath = "VFX/Shared/Ally/Orb/vfx_ally_orb_fly";
    const float BowFlySeconds = 0.20f;
    const float OrbFlySeconds = 0.26f;

    /// <summary>我方每个单位的演出档位（与 _allyAnims 同序）。</summary>
    struct AllyRole
    {
        public AttackVfxKit kit;
        public float standGap;
        public bool ranged;
        public float interval;   // 出手间隔（演出用，不读数值真源）
        public float phase;      // 起手相位（错峰，避免全员同一帧挥刀）
    }

    readonly List<AllyRole> _allyRoles = new List<AllyRole>();

    // 唯一推进真源
    float _advance;
    bool _camInited;
    bool _marching;

    /// <summary>行军站位（相对镜头）。</summary>
    readonly List<Vector3> _allyHome = new List<Vector3>();
    /// <summary>当前实际站位（相对镜头）：交战时朝目标走，位置写回这里。</summary>
    readonly List<Vector3> _allyBase = new List<Vector3>();
    readonly List<float> _gaitPhase = new List<float>();
    bool _partyLaidOut;

    /// <summary>每人当前锁定的怪（与 _allyAnims 同序；null = 没有可打的）。</summary>
    readonly List<UnitAnimation> _allyTargets = new List<UnitAnimation>();
    /// <summary>每人的出手 CD（秒）。</summary>
    readonly List<float> _allyCd = new List<float>();

    // 每只怪：相对镜头 x / 到位点 / 累计受击 / 反击 CD / 死亡记账（以 UnitAnimation 为键，销毁自动失效）
    readonly Dictionary<UnitAnimation, float> _monsterRel = new Dictionary<UnitAnimation, float>();
    readonly Dictionary<UnitAnimation, float> _monsterStandRel = new Dictionary<UnitAnimation, float>();
    readonly Dictionary<UnitAnimation, int> _monsterHp = new Dictionary<UnitAnimation, int>();
    readonly Dictionary<UnitAnimation, float> _monsterCd = new Dictionary<UnitAnimation, float>();
    readonly Dictionary<UnitAnimation, float> _dyingAt = new Dictionary<UnitAnimation, float>();
    readonly Dictionary<UnitAnimation, float> _dyingDur = new Dictionary<UnitAnimation, float>();
    readonly Dictionary<UnitAnimation, float> _dyingRel = new Dictionary<UnitAnimation, float>();

    readonly Dictionary<string, GameObject> _projCache = new Dictionary<string, GameObject>();

    bool _partyMoving;

    // ======================================================================
    // 推进：每帧由主文件 Update 调用（唯一的 localX 写入点）
    // ======================================================================
    void TickAdvance(float dt)
    {
        if (_cam == null) return;

        // 只有行军阶段才前进：站定对打时相机/地面/单位一起静止
        if (_marching) _advance += MarchSpeed * dt;

        var cp = _cam.transform.position;
        cp.x = IsolateX + _advance;
        _cam.transform.position = cp;

        if (!_camInited)
        {
            _camInited = true;
            if (_scenery != null) _scenery.Rebase(_advance);
        }
        if (_scenery != null) _scenery.Drive(_advance);

        LayoutPartyOnce();

        for (int i = 0; i < _allyAnims.Count; i++) ApplyAllyPos(i, dt);
        ApplyMonsterPos();
    }

    /// <summary>我方行军站位一次性定好（按职业分前后排），之后交战时由目标现算，绝无第二套写入。</summary>
    void LayoutPartyOnce()
    {
        if (_partyLaidOut) return;
        if (_allyAnims.Count == 0) return;
        _partyLaidOut = true;

        _allyHome.Clear();
        _allyBase.Clear();
        _gaitPhase.Clear();

        float meleeX = MeleeFrontX;
        float rangedX = RangedBackX;

        for (int i = 0; i < _allyAnims.Count; i++)
        {
            bool ranged = i < _allyRoles.Count && _allyRoles[i].ranged;
            float x;
            if (ranged) { x = rangedX; rangedX -= RangedRowStep; }
            else { x = meleeX; meleeX -= MeleeRowStep; }

            float y = GroundY + AllyLane[Mathf.Min(i, AllyLane.Length - 1)];
            var home = new Vector3(x, y, 0f);
            _allyHome.Add(home);
            _allyBase.Add(home);
            _gaitPhase.Add(0.37f * i);
        }
    }

    /// <summary>
    /// 我方每帧位置：交战 → 朝自己目标的身前走（到位即停，不抖）；行军 → 缓归队形。
    /// 移动/站立动画由这里按人单独切（不再整队统一）。
    /// </summary>
    void ApplyAllyPos(int i, float dt)
    {
        if (i >= _allyAnims.Count || i >= _allyBase.Count) return;
        var a = _allyAnims[i];
        if (a == null) return;

        Vector3 b = _allyBase[i];
        bool chasing = false;

        if (_marching)
        {
            // 战后慢慢归回队形（不瞬移、不换道；偏差很小时不动）
            var home = _allyHome[i];
            if ((b - home).sqrMagnitude > 0.01f)
                b = Vector3.MoveTowards(b, home, AllyWalkSpeed * 0.6f * dt);
        }
        else
        {
            var tgt = AllyTargetOf(i);
            if (tgt != null && !tgt.IsDead && !_dyingAt.ContainsKey(tgt))
            {
                Vector3 want = DesiredAllyRel(i, tgt);
                chasing = (b - want).sqrMagnitude > 0.0036f;   // >6cm 才算在走（防抖）
                if (chasing) b = Vector3.MoveTowards(b, want, AllyWalkSpeed * dt);
                else b = want;                                  // 到位吸附，站定输出
            }
        }
        _allyBase[i] = b;

        float gx = 0f, gy = 0f;
        bool walking = _marching || chasing;
        if (walking)
        {
            _gaitPhase[i] += dt * (1.7f + 0.21f * (i % 3));
            gx = Mathf.Sin(_gaitPhase[i]) * GaitXAmp;
            gy = Mathf.Abs(Mathf.Cos(_gaitPhase[i])) * GaitYAmp;
        }
        a.transform.localPosition = new Vector3(b.x + _advance + gx, b.y + gy, b.z);
        // SetMove 内部只在 stateChanged 时切 run/idle，每帧调安全；按人切，谁走谁跑
        a.SetMove(walking, 1);
    }

    void ApplyMonsterPos()
    {
        for (int i = 0; i < _monsterAnims.Count; i++)
        {
            var m = _monsterAnims[i];
            if (m == null) continue;

            float rel;
            if (!_monsterRel.TryGetValue(m, out rel))
            {
                rel = MonsterSpawnX + i * MonsterEnterGap;   // 兜底：主文件没写出生 rel 时才用
                _monsterRel[m] = rel;
            }

            // 致死击退：死亡后 0.18 秒内沿前进轴往后推一小段（rel 变大 = 远离我方）
            float dyingAt;
            if (_dyingAt.TryGetValue(m, out dyingAt))
            {
                float baseRel;
                if (_dyingRel.TryGetValue(m, out baseRel))
                {
                    float k = Mathf.Clamp01((Time.time - dyingAt) / DeathKnockbackSeconds);
                    rel = baseRel + DeathKnockbackDist * k;
                }
            }

            var p = m.transform.localPosition;
            p.x = rel + _advance;
            m.transform.localPosition = p;
        }
    }

    // ======================================================================
    // 演出主循环：行进 → 怪自己走进位 → 站定对打 → 继续行进
    // ======================================================================
    IEnumerator CoBattleShow()
    {
        yield return null;

        if (!_diagStarted)
        {
            _diagStarted = true;
            StartCoroutine(DiagnoseRtContent());
        }

        _marching = true;

        while (true)
        {
            if (!isActiveAndEnabled) yield break;

            CleanupMonsters();

            if (_monsterAnims.Count == 0)
            {
                // 空档：队伍继续走，地上照滚
                _marching = true;
                yield return new WaitForSeconds(WaveGapSeconds);
                ResetMonsterTrackers();   // 🔴 必须先清记账再刷怪：出生 rel 是刷怪时写进来的
                SpawnMonsters();
                continue;
            }

            // 1) 行进 + 怪从右侧屏外一步步走进位（这一段双方都在走）
            yield return CoMonsterEnter();

            // 2) 站定对打：各自挑目标、各自走位、各自出手
            _marching = false;
            ResetAllyCombatState();
            yield return CoEngage();

            // 3) 清尸后继续行进（不回头）
            CleanupMonsters();
            SetMonstersMoving(true);
            _marching = true;
            yield return null;
        }
    }

    void ResetMonsterTrackers()
    {
        _monsterRel.Clear();
        _monsterStandRel.Clear();
        _monsterHp.Clear();
        _monsterCd.Clear();
        _dyingAt.Clear();
        _dyingDur.Clear();
        _dyingRel.Clear();
    }

    /// <summary>主文件刷怪时把出生 rel（按身宽推到屏外）交给演出侧。</summary>
    void SetMonsterEnterRel(UnitAnimation m, float rel)
    {
        if (m == null) return;
        _monsterRel[m] = rel;
    }

    /// <summary>
    /// 怪从右屏外自己走进站位：每只按固定步速朝自己的到位点走，到了就停自己的 run。
    /// 🔴 不整体 Lerp —— 旧版 0.9 秒插值 4.5 格（≈5 单位/秒）就是主人说的「突然出现」。
    /// </summary>
    IEnumerator CoMonsterEnter()
    {
        _marching = true;

        for (int i = 0; i < _monsterAnims.Count; i++)
        {
            var m = _monsterAnims[i];
            if (m == null) continue;
            _monsterStandRel[m] = MonsterStandRelBase + i * MonsterStandRelStep;
            if (!_monsterRel.ContainsKey(m))
                _monsterRel[m] = MonsterSpawnX + i * MonsterEnterGap;
            // 反击起手错峰：别三只怪同一帧一起打，也别开打瞬间立即反击
            if (!_monsterCd.ContainsKey(m))
                _monsterCd[m] = Random.Range(0.35f, 1.10f);
        }

        while (AnyMonsterStillEntering())
        {
            if (!isActiveAndEnabled) yield break;
            float step = MonsterWalkSpeed * Time.deltaTime;
            for (int i = 0; i < _monsterAnims.Count; i++)
            {
                var m = _monsterAnims[i];
                if (m == null || m.IsDead) continue;
                float to;
                if (!_monsterStandRel.TryGetValue(m, out to))
                    to = MonsterStandRelBase + i * MonsterStandRelStep;
                float rel;
                if (!_monsterRel.TryGetValue(m, out rel)) rel = to;
                bool walking = rel > to + 0.02f;
                if (walking) _monsterRel[m] = Mathf.Max(to, rel - step);
                m.SetMove(walking, -1);
            }
            yield return null;
        }
        SetMonstersMoving(false);
    }

    bool AnyMonsterStillEntering()
    {
        for (int i = 0; i < _monsterAnims.Count; i++)
        {
            var m = _monsterAnims[i];
            if (m == null || m.IsDead) continue;
            float rel;
            if (!_monsterRel.TryGetValue(m, out rel)) return true;
            float to;
            if (!_monsterStandRel.TryGetValue(m, out to))
                to = MonsterStandRelBase + i * MonsterStandRelStep;
            if (rel > to + 0.02f) return true;
        }
        return false;
    }

    // ======================================================================
    // 站定对打：目标分配 → 各人走位 → 各人按自己 CD 出手；怪也各自反击
    // ======================================================================
    IEnumerator CoEngage()
    {
        while (HasAliveMonster() && isActiveAndEnabled)
        {
            float dt = Time.deltaTime;
            AssignAllyTargets();
            TickAllyStrikes(dt);
            TickMonsterStrikes(dt);
            CleanupMonsters();   // 先死的怪按 dead 片段时长及时收尸，不等全波打完
            yield return null;
        }
    }

    void ResetAllyCombatState()
    {
        _allyTargets.Clear();
        _allyCd.Clear();
        for (int i = 0; i < _allyAnims.Count; i++)
        {
            _allyTargets.Add(null);
            _allyCd.Add(0.10f + 0.12f * i);   // 起手错峰：别四个人同一帧一起挥
        }
    }

    /// <summary>
    /// 每帧分配目标：只锁「已进屏」且「不超 1.55×射程」的活怪；
    /// 打分 = 距离 + 已被别人锁定的数量×5.5 → 自动散开，各打各的（不再全员围殴最近那只）。
    /// </summary>
    void AssignAllyTargets()
    {
        if (_allyTargets.Count != _allyAnims.Count) ResetAllyCombatState();

        int nm = _monsterAnims.Count;
        var assigned = new int[nm];

        for (int i = 0; i < _allyAnims.Count; i++)
        {
            var a = _allyAnims[i];
            if (a == null) { _allyTargets[i] = null; continue; }

            float reach = ReachOf(i) * EngageLookMul;
            float myRel = AllyRelOf(i);
            UnitAnimation best = null;
            float bestScore = float.MaxValue;
            int bestIdx = -1;

            for (int j = 0; j < nm; j++)
            {
                var m = _monsterAnims[j];
                if (m == null || m.IsDead) continue;
                if (_dyingAt.ContainsKey(m)) continue;
                float rel = RelOf(m);
                if (rel > StageHalfW - 0.15f) continue;          // 还没走进屏幕：不锁、不打
                float d = Mathf.Abs(rel - myRel);
                if (d > reach) continue;
                float score = d + 5.5f * assigned[j];
                if (score < bestScore) { bestScore = score; best = m; bestIdx = j; }
            }
            _allyTargets[i] = best;
            if (bestIdx >= 0) assigned[bestIdx]++;
        }
    }

    /// <summary>每人 CD 到点、目标确在射程内才出手；刀光/弹道按职业各自播，互不阻塞。</summary>
    void TickAllyStrikes(float dt)
    {
        for (int i = 0; i < _allyAnims.Count; i++)
        {
            var a = _allyAnims[i];
            if (a == null) continue;
            if (i >= _allyCd.Count) continue;   // 与 AssignAllyTargets 的同步兜底（正常不会发生）
            _allyCd[i] -= dt;

            var tgt = AllyTargetOf(i);
            if (tgt == null || tgt.IsDead) continue;
            if (_dyingAt.ContainsKey(tgt)) continue;

            float d = RelOf(tgt) - AllyRelOf(i);
            if (Mathf.Abs(d) > ReachOf(i)) continue;   // 没进射程不出手（「没看见怪就打」的硬门槛）
            if (a.InAttackLock) continue;
            if (_allyCd[i] > 0f) continue;

            var role = RoleOf(i);
            _allyCd[i] = Mathf.Max(0.35f, role.interval) * Random.Range(0.92f, 1.10f);
            a.PlayAttack(role.kit, false);

            int dir = d >= 0f ? 1 : -1;
            if (role.ranged)
            {
                float fly = role.kit == AttackVfxKit.Bow ? BowFlySeconds : OrbFlySeconds;
                FireProjectile(i, tgt, role.kit, fly);
            }
            else
            {
                SpawnStageSlash(true, SlashPosOf(tgt, dir), dir, 1f);
            }
            DamageMonster(tgt);
        }
    }

    /// <summary>怪各自反击：每只有自己的 CD，打离自己最近的我方（带随机，不要四刀全砍同一人）。</summary>
    void TickMonsterStrikes(float dt)
    {
        for (int i = 0; i < _monsterAnims.Count; i++)
        {
            var m = _monsterAnims[i];
            if (m == null || m.IsDead) continue;
            if (_dyingAt.ContainsKey(m)) continue;

            float cd;
            _monsterCd.TryGetValue(m, out cd);
            cd -= dt;
            _monsterCd[m] = cd;
            if (cd > 0f || m.InAttackLock) continue;

            float rel = RelOf(m);
            if (rel > StageHalfW - 0.15f) continue;   // 屏外不打

            var victim = PickAllyVictim(rel, MonsterHitReach);
            if (victim == null) continue;

            _monsterCd[m] = Random.Range(1.35f, 1.85f);
            m.PlayAttack();
            StartCoroutine(CoMonsterHit(victim));
        }
    }

    /// <summary>怪挑一个够得着的我方（超出 MonsterHitReach 的跳过，别隔空砍人）。</summary>
    UnitAnimation PickAllyVictim(float monsterRel, float maxDist)
    {
        UnitAnimation best = null;
        float bestD = float.MaxValue;
        for (int i = 0; i < _allyAnims.Count; i++)
        {
            var a = _allyAnims[i];
            if (a == null || a.IsDead) continue;
            float gap = Mathf.Abs(AllyRelOf(i) - monsterRel);
            if (gap > maxDist) continue;
            float d = gap + Random.value * 0.6f;
            if (d < bestD) { bestD = d; best = a; }
        }
        return best;
    }

    IEnumerator CoMonsterHit(UnitAnimation victim)
    {
        yield return new WaitForSeconds(0.10f);
        if (victim == null || victim.IsDead) yield break;
        victim.PlayDamaged();
        SpawnStageSlash(false, SlashPosOf(victim, -1), -1, 1f);
    }

    /// <summary>刀光落点：目标身前偏攻击方一侧一点，z 压在单位之上。</summary>
    Vector3 SlashPosOf(UnitAnimation tgt, int dir)
    {
        var p = tgt == null ? Vector3.zero : tgt.transform.localPosition;
        p.x -= 0.28f * dir;
        p.z = SlashZ;
        return p;
    }

    bool HasAliveMonster()
    {
        for (int i = 0; i < _monsterAnims.Count; i++)
        {
            var m = _monsterAnims[i];
            if (m == null || m.IsDead) continue;
            if (_dyingAt.ContainsKey(m)) continue;
            return true;
        }
        return false;
    }

    float RelOf(UnitAnimation m)
    {
        float rel;
        return (m != null && _monsterRel.TryGetValue(m, out rel)) ? rel : MonsterSpawnX;
    }

    float AllyRelOf(int i)
    {
        return (i >= 0 && i < _allyBase.Count) ? _allyBase[i].x : MeleeFrontX;
    }

    UnitAnimation AllyTargetOf(int i)
    {
        return (i >= 0 && i < _allyTargets.Count) ? _allyTargets[i] : null;
    }

    float ReachOf(int i)
    {
        return RoleOf(i).ranged ? RangedReach : MeleeReach;
    }

    /// <summary>交战站位：目标左侧 standGap；y 跟目标车道走一半 + 自己的错落。</summary>
    Vector3 DesiredAllyRel(int i, UnitAnimation tgt)
    {
        var role = RoleOf(i);
        float gap = role.ranged ? RangedStandGap : MeleeStandGap;
        float x = RelOf(tgt) - gap;
        float ty = tgt != null ? tgt.transform.localPosition.y : GroundY;
        float y = GroundY + (ty - GroundY) * 0.55f
                  + AllyLane[Mathf.Min(i, AllyLane.Length - 1)] * 0.55f;
        return new Vector3(x, y, 0f);
    }

    void DamageMonster(UnitAnimation m)
    {
        if (m == null || m.IsDead) return;
        if (_dyingAt.ContainsKey(m)) return;

        int hp;
        _monsterHp.TryGetValue(m, out hp);
        hp++;

        if (hp >= HitsPerMonster)
        {
            _monsterHp[m] = hp;
            _dyingAt[m] = Time.time;
            _dyingRel[m] = RelOf(m);
            _dyingDur[m] = MonsterDeadClipSeconds(m);
            m.PlayDeath(-1, false);   // -1：怪始终朝左（朝我方），按这个朝向播主人做的倒地
        }
        else
        {
            _monsterHp[m] = hp;
            m.PlayDamaged();
        }
    }

    /// <summary>取 ani/dead 片段真实时长（0.667s）；取不到用兜底 0.8s，别写死硬等。</summary>
    static float MonsterDeadClipSeconds(UnitAnimation m)
    {
        if (m == null) return DeathFallbackSeconds;
        var an = m.GetComponent<Animator>();
        var ctrl = an != null ? an.runtimeAnimatorController : null;
        if (ctrl != null)
        {
            var clips = ctrl.animationClips;
            for (int i = 0; i < clips.Length; i++)
            {
                var c = clips[i];
                if (c != null && c.name == "dead") return Mathf.Max(0.4f, c.length);
            }
        }
        return DeathFallbackSeconds;
    }

    void CleanupMonsters()
    {
        for (int i = _monsterAnims.Count - 1; i >= 0; i--)
        {
            var m = _monsterAnims[i];
            if (m == null) { DestroyMonster(i); continue; }

            float dyingSince;
            if (!_dyingAt.TryGetValue(m, out dyingSince)) continue;
            float dur;
            if (!_dyingDur.TryGetValue(m, out dur)) dur = DeathFallbackSeconds;
            if (Time.time - dyingSince < dur) continue;   // 倒地还没播完，别硬切

            _dyingAt.Remove(m);
            _dyingDur.Remove(m);
            _dyingRel.Remove(m);
            _monsterHp.Remove(m);
            _monsterCd.Remove(m);
            _monsterRel.Remove(m);
            _monsterStandRel.Remove(m);
            DestroyMonster(i);
        }
    }

    AllyRole RoleOf(int i)
    {
        if (i >= 0 && i < _allyRoles.Count) return _allyRoles[i];
        return new AllyRole { kit = AttackVfxKit.MeleeSlash, standGap = MeleeRowStep, ranged = false, interval = 0.8f };
    }

    void SetPartyMoving(bool moving)
    {
        if (_partyMoving == moving) return;
        _partyMoving = moving;
        for (int i = 0; i < _allyAnims.Count; i++)
            if (_allyAnims[i] != null) _allyAnims[i].SetMove(moving, 1);
    }

    void SetMonstersMoving(bool moving)
    {
        for (int i = 0; i < _monsterAnims.Count; i++)
        {
            var m = _monsterAnims[i];
            if (m != null && !m.IsDead) m.SetMove(moving, -1);
        }
    }

    // ======================================================================
    // 投射物：舞台内独立飞行（不能走 BattleVFXSystem，它会把特效挪回主世界根）
    // ======================================================================
    void FireProjectile(int allyIndex, UnitAnimation victim, AttackVfxKit kit, float flySeconds)
    {
        if (allyIndex < 0 || allyIndex >= _allyAnims.Count) return;
        var shooter = _allyAnims[allyIndex];
        if (shooter == null || victim == null) return;

        string path = kit == AttackVfxKit.Bow ? BowFlyPath : OrbFlyPath;
        GameObject prefab;
        if (!_projCache.TryGetValue(path, out prefab) || prefab == null)
        {
            prefab = Resources.Load<GameObject>(path);
            if (prefab == null)
            {
                Debug.LogError("[IdleBattleStage] 缺投射物 prefab: Resources/" + path + "（远程攻击不显示弹道）");
                return;
            }
            _projCache[path] = prefab;
        }

        Vector3 a = shooter.transform.localPosition;
        Vector3 b = victim.transform.localPosition;
        a.x += 0.35f; a.y += 0.75f; a.z = SlashZ;
        b.y += 0.75f; b.z = SlashZ;

        var go = Instantiate(prefab, _stageRoot);
        go.name = "IdleStageProj";
        go.transform.localPosition = a;
        float dx = b.x - a.x;
        go.transform.localRotation = dx < 0f
            ? Quaternion.Euler(0f, 180f, 0f) * prefab.transform.localRotation
            : prefab.transform.localRotation;

        NormalizeStageParticles(go);
        StartCoroutine(CoFlyProjectile(go, a, b, flySeconds));
    }

    IEnumerator CoFlyProjectile(GameObject go, Vector3 a, Vector3 b, float seconds)
    {
        float t = 0f;
        while (t < seconds && go != null)
        {
            t += Time.deltaTime;
            go.transform.localPosition = Vector3.Lerp(a, b, Mathf.Clamp01(t / seconds));
            yield return null;
        }
        if (go != null) Destroy(go);
    }

    /// <summary>与外层刀光同口径：本地模拟 + 层级缩放 + 战斗排序层，否则离屏 RT 里看不见。</summary>
    void NormalizeStageParticles(GameObject go)
    {
        var psrs = go.GetComponentsInChildren<ParticleSystemRenderer>(true);
        for (int i = 0; i < psrs.Length; i++)
        {
            var r = psrs[i];
            if (r == null) continue;
            if (r.maxParticleSize < 2f) r.maxParticleSize = 100f;
            r.sortingLayerName = GameConfig.BATTLE_SORTING_LAYER;
            r.sortingOrder = GameConfig.SORT_VFX + 5;
            r.enabled = true;
        }
        var srs = go.GetComponentsInChildren<SpriteRenderer>(true);
        for (int i = 0; i < srs.Length; i++)
        {
            if (srs[i] == null) continue;
            srs[i].sortingLayerName = GameConfig.BATTLE_SORTING_LAYER;
            srs[i].sortingOrder = GameConfig.SORT_VFX + 5;
        }
        var pss = go.GetComponentsInChildren<ParticleSystem>(true);
        for (int i = 0; i < pss.Length; i++)
        {
            if (pss[i] == null) continue;
            var main = pss[i].main;
            main.simulationSpace = ParticleSystemSimulationSpace.Local;
            main.scalingMode = ParticleSystemScalingMode.Hierarchy;
            pss[i].Clear(true);
            pss[i].Play(true);
        }
    }

    // ======================================================================
    // 职业档位登记（主文件 SpawnPlayer/SpawnSquad 调用）
    // ======================================================================
    void RegisterHeroRole()
    {
        _allyRoles.Add(new AllyRole
        {
            kit = AttackVfxKit.MeleeSlash,
            standGap = MeleeRowStep,
            ranged = false,
            interval = 0.7f,
            phase = 0f,
        });
        _partyLaidOut = false;
    }

    /// <summary>佣兵：按 MercRosterDefs.JobKindOf（唯一判档出口）分近战/弓/法。</summary>
    void RegisterMercRole(string hireIdOrAssetId)
    {
        var kind = MercRosterDefs.JobKindOf(hireIdOrAssetId);
        AllyRole role;
        switch (kind)
        {
            case MercRosterDefs.MercJobKind.Bow:
                role = new AllyRole { kit = AttackVfxKit.Bow, standGap = RangedRowStep, ranged = true, interval = 0.85f };
                break;
            case MercRosterDefs.MercJobKind.Magic:
                role = new AllyRole { kit = AttackVfxKit.Orb, standGap = RangedRowStep, ranged = true, interval = 0.95f };
                break;
            default:
                role = new AllyRole { kit = AttackVfxKit.MeleeSlash, standGap = MeleeRowStep, ranged = false, interval = 0.8f };
                break;
        }
        role.phase = 0.12f * _allyRoles.Count;
        _allyRoles.Add(role);
        _partyLaidOut = false;
    }

    /// <summary>
    /// 【2026-12-11】怪池为空时的纯展示怪：不进数值、不入战斗系统，只为「画面里一定有敌人」。
    /// 图走 MonsterSpriteLoader 同章随机（真战斗同一出口），取不到就报错，不伪造美术。
    /// </summary>
    void SpawnFallbackMonster()
    {
        var prefab = Resources.Load<GameObject>(MonsterPrefab);
        if (prefab == null) prefab = Resources.Load<GameObject>(MonsterFallbackPrefab);
        if (prefab == null)
        {
            Debug.LogError("[IdleBattleStage] 缺怪物 prefab: Resources/" + MonsterPrefab + " / " + MonsterFallbackPrefab);
            return;
        }
        var go = Instantiate(prefab, _stageRoot);
        go.name = "IdleStageMonster_fallback";
        go.transform.localRotation = Quaternion.identity;
        float s = GameConfig.GetUnitScale();
        go.transform.localScale = new Vector3(s, s, s);
        DisableUnitLogic(go);
        EnsureStageAnim(go);
        PrepareMonsterVisual(go);

        int chapter = MainQuestSystem.CurrentChapter();
        int monChapter = GameConfig.GetMonsterChapter(chapter);
        var loader = MonsterSpriteLoader.Instance;
        Sprite sp = loader != null ? loader.GetRandomMonsterSprite(monChapter) : null;
        if (sp == null && loader != null) sp = loader.GetRandomMonsterSprite(1);

        var sr = FindMonsterBody(go);
        if (sr != null && sp != null)
        {
            sr.sprite = sp;
            sr.enabled = true;
            var c = sr.color; c.a = 1f; sr.color = c;
        }
        else
        {
            Debug.LogError("[IdleBattleStage] 展示怪起不来图：sr=" + (sr != null) + " sprite=" + (sp != null));
        }

        var anim = go.GetComponent<UnitAnimation>();
        if (anim != null)
        {
            anim.SetFlipXFacing(false);
            anim.RecacheBaseScale();
        }
        float birthRel = Mathf.Max(MonsterQueueMinRel, StageHalfW + BodyHalfWidth(go) + 0.30f);
        go.transform.localPosition = new Vector3(birthRel, GroundY + MonsterLane[0], 0f);
        _spawned.Add(go);
        CacheAnim(go, "Monster(fallback)", _monsterAnims);
        SetMonsterEnterRel(anim, birthRel);
    }

}
