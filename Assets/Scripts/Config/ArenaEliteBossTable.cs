using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 精英竞技场（格子地图精英格俯视战斗）专用怪物表（2026-12-03 主人拍板
/// 「可以再用一个表来单独给这类战斗 怪物先用该章的精英BOSS」）。
///
/// 为什么单独一张表：常规 GetWaveMonsterPool 会按「非 Boss 关排除 isBoss 行」过滤，
/// 精英竞技场是单场 Boss 战，走常规池永远刷不出 Boss（这正是入口审计发现的真问题）。
/// 本表每章一行直接指定该场 Boss 的 monster_stats id，绕开池过滤。
///
/// 范式照 BossStageVariantTable：缺表 / 无本章行 → Get 返回 null，
/// 调用方（WavePlanner.BuildGridEliteArenaWaves）回落该章 Boss 段随机一只，不静默吞场。
///
/// 【2026-12-04 主人澄清「不是一个boss有两个形态 而是有两种形态的BOSS 有的是这种 有的是那种 精英也是这种」】
/// form 列 = Boss 种类形态（charger 冲锋型 / caster 施法型）：形态是怪种类自带的，
/// 不是同一只每局随机切换；精英怪以后进本也按本表 form 配（GetFormById 按 monsterId 查）。
/// </summary>
public static class ArenaEliteBossTable
{
    public class Row
    {
        public int chapter;
        public string monsterId = "";
        /// <summary>true=施法型（站桩技能为主）；false=冲锋型（来回冲锋撞人）。缺列默认 true。</summary>
        public bool isCaster = true;
    }

    static readonly List<Row> _rows = new List<Row>();
    static bool _loaded;

    public static bool HasData => _loaded && _rows.Count > 0;

    public static void Reload()
    {
        _loaded = false;
        _rows.Clear();
        EnsureLoaded();
    }

    public static void EnsureLoaded()
    {
        if (_loaded) return;
        _loaded = true;

        string raw = GameTableStore.LoadText(ContentPaths.Data.ArenaEliteBoss);
        if (string.IsNullOrEmpty(raw))
        {
            Debug.LogError("[ArenaEliteBossTable] 战斗表加载失败: Resources/" + ContentPaths.Data.ArenaEliteBoss
                + " （空或缺失），精英竞技场 Boss 回落该章 Boss 段随机");
            return;
        }

        var lines = GameTableCsv.ParseRows(raw);
        for (int i = 1; i < lines.Count; i++)
        {
            var c = lines[i];
            if (c.Length < 2) continue;
            if (!GameTableCsv.TryInt(c[0], out int chapter)) continue;
            if (chapter < 1 || chapter > 8) continue;

            var row = new Row
            {
                chapter = chapter,
                monsterId = c[1].Trim()
            };
            if (string.IsNullOrEmpty(row.monsterId))
            {
                Debug.LogWarning($"[ArenaEliteBossTable] 第{chapter}行 monsterId 为空，跳过");
                continue;
            }
            // form 列（2026-12-04 拍板）：charger=冲锋型 / caster=施法型；缺列/乱填默认施法型
            if (c.Length >= 3)
            {
                string form = c[2].Trim();
                if (!string.IsNullOrEmpty(form))
                    row.isCaster = !form.Equals("charger", System.StringComparison.OrdinalIgnoreCase);
            }
            _rows.Add(row);
        }
        Debug.Log($"[ArenaEliteBossTable] 已加载 {_rows.Count} 章配置");
    }

    /// <summary>取该章精英竞技场 Boss 的 monster_stats id；缺表 / 无本章行返回 null。</summary>
    public static string GetMonsterId(int chapter)
    {
        EnsureLoaded();
        for (int i = 0; i < _rows.Count; i++)
            if (_rows[i].chapter == chapter) return _rows[i].monsterId;
        return null;
    }

    /// <summary>该章精英场 Boss 的种类形态：true=施法型 / false=冲锋型；缺表 / 无本章行默认施法型。</summary>
    public static bool GetForm(int chapter)
    {
        EnsureLoaded();
        for (int i = 0; i < _rows.Count; i++)
            if (_rows[i].chapter == chapter) return _rows[i].isCaster;
        return true;
    }

    /// <summary>按 monsterId 查种类形态（精英怪行同表可配）；查不到默认施法型。</summary>
    public static bool GetFormById(string monsterId)
    {
        EnsureLoaded();
        if (string.IsNullOrEmpty(monsterId)) return true;
        for (int i = 0; i < _rows.Count; i++)
            if (_rows[i].monsterId == monsterId) return _rows[i].isCaster;
        return true;
    }
}
