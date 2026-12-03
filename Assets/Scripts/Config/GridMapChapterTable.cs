using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 格子地图章节表（2026-12-03 主人拍板：章节参数不许写死在代码里，以后只改数据）。
/// ------------------------------------------------------------------
/// 真源：<c>Assets/Data/Source/Tables/grid_map.csv</c> → 烘焙成 <c>Resources/Data/Tables/grid_map.bytes</c>。
/// 一行 = 一章的全部规模参数；<see cref="GridMapDefs.SpecOf"/> 只做「查表 → 组装 ChapterGridSpec」，
/// 生成器里不再出现任何 <c>switch (chapterId)</c> 或魔法数字。
///
/// 列（缺列 / 空值 = 用代码默认，不报错）：
///   chapter         章号（1..8）
///   name            章节名（只给日志和编辑器看，不进 UI）
///   cols,rows       地图列数 / 行数
///   questNodes      任务链节点数（含 Boss）
///   battleRatio     战斗格占比（÷ 可走格）
///   weatherBlock    天气块边长
///   encounterChance 普通格基础遇敌率
///   staminaBudget   起始探索体力基线
///   walkablePercent 可走格占全图百分比（24 = 只留主路 + 细支路）
///   campCount       营地数（钉在主通路按区中心落位）
///   portalSkipTail  末尾几个营地不设传送点（防跳过 Boss）
///   startCol/startRow  起点（空 = cols/2, rows-1）
///   bossCol/bossRow    Boss（空 = cols/2, 0）
///   regionCuts      分区切割点，分号分隔（空 = 默认 5 区）
///
/// 🔴 表缺失 / 该章没行 → 走 <see cref="Fallback"/>（与 2026-12-03 定稿数值逐字一致），
///    绝不静默返回 0 尺寸（那会让生成器崩在半路）。
/// </summary>
public class GridMapChapterDef
{
    public int chapterId;
    public string name;

    public int cols;
    public int rows;
    public int questNodes;
    public float battleRatio;
    public int weatherBlock;
    public float encounterChance;
    public int staminaBudget;

    /// <summary>可走格占全图百分比。</summary>
    public int walkablePercent;
    /// <summary>营地数量。</summary>
    public int campCount;
    /// <summary>末尾几个营地不设传送点。</summary>
    public int portalSkipTail;

    /// <summary>-1 = 按 cols/rows 算默认（起点底行中间、Boss 顶行中间）。</summary>
    public int startCol = -1;
    public int startRow = -1;
    public int bossCol = -1;
    public int bossRow = -1;

    /// <summary>分区切割点（长度 = 区数 + 1，首 0 尾 1）。</summary>
    public float[] regionCuts;

    /// <summary>
    /// 天气权重，按 <see cref="GridWeather"/> 枚举序号排：[晴, 雨, 雪, 阴, 雾]。
    /// 空 / 全 0 → 默认（晴 55 / 雨 23 / 阴 15 / 雾 7 / 雪 0）。
    /// </summary>
    public int[] weatherWeights;

    public int ResolvedStartCol => startCol >= 0 ? startCol : cols / 2;
    public int ResolvedStartRow => startRow >= 0 ? startRow : rows - 1;
    public int ResolvedBossCol => bossCol >= 0 ? bossCol : cols / 2;
    public int ResolvedBossRow => bossRow >= 0 ? bossRow : 0;
}

public static class GridMapChapterTable
{
    static readonly List<GridMapChapterDef> _rows = new List<GridMapChapterDef>();
    static bool _loaded;

    public static bool HasData => _loaded && _rows.Count > 0;

    /// <summary>默认 5 区切割（起始营地 / 中段林地 / 支线裂谷 / 深层遗迹 / Boss 门）。</summary>
    public static readonly float[] DefaultRegionCuts = { 0f, 0.25f, 0.50f, 0.70f, 0.90f, 1f };

    /// <summary>默认天气权重 [晴, 雨, 雪, 阴, 雾]。</summary>
    public static readonly int[] DefaultWeatherWeights = { 55, 23, 0, 15, 7 };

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

        string raw = GameTableStore.LoadText(ContentPaths.Data.GridMap);
        if (string.IsNullOrEmpty(raw)) return;

        var lines = GameTableCsv.ParseRows(raw);
        for (int i = 1; i < lines.Count; i++)
        {
            var c = lines[i];
            if (c == null || c.Length < 2) continue;
            if (!GameTableCsv.TryInt(c[0], out int chapter) || chapter <= 0) continue;

            var def = new GridMapChapterDef();
            def.chapterId = chapter;
            def.name = Col(c, 1);
            def.cols = Int(c, 2, 0);
            def.rows = Int(c, 3, 0);
            def.questNodes = Int(c, 4, 0);
            def.battleRatio = Float(c, 5, 0f);
            def.weatherBlock = Int(c, 6, 0);
            def.encounterChance = Float(c, 7, 0f);
            def.staminaBudget = Int(c, 8, 0);
            def.walkablePercent = Int(c, 9, 0);
            def.campCount = Int(c, 10, 0);
            def.portalSkipTail = Int(c, 11, -1);
            def.startCol = Int(c, 12, -1);
            def.startRow = Int(c, 13, -1);
            def.bossCol = Int(c, 14, -1);
            def.bossRow = Int(c, 15, -1);
            def.regionCuts = ParseCuts(Col(c, 16));
            def.weatherWeights = ParseInts(Col(c, 17), 5);

            if (def.cols <= 4 || def.rows <= 4)
            {
                Debug.LogError($"[GridMapChapter] 第 {chapter} 章 cols/rows 非法（{def.cols}×{def.rows}），已跳过该行");
                continue;
            }

            _rows.Add(def);
        }
        if (_rows.Count > 0) Debug.Log($"[GridMapChapter] 已加载 {_rows.Count} 章");
    }

    /// <summary>取某章参数；表里没有 → 硬编码兜底（数值与定稿表一致）。</summary>
    public static GridMapChapterDef Get(int chapterId)
    {
        EnsureLoaded();
        for (int i = 0; i < _rows.Count; i++)
            if (_rows[i].chapterId == chapterId) return Normalize(_rows[i]);

        // 表里没有这一章：表存在但缺行 = 配表漏了，报错；表整个不存在 = 走兜底不吵
        if (_rows.Count > 0)
            Debug.LogError($"[GridMapChapter] grid_map.csv 缺第 {chapterId} 章，回退硬编码");
        return Normalize(Fallback(chapterId));
    }

    /// <summary>空列补默认，保证下游拿到的永远是一份完整可用的参数。</summary>
    static GridMapChapterDef Normalize(GridMapChapterDef d)
    {
        if (d.questNodes < 2) d.questNodes = 12;
        if (d.battleRatio <= 0f) d.battleRatio = 0.35f;
        if (d.weatherBlock <= 0) d.weatherBlock = 4;
        if (d.encounterChance <= 0f) d.encounterChance = 0.10f;
        if (d.staminaBudget <= 0) d.staminaBudget = 300;
        if (d.walkablePercent <= 0) d.walkablePercent = 24;
        if (d.campCount <= 0) d.campCount = 5;
        if (d.portalSkipTail < 0) d.portalSkipTail = 1;
        if (d.regionCuts == null || d.regionCuts.Length < 2) d.regionCuts = DefaultRegionCuts;
        if (!HasPositive(d.weatherWeights)) d.weatherWeights = DefaultWeatherWeights;
        return d;
    }

    static bool HasPositive(int[] arr)
    {
        if (arr == null || arr.Length == 0) return false;
        for (int i = 0; i < arr.Length; i++) if (arr[i] > 0) return true;
        return false;
    }

    // ============================================================
    // 硬编码兜底（表缺失时；数值 = 2026-12-03 定稿，改数值请改表）
    // ============================================================

    static GridMapChapterDef Fallback(int chapterId)
    {
        var d = new GridMapChapterDef();
        d.chapterId = chapterId;
        d.name = "第" + chapterId + "章";
        d.regionCuts = DefaultRegionCuts;
        d.weatherWeights = DefaultWeatherWeights;
        d.walkablePercent = 24;

        switch (chapterId)
        {
            case 2: Set(d, 44, 38, 12, 0.35f, 4, 0.11f, 340, 5, 1); break;
            case 3: Set(d, 46, 40, 13, 0.36f, 4, 0.11f, 360, 5, 1); break;
            case 4: Set(d, 48, 42, 13, 0.36f, 5, 0.12f, 390, 5, 1); break;
            case 5: Set(d, 52, 44, 14, 0.37f, 5, 0.12f, 420, 6, 1); break;
            case 6: Set(d, 56, 48, 14, 0.37f, 5, 0.13f, 460, 6, 1); break;
            case 7: Set(d, 60, 50, 15, 0.38f, 5, 0.13f, 490, 6, 1); break;
            // 第 8 章（永霜雪境）：雪权重拉高，其余章不下雪
            case 8:
                Set(d, 64, 54, 16, 0.38f, 6, 0.14f, 530, 6, 0);
                d.weatherWeights = new[] { 45, 5, 25, 15, 10 };
                break;
            default: Set(d, 40, 34, 12, 0.35f, 4, 0.10f, 300, 5, 1); break;
        }
        return d;
    }

    static void Set(GridMapChapterDef d, int cols, int rows, int questNodes, float battleRatio,
        int weatherBlock, float encounterChance, int staminaBudget, int campCount, int portalSkipTail)
    {
        d.cols = cols;
        d.rows = rows;
        d.questNodes = questNodes;
        d.battleRatio = battleRatio;
        d.weatherBlock = weatherBlock;
        d.encounterChance = encounterChance;
        d.staminaBudget = staminaBudget;
        d.campCount = campCount;
        d.portalSkipTail = portalSkipTail;
    }

    // ============================================================
    // 解析小工具
    // ============================================================

    static string Col(string[] c, int i) => c != null && i < c.Length ? (c[i] ?? "").Trim() : "";

    static int Int(string[] c, int i, int def)
    {
        string s = Col(c, i);
        if (string.IsNullOrEmpty(s)) return def;
        return GameTableCsv.TryInt(s, out int v) ? v : def;
    }

    static float Float(string[] c, int i, float def)
    {
        string s = Col(c, i);
        if (string.IsNullOrEmpty(s)) return def;
        return GameTableCsv.TryFloat(s, out float v) ? v : def;
    }

    /// <summary>分区切割点：支持 "0;0.25;0.5;0.7;0.9;1" 与逗号两种写法。</summary>
    static float[] ParseCuts(string raw)
    {
        if (string.IsNullOrEmpty(raw)) return DefaultRegionCuts;
        var parts = raw.Split(';', ',');
        var list = new List<float>(parts.Length);
        for (int i = 0; i < parts.Length; i++)
        {
            if (GameTableCsv.TryFloat(parts[i].Trim(), out float v)) list.Add(Mathf.Clamp01(v));
        }
        if (list.Count < 2) return DefaultRegionCuts;
        list.Sort();
        list[0] = 0f;
        list[list.Count - 1] = 1f;
        return list.ToArray();
    }

    /// <summary>定长整型列表：支持 "55;23;0;15;7" 与逗号两种写法；不足补 0。</summary>
    static int[] ParseInts(string raw, int len)
    {
        var arr = new int[len];
        if (string.IsNullOrEmpty(raw)) return arr;
        var parts = raw.Split(';', ',');
        for (int i = 0; i < parts.Length && i < len; i++)
        {
            if (GameTableCsv.TryInt(parts[i].Trim(), out int v)) arr[i] = Mathf.Max(0, v);
        }
        return arr;
    }
}
