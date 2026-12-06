using UnityEngine;

/// <summary>
/// 小队羁绊的「主动技」（2026-12-02，B2b；2026-12-06 扩到八套）。八套配方共用三招，蓄满自动释放。
/// <para>蓄能：我方每命中一次敌人 +1 点，满 <see cref="ChargeMax"/> 点释放（约 10 秒热身，对应第 1 波杂兵）。
/// 野队不蓄能；换队 / 开新局自动清空（内部按配方 id 认账，不需要外部通知）。</para>
/// <para>🔴 本批次**不做 UI**（蓄能条与按钮留到后面）：释放只在 Console 打一行，效果全部落在战斗里。
/// 总开关 <see cref="Enabled"/>：置 false 不蓄能、不释放、铁壁阵失效，等于主动技未上线。</para>
/// <para>数值：万金油 = 全队回 20% 血（有人半血以下才放）；菜刀 = 三名佣兵各打 300% 攻击一次；
/// 防反 = 5 秒内全队受伤 -50%、反弹翻倍。</para>
/// </summary>
public static class SquadBondActive
{
    /// <summary>总开关（整体回退用）。</summary>
    public const bool Enabled = true;

    /// <summary>每次我方命中获得的蓄能点。</summary>
    public const float ChargePerHit = 1f;
    /// <summary>蓄能上限（≈40 次命中，4 个出战单位约 7~10 秒）。</summary>
    public const float ChargeMax = 40f;

    /// <summary>治疗波：回血比例。</summary>
    public const float HealRatio = 0.20f;
    /// <summary>治疗波：全队都高于这个血量就先攒着不放。</summary>
    public const float HealTriggerHpRatio = 0.70f;
    /// <summary>三人突进：每下伤害 = 攻击 × 本值。</summary>
    public const float TripleStrikeMul = 3.0f;
    /// <summary>铁壁阵：持续时间（秒）。</summary>
    public const float BulwarkDuration = 5f;
    /// <summary>铁壁阵：受伤乘区（0.5 = 受伤 -50%）。</summary>
    public const float BulwarkIncomingMul = 0.5f;
    /// <summary>铁壁阵：反弹翻倍倍率。</summary>
    public const float BulwarkThornsMul = 2f;

    static float _charge;
    static float _bulwarkUntil = -1f;
    static SquadBondId _chargedFor = SquadBondId.None;
    /// <summary>释放中：突进/治疗这些效果自己也会命中敌人，不能再喂蓄能（否则自触发死循环）。</summary>
    static bool _releasing;

    /// <summary>蓄能进度 0~1（未来给蓄能条 UI 读；本批次没人读也不影响）。</summary>
    public static float Gauge => Mathf.Clamp01(_charge / ChargeMax);

    /// <summary>铁壁阵是否生效中（受伤 / 反弹两个读数都看它）。</summary>
    public static bool BulwarkActive => Time.time < _bulwarkUntil;

    /// <summary>开新局 / 换配方时清零。由 RunDraftDirector.OnRunStart 调一次。</summary>
    public static void ResetForNewRun()
    {
        _charge = 0f;
        _bulwarkUntil = -1f;
        _chargedFor = SquadBondId.None;
    }

    /// <summary>
    /// 我方命中敌人时喂一次蓄能（唯一入口 = UnitBase.Damage 扣血之后）。
    /// 野队 / 未开局 / 开关关闭都直接返回。
    /// </summary>
    public static void OnAllyHit(UnitBase victim)
    {
        if (!Enabled) return;
        if (victim == null || victim.isAlly) return;
        if (_releasing) return;
        if (!RunLoadout.IsActive) return;

        var def = SquadBondRuntime.Def;
        if (def == null) return;   // 野队：无羁绊技，不蓄能

        // 换队 / 换配方：旧蓄能作废，不带着上一套的条打下一套
        if (_chargedFor != def.Id)
        {
            _chargedFor = def.Id;
            _charge = 0f;
            _bulwarkUntil = -1f;
        }

        if (_charge < ChargeMax) _charge = Mathf.Min(ChargeMax, _charge + ChargePerHit);
        // 自动模式才自动放；手动模式攒满后就停在这里，等玩家点羁绊主动槽
        if (_charge >= ChargeMax) TryReleaseIfReady();
    }

    /// <summary>铁壁阵生效时的受伤乘区（1 = 无效果）。</summary>
    public static float IncomingMul()
    {
        return Enabled && BulwarkActive ? BulwarkIncomingMul : 1f;
    }

    /// <summary>铁壁阵生效时的反弹倍率（1 = 无变化）。</summary>
    public static float ThornsMul()
    {
        return Enabled && BulwarkActive ? BulwarkThornsMul : 1f;
    }

    /// <summary>蓄能是否已满（UI 亮不亮、能不能点，都只看它）。</summary>
    public static bool IsReady => Enabled && _charge >= ChargeMax;

    /// <summary>
    /// 【2026-12-02 主人拍板】手动释放：点羁绊主动槽走这里。蓄满才放，且**不等「有人掉血」**——
    /// 玩家点了就是明确的释放意图（自动模式下的「血够就攒着」只是自动判断，不该管手动）。
    /// 返回是否真的放出去了。
    /// </summary>
    public static bool TryReleaseManually() => TryReleaseCurrent(manual: true);

    /// <summary>
    /// 自动释放：蓄满 && 当前是自动模式才放。命中、以及羁绊条每帧都会调，
    /// 条件不满足直接返回 false（不产生任何日志 / 副作用）。
    /// </summary>
    public static bool TryReleaseIfReady()
    {
        if (PlayerSkillCastMode.IsManual) return false;
        return TryReleaseCurrent(manual: false);
    }

    static bool TryReleaseCurrent(bool manual)
    {
        if (!Enabled || _releasing) return false;
        if (_charge < ChargeMax) return false;

        var def = SquadBondRuntime.Def;
        if (def == null) return false;   // 野队没有主动技

        var bm = BattleManager.Instance;
        if (bm == null) return false;

        _releasing = true;
        bool fired = false;
        switch (def.Id)
        {
            case SquadBondId.AllRounder:
            case SquadBondId.WildBrawl:
            case SquadBondId.TwinArts:
                // 【2026-12-06】野路缠斗/双法队复用万金油的治疗波（现有三招之一）
                // 自动：血还够就先攒着；手动：点了就放
                if (manual || AnyAllyWounded(HealTriggerHpRatio))
                {
                    HealAll(bm);
                    fired = true;
                }
                break;

            case SquadBondId.Blades:
            case SquadBondId.LongRange:
            case SquadBondId.Breach:
                // 【2026-12-06】远袭/破阵队复用菜刀的三人突进（现有三招之一）
                if (AnyEnemyAlive(bm))
                {
                    TripleStrike(bm);
                    fired = true;
                }
                break;

            case SquadBondId.Bulwark:
            case SquadBondId.HeavyCharge:
                // 【2026-12-06】重锋队复用防反的铁壁阵（现有三招之一，不新造主动技）
                _bulwarkUntil = Time.time + BulwarkDuration;
                // 【2026-12-02】铁壁阵展开：复用现成护盾特效（与宠物护盾/技能 Shield 同一个出口，不新做美术）
                PlayShieldOnAllies(bm);
                fired = true;
                break;
        }
        _releasing = false;

        if (!fired) return false;
        _charge = 0f;
        Debug.Log($"[SquadBond] 羁绊主动「{def.ActiveText}」释放" + (manual ? "（手动点击）" : "（自动）"));
        return true;
    }

    /// <summary>铁壁阵展开：给每个活着的我方单位脚下播一次护盾（复用 BattleVFXSystem.PlayShield）。</summary>
    static void PlayShieldOnAllies(BattleManager bm)
    {
        var vfx = BattleVFXSystem.Instance;
        if (vfx == null) return;
        var allies = bm.allyUnits;
        if (allies == null) return;
        for (int i = 0; i < allies.Count; i++)
        {
            var u = allies[i];
            if (u == null || u.isDead) continue;
            vfx.PlayShield(u.GetHitPosition(), VfxFaction.Ally);
        }
    }

    static void HealAll(BattleManager bm)
    {
        var allies = bm.allyUnits;
        if (allies == null) return;
        for (int i = 0; i < allies.Count; i++)
        {
            var u = allies[i];
            if (u == null || u.isDead || u.attr == null) continue;
            bm.SkillCast.ApplyHealToUnit(u, u.attr.GetAttr(AttrType.MaxHp) * HealRatio);
        }
    }

    /// <summary>三人突进：每个活着上场的佣兵各打最近敌人一下（攻击 ×300%）。</summary>
    static void TripleStrike(BattleManager bm)
    {
        var mm = MercenaryManager.Instance;
        var mercs = mm != null ? mm.GetActiveMercs() : null;
        if (mercs == null || mercs.Count == 0) return;

        for (int i = 0; i < mercs.Count; i++)
        {
            var merc = mercs[i];
            if (merc == null || merc.isDead || merc.attr == null) continue;
            var target = NearestEnemy(bm, merc);
            if (target == null) continue;
            float dmg = Mathf.Max(1f, merc.attr.GetAttr(AttrType.Attack) * TripleStrikeMul);
            target.TakeDamage(dmg, false, false, true, 1, merc);
        }
    }

    static UnitBase NearestEnemy(BattleManager bm, UnitBase from)
    {
        var list = bm.monsters;
        if (list == null || from == null) return null;
        UnitBase best = null;
        float bestDist = float.MaxValue;
        for (int i = 0; i < list.Count; i++)
        {
            var m = list[i];
            if (m == null || m.isDead || m.isAlly) continue;
            float d = Mathf.Abs(m.transform.position.x - from.transform.position.x);
            if (d < bestDist) { bestDist = d; best = m; }
        }
        return best;
    }

    static bool AnyEnemyAlive(BattleManager bm)
    {
        var list = bm.monsters;
        if (list == null) return false;
        for (int i = 0; i < list.Count; i++)
        {
            var m = list[i];
            if (m != null && !m.isDead && !m.isAlly) return true;
        }
        return false;
    }

    static bool AnyAllyWounded(float ratio)
    {
        var bm = BattleManager.Instance;
        var allies = bm != null ? bm.allyUnits : null;
        if (allies == null) return false;
        for (int i = 0; i < allies.Count; i++)
        {
            var u = allies[i];
            if (u == null || u.isDead || u.attr == null) continue;
            float maxHp = Mathf.Max(1f, u.attr.GetAttr(AttrType.MaxHp));
            if (u.currentHp / maxHp <= ratio) return true;
        }
        return false;
    }
}
