using UnityEngine;

/// <summary>
/// 里程武器旧档残留清理（2026-12-01 主人拍板选项 1）：读档自愈，唯一调用点 SaveData.SyncRuntimeFromLists。
/// 背景：里程三把武器（钢骨盾 / 猎手长弓 / 暮火之杖）的属性真源是存档档位（shieldUpgradeTier / bowUpgradeTier / staffUpgradeTier），
/// 但历史上升阶只写了档位、没回写局外仓库 legacyEquipPool，池里于是残留一条低档旧件
/// （例：已升传奇的钢骨盾，池里还是绿盾）；角色页 CharacterEquipBar 优先读池 → 继续显示旧绿件。
/// 战斗侧已由进战注入让位（AdventureLogMileage.ShouldYieldToMilestoneTier，方案 B）规避，本类补的是角色页这一半。
/// 只做一件事：档位 &gt; 0 且 池件稀有度低于档位稀有度 的同模板记录就地移除。
/// 约束：
/// 1) 只比对 rarity 字段，不生成实例、不重算属性；删掉后角色页/战斗都会走按档位生成的新件；
/// 2) 幂等，可重复执行；不主动落盘，由 SaveSystem 正常保存流程带走；
/// 3) 不动「同等 / 更高稀有度」的记录——三把模板复用掉落表（equip_anchors.csv），那是玩家自己掉的同名高档件，删了就是吞装备；
/// 4) 档位为 0 一律不动——此时池里的同名件就是玩家自己的掉落，不是旧档残留。
/// </summary>
public static class MilestoneEquipPrune
{
    const string LogTag = "[MilestoneEquipPrune]";

    /// <summary>就地清理；返回移除件数（0 = 无需处理）。data 为空返回 0，不抛。</summary>
    public static int Apply(SaveData data)
    {
        var pool = data?.legacyEquipPool;
        if (pool == null || pool.Count == 0) return 0;

        int removed = 0;
        // 倒序删，避免边遍历边移除导致下标错位
        for (int i = pool.Count - 1; i >= 0; i--)
        {
            var rec = pool[i];
            if (rec == null) continue;
            string grantKey = AdventureLogMileage.GrantKeyOfTemplate(rec.equipId);
            if (grantKey == null) continue;
            int tier = AdventureLogMileage.GetMilestoneTier(grantKey, data);
            if (tier <= 0) continue;
            if (rec.rarity >= (int)SpecialWeapons.RarityForTier(tier)) continue;
            pool.RemoveAt(i);
            removed++;
        }
        if (removed > 0)
            Debug.Log($"{LogTag} 清掉里程武器旧档残留: {removed} 件（角色页/战斗将回落到按档位生成的实例）");
        return removed;
    }
}
