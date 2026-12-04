using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 装备套装表（equip_set.csv → .bytes，2026-12-04 主人拍板「套装也要数据表模式，不要写死」）。
/// <para>两种行共用一张表，用 kind 列区分（范式照 DailyLoginTable 的 table 列分流）：</para>
/// <para>· member —— ref 填装备模板 templateId；setName 即显示前缀（套装件名以「setName·」开头才计入）。</para>
/// <para>· bonus  —— pieces 填所需件数（集齐才给），attr/value/isPercent 填加成；同套装多条全生效。</para>
/// <para>支持多套装（不同 setName 各自成组）；缺表 / 空表 / 无 bonus 行 → TryGet 返回 false，
/// 调用方 <see cref="EquipSetBonus"/> 回退硬编码兜底，行为与改动前一致。</para>
/// <para>⚠ 本类只读表，不写存档、不改属性 —— 加成应用全在 EquipSetBonus / EquipStatRollup。</para>
/// </summary>
public static class EquipSetTable
{
    public const string KindMember = "member";
    public const string KindBonus = "bonus";

    /// <summary>一条集齐加成。</summary>
    public struct SetBonus
    {
        public int pieces;          // 所需件数（集齐才给）
        public AttrType attr;
        public float value;
        public bool isPercent;
    }

    /// <summary>一个套装的完整定义。</summary>
    public class SetDef
    {
        public string name = "";                        // 套装名（= 显示前缀本体，前缀 = name + "·"）
        public HashSet<string> members = new HashSet<string>();
        public List<SetBonus> bonuses = new List<SetBonus>();
        /// <summary>集齐所需件数 = bonuses 里的最大 pieces（无 bonus 行时 = 成员数）。</summary>
        public int requiredPieces;
        public bool HasBonuses => bonuses.Count > 0;
    }

    static readonly List<SetDef> _sets = new List<SetDef>();
    static bool _loaded;

    public static bool HasData { get { EnsureLoaded(); return _sets.Count > 0; } }

    public static void Reload()
    {
        _loaded = false;
        _sets.Clear();
        EnsureLoaded();
    }

    public static void EnsureLoaded()
    {
        if (_loaded) return;
        _loaded = true;

        string raw;
        try
        {
            // 构造 / 反序列化期调 Resources.Load 会抛 UnityException，宁可回退也不能抛（照 LoginEquipTable 口径）。
            raw = GameTableStore.LoadText(ContentPaths.Data.EquipSet);
        }
        catch (System.Exception e)
        {
            Debug.LogWarning("[EquipSet] 表加载被拒（构造/反序列化期调用）: "
                + ContentPaths.Data.EquipSet + " -> " + e.Message);
            return;
        }
        if (string.IsNullOrEmpty(raw))
        {
            // 缺表不报错（允许可选表），调用方回退硬编码。
            return;
        }

        var lines = GameTableCsv.ParseRows(raw);
        for (int i = 1; i < lines.Count; i++)   // 第 0 行是表头
        {
            var c = lines[i];
            if (c == null || c.Length < 3) continue;
            string rowId = c[0].Trim();
            if (string.IsNullOrEmpty(rowId) || rowId.StartsWith("#")) continue;

            string setName = c[1].Trim();
            string kind = c[2].Trim().ToLowerInvariant();
            if (string.IsNullOrEmpty(setName)) continue;

            var set = FindOrAdd(setName);

            if (kind == KindMember)
            {
                string tid = c.Length > 3 ? c[3].Trim() : "";
                if (!string.IsNullOrEmpty(tid)) set.members.Add(tid);
            }
            else if (kind == KindBonus)
            {
                AttrType? attr = LoginEquipTable.ParseAttr(c.Length > 5 ? c[5] : "");
                if (!attr.HasValue) continue;   // 属性文本非法 → 跳过该行，不炸
                set.bonuses.Add(new SetBonus
                {
                    pieces = Mathf.Max(1, GameTableCsv.TryInt(c, 4, 1)),
                    attr = attr.Value,
                    value = GameTableCsv.TryFloat(c, 6, 0f),
                    isPercent = GameTableCsv.TryBool(c, 7, false),
                });
            }
            // 未知 kind 忽略（不炸）
        }

        foreach (var set in _sets)
            set.requiredPieces = set.HasBonuses ? MaxPieces(set) : set.members.Count;

        Debug.Log("[EquipSet] 已加载 " + _sets.Count + " 套套装");
    }

    static int MaxPieces(SetDef set)
    {
        int max = 1;
        for (int i = 0; i < set.bonuses.Count; i++)
            max = Mathf.Max(max, set.bonuses[i].pieces);
        return max;
    }

    static SetDef FindOrAdd(string setName)
    {
        for (int i = 0; i < _sets.Count; i++)
            if (_sets[i].name == setName) return _sets[i];
        var s = new SetDef { name = setName };
        _sets.Add(s);
        return s;
    }

    /// <summary>全部套装定义（只读）。缺表 / 空表返回空列表，调用方回退兜底。</summary>
    public static IReadOnlyList<SetDef> AllSets { get { EnsureLoaded(); return _sets; } }

    /// <summary>套装显示前缀（setName + "·"，与 WeaponAffixSystem 的「前缀+名」惯例一致）。</summary>
    public static string PrefixOf(SetDef set) => set.name + "·";
}
