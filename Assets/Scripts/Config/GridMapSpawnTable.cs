using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 格子地图「撒点规则」表（2026-12-03 主人拍板：事件 / 剧情 / 宝箱这些不许写死在代码里）。
/// ------------------------------------------------------------------
/// 三张表合一，全部由 <c>Assets/Data/Source/Tables/</c> 下的 CSV 驱动：
///
/// ① <b>grid_map_point.csv</b> —— 撒点配额（一行 = 一类格子）
///      kind      GridCellKind 名字（story/shop/rest/chest/event/gamble/spot）
///      perCells  数量公式：area / perCells（area = cols×rows）；0 = 不用公式
///      min,max   公式结果夹取区间
///      fixed     固定数量（填了就无视公式）
///      regions   允许落在哪些区，分号分隔（空 = 全区）
///      spacing   同类最小曼哈顿间距（0 = 不限制）
///
/// ② <b>grid_map_region.csv</b> —— 每区战斗格权重 / 精英率（一行 = 一区）
///      region        区序号（0 起）
///      battleWeight  战斗格配额权重
///      eliteChance   该区战斗格里出精英的概率
///
/// ③ <b>grid_map_deadend.csv</b> —— 死胡同末端奖励（一行 = 一个「区 × 类型 × 权重」）
///      region  区序号
///      kind    GridCellKind 名字
///      weight  权重（同区内按权重掷，权重越大越常见）
///
/// 🔴 表缺失 / 该 kind 没行 → 各自回退 2026-12-03 定稿硬编码，生成器无感。
/// </summary>
public class GridMapPointRule
{
    public GridCellKind kind;
    /// <summary>数量公式分母：area / perCells；0 = 不用公式。</summary>
    public int perCells;
    public int minCount;
    public int maxCount;
    /// <summary>固定数量（> 0 时优先于公式）。</summary>
    public int fixedCount;
    /// <summary>允许区（空 = 全区）。</summary>
    public int[] regions;
    /// <summary>同类最小曼哈顿间距。</summary>
    public int spacing;

    public int CountFor(int area)
    {
        if (fixedCount > 0) return fixedCount;
        if (perCells <= 0) return 0;
        int v = area / perCells;
        if (maxCount > 0) v = Mathf.Min(v, maxCount);
        if (minCount > 0) v = Mathf.Max(v, minCount);
        return v;
    }
}

public class GridMapRegionRule
{
    public int region;
    public float battleWeight;
    public float eliteChance;
}

public class GridMapDeadEndRule
{
    public int region;
    public GridCellKind kind;
    public int weight;
}

public static class GridMapSpawnTable
{
    static readonly List<GridMapPointRule> _points = new List<GridMapPointRule>();
    static readonly List<GridMapRegionRule> _regions = new List<GridMapRegionRule>();
    static readonly List<GridMapDeadEndRule> _deadEnds = new List<GridMapDeadEndRule>();
    static bool _loaded;

    public static bool HasData => _loaded && _points.Count > 0;

    /// <summary>撒点配额规则（按表内顺序；缺表时是硬编码兜底）。</summary>
    public static List<GridMapPointRule> Points { get { EnsureLoaded(); return _points; } }

    public static void Reload()
    {
        _loaded = false;
        _points.Clear();
        _regions.Clear();
        _deadEnds.Clear();
        EnsureLoaded();
    }

    public static void EnsureLoaded()
    {
        if (_loaded) return;
        _loaded = true;

        LoadPoints();
        LoadRegions();
        LoadDeadEnds();

        if (_points.Count == 0) _points.AddRange(FallbackPoints());
        if (_regions.Count == 0) _regions.AddRange(FallbackRegions());
        if (_deadEnds.Count == 0) _deadEnds.AddRange(FallbackDeadEnds());
    }

    // ============================================================
    // ① 撒点配额
    // ============================================================

    static void LoadPoints()
    {
        var lines = GameTableCsv.ParseRows(GameTableStore.LoadText(ContentPaths.Data.GridMapPoint));
        for (int i = 1; i < lines.Count; i++)
        {
            var c = lines[i];
            if (c == null || c.Length < 1) continue;
            GridCellKind kind;
            if (!TryKind(Col(c, 0), out kind)) continue;

            var r = new GridMapPointRule();
            r.kind = kind;
            r.perCells = Int(c, 1, 0);
            r.minCount = Int(c, 2, 0);
            r.maxCount = Int(c, 3, 0);
            r.fixedCount = Int(c, 4, 0);
            r.regions = IntList(Col(c, 5));
            r.spacing = Int(c, 6, 0);
            if (r.perCells <= 0 && r.fixedCount <= 0) continue;
            _points.Add(r);
        }
        if (_points.Count > 0) Debug.Log($"[GridMapSpawn] 撒点规则 {_points.Count} 条");
    }

    // ============================================================
    // ② 分区战斗权重
    // ============================================================

    static void LoadRegions()
    {
        var lines = GameTableCsv.ParseRows(GameTableStore.LoadText(ContentPaths.Data.GridMapRegion));
        for (int i = 1; i < lines.Count; i++)
        {
            var c = lines[i];
            if (c == null || c.Length < 1) continue;
            if (!GameTableCsv.TryInt(Col(c, 0), out int region)) continue;
            var r = new GridMapRegionRule();
            r.region = region;
            r.battleWeight = Float(c, 1, 0f);
            r.eliteChance = Float(c, 2, 0f);
            _regions.Add(r);
        }
        if (_regions.Count > 0) Debug.Log($"[GridMapSpawn] 分区权重 {_regions.Count} 条");
    }

    /// <summary>取某区的战斗权重 / 精英率；表里没这区 → 用默认区列表同序号，再没有就 0。</summary>
    public static void GetRegion(int region, out float battleWeight, out float eliteChance)
    {
        EnsureLoaded();
        for (int i = 0; i < _regions.Count; i++)
        {
            if (_regions[i].region != region) continue;
            battleWeight = _regions[i].battleWeight;
            eliteChance = _regions[i].eliteChance;
            return;
        }
        battleWeight = 0f;
        eliteChance = 0f;
    }

    // ============================================================
    // ③ 死胡同奖励
    // ============================================================

    static void LoadDeadEnds()
    {
        var lines = GameTableCsv.ParseRows(GameTableStore.LoadText(ContentPaths.Data.GridMapDeadEnd));
        for (int i = 1; i < lines.Count; i++)
        {
            var c = lines[i];
            if (c == null || c.Length < 2) continue;
            if (!GameTableCsv.TryInt(Col(c, 0), out int region)) continue;
            GridCellKind kind;
            if (!TryKind(Col(c, 1), out kind)) continue;
            int w = Int(c, 2, 0);
            if (w <= 0) continue;
            var r = new GridMapDeadEndRule();
            r.region = region;
            r.kind = kind;
            r.weight = w;
            _deadEnds.Add(r);
        }
        if (_deadEnds.Count > 0) Debug.Log($"[GridMapSpawn] 死胡同奖励 {_deadEnds.Count} 条");
    }

    /// <summary>按区掷死胡同奖励类型；该区没配 → 回退 Chest（与旧兜底一致，绝不空）。</summary>
    public static GridCellKind PickDeadEnd(int region, System.Random rnd)
    {
        EnsureLoaded();
        int sum = 0;
        for (int i = 0; i < _deadEnds.Count; i++)
            if (_deadEnds[i].region == region) sum += _deadEnds[i].weight;
        if (sum <= 0) return GridCellKind.Chest;

        int roll = rnd.Next(sum);
        int acc = 0;
        for (int i = 0; i < _deadEnds.Count; i++)
        {
            var r = _deadEnds[i];
            if (r.region != region) continue;
            acc += r.weight;
            if (roll < acc) return r.kind;
        }
        return GridCellKind.Chest;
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

    static int[] IntList(string raw)
    {
        if (string.IsNullOrEmpty(raw)) return new int[0];
        var parts = raw.Split(';', ',');
        var list = new List<int>(parts.Length);
        for (int i = 0; i < parts.Length; i++)
            if (GameTableCsv.TryInt(parts[i].Trim(), out int v)) list.Add(v);
        return list.ToArray();
    }

    /// <summary>表里用 kind 名字（story/shop/…）而不是数字，改表时不容易错位。</summary>
    static bool TryKind(string raw, out GridCellKind kind)
    {
        kind = GridCellKind.Walkable;
        if (string.IsNullOrEmpty(raw)) return false;
        // 允许写数字（兼容老习惯）
        if (GameTableCsv.TryInt(raw, out int num))
        {
            if (num < 0 || num > (int)GridCellKind.SideQuest) return false;
            kind = (GridCellKind)num;
            return true;
        }
        switch (raw.Trim().ToLowerInvariant())
        {
            case "walkable": kind = GridCellKind.Walkable; return true;
            case "battleoptional": case "battle_optional": kind = GridCellKind.BattleOptional; return true;
            case "battlerequired": case "battle_required": kind = GridCellKind.BattleRequired; return true;
            case "elite": kind = GridCellKind.Elite; return true;
            case "boss": kind = GridCellKind.Boss; return true;
            case "shop": kind = GridCellKind.Shop; return true;
            case "rest": kind = GridCellKind.Rest; return true;
            case "camp": kind = GridCellKind.Camp; return true;
            case "portal": kind = GridCellKind.Portal; return true;
            case "story": kind = GridCellKind.Story; return true;
            case "event": kind = GridCellKind.Event; return true;
            case "chest": kind = GridCellKind.Chest; return true;
            case "gamble": kind = GridCellKind.Gamble; return true;
            case "corrupt": kind = GridCellKind.Corrupt; return true;
            case "spot": kind = GridCellKind.Spot; return true;
            case "sidequest": kind = GridCellKind.SideQuest; return true;
            default:
                Debug.LogError("[GridMapSpawn] 未知格子类型：" + raw);
                return false;
        }
    }

    // ============================================================
    // 硬编码兜底（表缺失时；数值 = 2026-12-03 定稿，改数值请改表）
    // ============================================================

    static IEnumerable<GridMapPointRule> FallbackPoints()
    {
        yield return Rule(GridCellKind.Story, 270, 2, 6, 1, 2, 3);
        yield return Rule(GridCellKind.Shop, 340, 1, 7, 1, 2, 3);
        yield return Rule(GridCellKind.Rest, 230, 2, 8, 0, 1, 2, 3);
        yield return Rule(GridCellKind.Chest, 140, 2, 10, 0, 1, 2, 3);
        yield return Rule(GridCellKind.Event, 150, 2, 10, 0, 1, 2, 3, 4);
        yield return Rule(GridCellKind.Gamble, 340, 1, 5, 2, 3);
        yield return Rule(GridCellKind.Spot, 90, 12, 22, 0, 1, 2, 3, 4);
        yield return Rule(GridCellKind.SideQuest, 200, 3, 8, 0, 1, 2, 3, 4);
    }

    static GridMapPointRule Rule(GridCellKind kind, int perCells, int min, int max, params int[] regions)
    {
        var r = new GridMapPointRule();
        r.kind = kind;
        r.perCells = perCells;
        r.minCount = min;
        r.maxCount = max;
        r.regions = regions;
        r.spacing = 3;
        return r;
    }

    static IEnumerable<GridMapRegionRule> FallbackRegions()
    {
        float[] w = { 0.24f, 0.32f, 0.36f, 0.40f, 0.20f };
        float[] e = { 0f, 0.08f, 0.15f, 0.22f, 0.28f };
        for (int i = 0; i < w.Length; i++)
        {
            var r = new GridMapRegionRule();
            r.region = i;
            r.battleWeight = w[i];
            r.eliteChance = e[i];
            yield return r;
        }
    }

    static IEnumerable<GridMapDeadEndRule> FallbackDeadEnds()
    {
        // 0 起始营地：轻奖励；1 林地；2 裂谷；3 遗迹最肥；4 Boss 门兜底箱子
        yield return Dead(0, GridCellKind.Chest, 55);
        yield return Dead(0, GridCellKind.Event, 25);
        yield return Dead(0, GridCellKind.Rest, 20);

        yield return Dead(1, GridCellKind.Chest, 40);
        yield return Dead(1, GridCellKind.Event, 25);
        yield return Dead(1, GridCellKind.Elite, 20);
        yield return Dead(1, GridCellKind.Gamble, 15);

        yield return Dead(2, GridCellKind.Chest, 35);
        yield return Dead(2, GridCellKind.Elite, 30);
        yield return Dead(2, GridCellKind.Gamble, 20);
        yield return Dead(2, GridCellKind.Event, 15);

        yield return Dead(3, GridCellKind.Chest, 30);
        yield return Dead(3, GridCellKind.Elite, 35);
        yield return Dead(3, GridCellKind.Shop, 20);
        yield return Dead(3, GridCellKind.Gamble, 15);

        yield return Dead(4, GridCellKind.Chest, 100);
    }

    static GridMapDeadEndRule Dead(int region, GridCellKind kind, int weight)
    {
        var r = new GridMapDeadEndRule();
        r.region = region;
        r.kind = kind;
        r.weight = weight;
        return r;
    }
}
