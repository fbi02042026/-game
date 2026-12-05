using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 新手套装「远征」集齐效果（2026-12-04 主人最终拍板）。
/// <para>【2026-12-04 二次拍板「套装也要数据表模式，不要写死」】配置真源 = equip_set.csv（加载器 <see cref="EquipSetTable"/>）：
/// 成员 templateId、显示前缀、集齐件数、加成条目全在表里，改表即改；本类只保留<b>缺表兜底</b>（行为与改表前一致）。</para>
/// <para>件数识别 = templateId 白名单 + 「套装名·」显示前缀<b>双条件</b>：三个模板同在普通掉落池里，
/// 野掉的同模板装备名是「稀有·骑士面甲」等，不带套装前缀，必须双条件才不会误算进套装。</para>
/// <para>接入点只有 <see cref="EquipStatRollup"/> 的两个汇总入口（实战 / 换装模拟），
/// 加成走同一条 AttrBonusData 通路，与装备属性、技能被动完全同口径。</para>
/// <para>不改 EquipTemplate / EquipInstance 结构、不碰存档序列化。</para>
/// </summary>
public static class EquipSetBonus
{
    // ── 缺表兜底（equip_set.csv 有数据时整段不用；表数据以 EquipSetTable 为真源）──────────
    const string FallbackSetName = "远征";
    static readonly HashSet<string> FallbackMembers = new HashSet<string>
    {
        "equip_helmet_5",     // 头
        "equip_armor_4",      // 胸
        "equip_cloth_10",     // 披风
    };
    struct FallbackBonus
    {
        public AttrType attr;
        public float value;
        public bool isPercent;
    }
    static readonly FallbackBonus[] FallbackBonuses =
    {
        // 数值锚点：玩家基础血 140~408、基础防 3~10.5（player_job_base_stats.csv）。
        new FallbackBonus { attr = AttrType.MaxHp,       value = 150f, isPercent = false },
        new FallbackBonus { attr = AttrType.DamageReduce,value = 0.05f, isPercent = true  },
    };

    /// <summary>一套数据的统一视图（表或兜底都归一成这个结构，应用逻辑只写一份）。</summary>
    struct SetView
    {
        public string name;                       // 套装名（前缀 = name + "·"）
        public IEnumerable<string> members;       // templateId 集合
        public int requiredPieces;
        public List<(AttrType attr, float value, bool isPercent)> bonuses;
    }

    /// <summary>当前生效的全部套装（表优先，缺表回退兜底）。</summary>
    static List<SetView> ActiveSets()
    {
        var list = new List<SetView>();
        var tableSets = EquipSetTable.AllSets;
        if (tableSets != null && tableSets.Count > 0)
        {
            for (int i = 0; i < tableSets.Count; i++)
            {
                var t = tableSets[i];
                if (t.members.Count == 0) continue;
                var bonuses = new List<(AttrType, float, bool)>();
                for (int j = 0; j < t.bonuses.Count; j++)
                {
                    var b = t.bonuses[j];
                    bonuses.Add((b.attr, b.value, b.isPercent));
                }
                list.Add(new SetView
                {
                    name = t.name,
                    members = t.members,
                    requiredPieces = t.requiredPieces,
                    bonuses = bonuses,
                });
            }
            return list;
        }

        // 缺表兜底：一套「远征」，集齐 3 件给 FallbackBonuses 全部。
        var fb = new List<(AttrType, float, bool)>();
        for (int i = 0; i < FallbackBonuses.Length; i++)
            fb.Add((FallbackBonuses[i].attr, FallbackBonuses[i].value, FallbackBonuses[i].isPercent));
        list.Add(new SetView
        {
            name = FallbackSetName,
            members = FallbackMembers,
            requiredPieces = FallbackMembers.Count,
            bonuses = fb,
        });
        return list;
    }

    /// <summary>一件装备属于哪个套装（名字 = templateId 白名单 + 「套装名·」前缀双条件）；不属于任何套装返回 null。</summary>
    public static string OwnerSetName(EquipInstance equip)
    {
        if (equip == null || string.IsNullOrEmpty(equip.equipName)) return null;
        var sets = ActiveSets();
        for (int i = 0; i < sets.Count; i++)
        {
            var s = sets[i];
            if (!equip.equipName.StartsWith(s.name + "·", System.StringComparison.Ordinal)) continue;
            foreach (var tid in s.members)
                if (equip.templateId == tid) return s.name;
        }
        return null;
    }

    /// <summary>一件装备是否属于任何已配置套装（兼容旧签名）。</summary>
    public static bool IsMember(EquipInstance equip) => OwnerSetName(equip) != null;

    /// <summary>统计某套装在穿戴集中的件数（同一实例只算一次）。</summary>
    static int CountPieces(SetView set, IEnumerable<EquipInstance> equipped)
    {
        if (equipped == null) return 0;
        var seen = new HashSet<EquipInstance>();
        int count = 0;
        foreach (var e in equipped)
        {
            if (e == null || !seen.Add(e)) continue;
            if (string.IsNullOrEmpty(e.equipName)) continue;
            if (!e.equipName.StartsWith(set.name + "·", System.StringComparison.Ordinal)) continue;
            foreach (var tid in set.members)
                if (e.templateId == tid) { count++; break; }
        }
        return count;
    }

    /// <summary>按已穿戴装备把达标套装的加成追加进 bonus 列表（与装备属性同通路）。多套装各自独立结算。</summary>
    public static void AppendBonuses(List<AttrBonusData> list, IEnumerable<EquipInstance> equipped)
    {
        if (list == null) return;
        var sets = ActiveSets();
        for (int i = 0; i < sets.Count; i++)
        {
            var s = sets[i];
            if (s.bonuses.Count == 0) continue;
            if (CountPieces(s, equipped) < s.requiredPieces) continue;
            for (int j = 0; j < s.bonuses.Count; j++)
            {
                var b = s.bonuses[j];
                list.Add(new AttrBonusData { attrType = b.attr, value = b.value, isPercent = b.isPercent });
            }
        }
    }

    /// <summary>当前「远征」套装件数（供 UI / 调试读取）。</summary>
    public static int CurrentPieces(BattleBagSystem bag)
    {
        if (bag == null) return 0;
        var sets = ActiveSets();
        for (int i = 0; i < sets.Count; i++)
            if (sets[i].name == FallbackSetName)
                return CountPieces(sets[i], bag.GetEquippedItems());
        return 0;
    }

    /// <summary>【城镇角色页装备详情用】局外随身仓库里某套装已集齐的件数（按 templateId 去重，同部位多件只算一件）。
    /// <para>判据与 <see cref="CountPieces"/> 同源：套装名「·」前缀 + 成员 templateId 白名单，双条件。
    /// 城镇页局内 BattleBagSystem 背包为空（肉鸽局内资产出局清零），必须从 legacyEquipPool 数，不能读 bag。</para></summary>
    public static int OwnedPieces(string setName)
    {
        if (string.IsNullOrEmpty(setName)) return 0;
        var sets = ActiveSets();
        for (int i = 0; i < sets.Count; i++)
        {
            var s = sets[i];
            if (s.name != setName) continue;
            var pool = SaveSystem.Instance?.Data?.legacyEquipPool;
            if (pool == null) return 0;
            var seen = new HashSet<string>();
            int count = 0;
            for (int j = 0; j < pool.Count; j++)
            {
                var d = pool[j];
                if (d == null || string.IsNullOrEmpty(d.equipName)) continue;
                if (!d.equipName.StartsWith(s.name + "·", System.StringComparison.Ordinal)) continue;
                if (!seen.Add(d.equipId)) continue;
                foreach (var tid in s.members)
                    if (d.equipId == tid) { count++; break; }
            }
            return count;
        }
        return 0;
    }

    /// <summary>某套装集齐所需件数（供 UI 显示「已拥有/需求」分母）；无此套装返回 0。</summary>
    public static int RequiredPieces(string setName)
    {
        if (string.IsNullOrEmpty(setName)) return 0;
        var sets = ActiveSets();
        for (int i = 0; i < sets.Count; i++)
            if (sets[i].name == setName) return sets[i].requiredPieces;
        return 0;
    }

    /// <summary>集齐是否达标（供 UI 点亮套装标识；默认查「远征」，传 setName 查指定套装）。</summary>
    public static bool IsComplete(BattleBagSystem bag, string setName = null)
    {
        if (bag == null) return false;
        var sets = ActiveSets();
        for (int i = 0; i < sets.Count; i++)
        {
            var s = sets[i];
            if (setName != null && s.name != setName) continue;
            if (setName == null && sets.Count > 1 && s.name != FallbackSetName) continue;
            if (s.bonuses.Count == 0) continue;
            return CountPieces(s, bag.GetEquippedItems()) >= s.requiredPieces;
        }
        return false;
    }

    /// <summary>给 UI 展示的套装说明（从生效配置生成，如「集齐3件 生命+150 减伤+5%」）。</summary>
    public static string Describe()
    {
        var sets = ActiveSets();
        for (int i = 0; i < sets.Count; i++)
        {
            var s = sets[i];
            if (s.bonuses.Count == 0) continue;
            var sb = new System.Text.StringBuilder();
            sb.Append("集齐").Append(s.requiredPieces).Append("件");
            for (int j = 0; j < s.bonuses.Count; j++)
            {
                var b = s.bonuses[j];
                sb.Append(' ').Append(AttrDisplayName(b.attr)).Append('+')
                  .Append(b.isPercent ? Mathf.RoundToInt(b.value * 100f) + "%" : Mathf.RoundToInt(b.value).ToString());
            }
            return sb.ToString();
        }
        return "集齐3件 生命+150 减伤+5%";
    }

    /// <summary>属性 → 中文显示名（Describe 用；未收录走枚举名）。</summary>
    static string AttrDisplayName(AttrType attr)
    {
        switch (attr)
        {
            case AttrType.MaxHp: return "生命";
            case AttrType.Defense: return "防御";
            case AttrType.DamageReduce: return "减伤";
            case AttrType.Attack: return "攻击";
            case AttrType.MagicAttack: return "魔攻";
            case AttrType.CritRate: return "暴击";
            case AttrType.AttackSpeed: return "攻速";
            case AttrType.Dodge: return "闪避";
            case AttrType.LifeSteal: return "吸血";
            default: return attr.ToString();
        }
    }
}
