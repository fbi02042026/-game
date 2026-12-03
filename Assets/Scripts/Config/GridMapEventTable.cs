using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 格子地图「事件 / 剧情」内容表（2026-12-03 主人拍板：剧情和事件不许写死在代码里）。
/// ------------------------------------------------------------------
/// 真源：<c>Assets/Data/Source/Tables/grid_map_event.csv</c> → <c>Resources/Data/Tables/grid_map_event.bytes</c>。
/// 一行 = 一条可以落在格子上的内容（剧情点 / 随机事件）。
///
/// 列：
///   id          唯一 id（日志与后续剧情系统引用用）
///   kind        落在哪种格子上（story / event）
///   chapterMin  生效起始章（含）
///   chapterMax  生效结束章（含）
///   regions     允许出现在哪些区，分号分隔（空 = 全区）
///   weight      同格同章同区里的抽取权重
///   title       弹窗标题
///   body        弹窗正文（一句话；别写 ASCII 逗号，或用引号包住整列）
///   icon        图标名（UI/Art/格子地图/ 下的文件名，不含扩展名；空 = 用格子类型默认图）
///
/// 用法：生成期 <see cref="GridMapDefs"/> 给每个 Story/Event 格掷一条，把行序号（slot）写进
/// <c>GridCell.contentId</c>；点格子时 <see cref="BySlot"/> 取回同一行 —— 同 seed 同内容，
/// 以后接 StoryDirector 也只需读 contentId，不用改表结构。
///
/// 🔴 表缺失 / 没匹配行 → 回退 <see cref="GridMapEventNotice"/> 里按格子类型的默认文案，不弹空窗。
/// </summary>
public class GridMapEventDef
{
    /// <summary>行序号（1 起；0 = 未指定内容）。写进 GridCell.contentId。</summary>
    public int slot;
    public string id;
    public GridCellKind kind;
    public int chapterMin;
    public int chapterMax;
    public int[] regions;
    public int weight;
    public string title;
    public string body;
    public string icon;

    public bool Matches(GridCellKind k, int chapter, int region)
    {
        if (k != kind) return false;
        if (chapter < chapterMin || chapter > chapterMax) return false;
        if (regions == null || regions.Length == 0) return true;
        for (int i = 0; i < regions.Length; i++) if (regions[i] == region) return true;
        return false;
    }
}

public static class GridMapEventTable
{
    static readonly List<GridMapEventDef> _rows = new List<GridMapEventDef>();
    static bool _loaded;

    public static bool HasData => _loaded && _rows.Count > 0;
    public static int Count { get { EnsureLoaded(); return _rows.Count; } }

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

        var lines = GameTableCsv.ParseRows(GameTableStore.LoadText(ContentPaths.Data.GridMapEvent));
        for (int i = 1; i < lines.Count; i++)
        {
            var c = lines[i];
            if (c == null || c.Length < 2) continue;
            string id = Col(c, 0);
            if (string.IsNullOrEmpty(id)) continue;

            GridCellKind kind;
            if (!TryKind(Col(c, 1), out kind)) continue;
            if (kind != GridCellKind.Story && kind != GridCellKind.Event)
            {
                Debug.LogError("[GridMapEvent] 只支持 story / event 两类：" + id);
                continue;
            }

            var def = new GridMapEventDef();
            def.id = id;
            def.kind = kind;
            def.chapterMin = Int(c, 2, 1);
            def.chapterMax = Int(c, 3, 99);
            def.regions = IntList(Col(c, 4));
            def.weight = Mathf.Max(1, Int(c, 5, 1));
            def.title = Col(c, 6);
            def.body = Col(c, 7);
            def.icon = Col(c, 8);
            def.slot = _rows.Count + 1;
            if (string.IsNullOrEmpty(def.title) || string.IsNullOrEmpty(def.body))
            {
                Debug.LogError("[GridMapEvent] 缺 title/body：" + id);
                continue;
            }
            _rows.Add(def);
        }
        if (_rows.Count > 0) Debug.Log($"[GridMapEvent] 已加载 {_rows.Count} 条内容");
    }

    /// <summary>按 contentId 取回内容（1 起；越界 / 0 → null）。</summary>
    public static GridMapEventDef BySlot(int slot)
    {
        EnsureLoaded();
        if (slot <= 0 || slot > _rows.Count) return null;
        return _rows[slot - 1];
    }

    /// <summary>
    /// 掷一条符合「格子类型 + 章节 + 区」的内容；没有匹配 → null（调用方回退默认文案）。
    /// 权重按行内 weight 累加，同权重下先表先得，保证同 seed 可复现。
    /// </summary>
    public static GridMapEventDef Pick(GridCellKind kind, int chapter, int region, System.Random rnd)
    {
        EnsureLoaded();
        if (_rows.Count == 0) return null;

        int sum = 0;
        for (int i = 0; i < _rows.Count; i++)
            if (_rows[i].Matches(kind, chapter, region)) sum += _rows[i].weight;
        if (sum <= 0) return null;

        int roll = rnd != null ? rnd.Next(sum) : 0;
        int acc = 0;
        for (int i = 0; i < _rows.Count; i++)
        {
            var r = _rows[i];
            if (!r.Matches(kind, chapter, region)) continue;
            acc += r.weight;
            if (roll < acc) return r;
        }
        return null;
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

    static int[] IntList(string raw)
    {
        if (string.IsNullOrEmpty(raw)) return new int[0];
        var parts = raw.Split(';', ',');
        var list = new List<int>(parts.Length);
        for (int i = 0; i < parts.Length; i++)
            if (GameTableCsv.TryInt(parts[i].Trim(), out int v)) list.Add(v);
        return list.ToArray();
    }

    static bool TryKind(string raw, out GridCellKind kind)
    {
        kind = GridCellKind.Event;
        switch ((raw ?? "").Trim().ToLowerInvariant())
        {
            case "story": kind = GridCellKind.Story; return true;
            case "event": kind = GridCellKind.Event; return true;
            default:
                Debug.LogError("[GridMapEvent] 未知类型（只支持 story / event）：" + raw);
                return false;
        }
    }
}
