using UnityEngine;

/// <summary>
/// 本场事件的执行端（2026-12-02，B3；方案 §2.6）。
/// <para>只做一件事：把 <see cref="BattleEventSystem"/> 选出的事件落到既有战斗出口上——
/// 箭雨 = 全场怪物 TakeDamage；狂热 = SkillCastService 团队攻速计时倍率；
/// 治疗波 = SkillCastService.ApplyHealToUnit；护盾 = PlayerPassiveCombat 团队盾 + BattleVFXSystem。
/// 一个都不新写战斗算法。</para>
/// <para>扣币走 <see cref="SpendBattleGold"/>（与旧抽奖同一本局内账），成功后才 NoteRolled，
/// 出不了效果不记次数、不白花币。</para>
/// </summary>
public partial class BattleManager
{
    /// <summary>事件伤害倍率（箭雨 = 玩家攻击 × 此值）。方案只给形态没给数值，先按此值，待拍板。</summary>
    const float EventArrowRainMul = 1.5f;
    /// <summary>狂热的攻速倍率与持续（方案 §2.6「全队攻速翻倍持续 5 秒」）。</summary>
    const float EventFrenzyMul = 2f;
    const float EventFrenzyDuration = 5f;
    /// <summary>治疗波回血比例（方案 §2.6 只写「治疗波」，比例沿用羁绊治疗波 20%）。</summary>
    const float EventHealRatio = 0.20f;
    /// <summary>护盾比例/时长/吸收比（沿用既有 SK008 团队盾的参数形态）。</summary>
    const float EventShieldRatio = 0.20f;
    const float EventShieldDuration = 5f;
    const float EventShieldAbsorb = 0.50f;

    /// <summary>
    /// 玩家点「本场事件」的唯一入口。返回 true = 掷成功（币已扣、事件已生效）。
    /// 失败一律不扣币、不记次数，并报出原因（铁律：不静默跳过）。
    /// </summary>
    public bool TryBattleEvent()
    {
        if (!BattleEventSystem.Enabled) return false;

        // 守卫口径与旧 TryLiveDraw 对齐：收尾阶段一律不接新事件
        if (_runClosed || _stageCleared || _rewardSequenceStarted)
        {
            Debug.Log("[BattleEvent] 拦截：局已收尾/通关链已启动");
            return false;
        }
        // 旧面板（裂隙/资源本）展开中不叠开新事件
        if (BattleEntryDraftPanel.IsLotteryOpen)
        {
            Debug.LogError("[BattleEvent] 拦截：旧抽奖面板展开中，不应同时掷事件");
            return false;
        }
        if (!BattleEventSystem.CanRoll)
        {
            Debug.Log("[BattleEvent] 拦截：本场已掷过，或该模式没有本场事件");
            return false;
        }

        int price = BattleEventSystem.Price;
        if (currentGold < price)
        {
            GlobalToastUI.Show($"掷事件还差 {price - currentGold} 币", true);
            return false;
        }

        var id = BattleEventSystem.Roll();
        if (!SpendBattleGold(price))
        {
            Debug.LogError("[BattleEvent] 扣币失败，未掷事件");
            return false;
        }
        BattleEventSystem.NoteRolled();

        // 掷完立刻重刷按钮：名额用完显示「已掷」并置灰（与旧抽奖 CoLiveDraw 收尾同口径）
        BattleEntryDraftPanel.Instance?.RefreshLive();

        bool applied = ApplyBattleEvent(id);
        string name = BattleEventSystem.DisplayName(id);
        if (applied)
        {
            GlobalToastUI.Show($"本场事件：{name}", true);
            Debug.Log($"[BattleEvent] 掷出「{name}」（- {price} 币）");
        }
        else
        {
            // 效果没落地（比如场上没怪）也照扣币、照记次数：事件是「掷一次的机会」，不是保结果
            Debug.LogWarning($"[BattleEvent] 掷出「{name}」但场上没有可作用目标，币已扣、本场不再掷");
        }
        return true;
    }

    /// <summary>四种事件落到既有出口；返回是否真的作用到了目标。</summary>
    bool ApplyBattleEvent(BattleEventId id)
    {
        switch (id)
        {
            case BattleEventId.ArrowRain:
            {
                if (hero == null || hero.attr == null) return false;
                float atk = hero.attr.GetAttr(AttrType.Attack);
                float dmg = Mathf.Max(1f, atk * EventArrowRainMul);
                int hits = 0;
                for (int i = 0; i < monsters.Count; i++)
                {
                    var m = monsters[i];
                    if (m == null || m.isDead) continue;
                    // source=null：与荆棘反弹同口径，避免事件伤害被反弹成死循环
                    m.TakeDamage(dmg, false, true, true, 0, null);
                    hits++;
                }
                return hits > 0;
            }

            case BattleEventId.Frenzy:
                // 团队攻速倍率由 SkillCastService 统一持有，UnitBase.GetAttackCooldown 只认那一处
                SkillCastService.ApplyTeamAttackSpeedBuffForEvent(EventFrenzyMul, EventFrenzyDuration);
                return true;

            case BattleEventId.HealWave:
            {
                int healed = 0;
                for (int i = 0; i < allyUnits.Count; i++)
                {
                    var u = allyUnits[i];
                    if (u == null || u.isDead || u.attr == null) continue;
                    SkillCast.ApplyHealToUnit(u, u.attr.GetAttr(AttrType.MaxHp) * EventHealRatio);
                    healed++;
                }
                return healed > 0;
            }

            case BattleEventId.Shield:
            {
                // 数值盾走既有团队盾出口（与 SK008 / 被动技能同层，不新造护盾系统）
                PlayerPassiveCombat.Instance?.ApplyTeamShieldFromActive(
                    EventShieldRatio, EventShieldDuration, EventShieldAbsorb);
                // 演出复用 BattleVFXSystem.PlayShield（与宠物盾 / 羁绊铁壁阵同一个出口）
                var vfx = BattleVFXSystem.Instance;
                if (vfx != null)
                {
                    for (int i = 0; i < allyUnits.Count; i++)
                    {
                        var u = allyUnits[i];
                        if (u == null || u.isDead) continue;
                        vfx.PlayShield(u.GetHitPosition(), VfxFaction.Ally);
                    }
                }
                return true;
            }

            default:
                Debug.LogError($"[BattleEvent] 未知事件 {id}，未执行任何效果");
                return false;
        }
    }
}
