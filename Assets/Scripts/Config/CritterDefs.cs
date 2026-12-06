using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 格子地图「小生物装饰 + 宝箱效果」素材事实与出场表（2026-12-03 主人给的 CritterFrames 帧图）。
/// <para>· 素材在 Resources/Art/CritterFrames/（已从 Assets/Art 整体移入，guid 不变；
///   textureType=Default → 走 Resources.Load&lt;Texture2D&gt; + Sprite.Create 缓存，
///   与 EquipIcons / ItemDefs 同口径，不改 488 张 meta）；</para>
/// <para>· 本轮用主人新批 16 只（8 中文地区 × 2 只，264 帧，12fps，单前缀一段循环）：
///   地区文件夹与 8 章主题一一对应——亡灵→墓园、冰川→冰川、森林→森林、洞穴→洞穴、
///   海岸→海岸、熔岩→熔岩、田野→草原、雨林→雨林，"兔子不进墓地"由表结构天然保证；</para>
/// <para>· 旧批 8 组（Bird/Butterfly/Cat/Chest/Fairy/Fox/Rabbit/Sheep/Slime）素材保留，
///   Chest 四色宝箱帧继续用（开箱效果），其余生物不进出场表；</para>
/// <para>· 出场配置填 Assets/Data/Source/Tables/critter_spawn.csv（chapter,critter,weight），
///   经 Tools/sync_table_bytes.py 同步成 bytes 后由 GameTableStore 按路径加载；</para>
/// <para>· 图源统一朝左：渲染层用 flipX 镜像出"左右都有"（主人 2026-12-03 要求方向别全一致）；</para>
/// <para>🔴 本类只管「素材事实 + 表 + 按章掷点」，不碰地图渲染与运行时状态。</para>
/// </summary>
public static class CritterDefs
{
    /// <summary>帧图根目录（Resources 相对路径）。</summary>
    const string RootDir = "Art/CritterFrames/";

    /// <summary>新批 16 只统一 12fps（主人切图口径）；逃跑帧率加倍扑腾。</summary>
    public const float IdleFps = 12f;
    public const float FleeFps = 22f;
    /// <summary>宝箱摇晃 / 开启动画帧率（慢摇有分量感，开启干脆利落）。</summary>
    public const float ChestShakeFps = 3f;
    public const float ChestOpenFps = 10f;

    /// <summary>生物显示高基准：占格子三分之一（菱形 242×200 → 高约 66）。</summary>
    public const float CritterHeightPx = 66f;
    /// <summary>超宽限幅（蝙蝠 387×206 展翼、蜥蜴 342×219）：宽超过 96 按宽反缩，免得横霸一格。</summary>
    public const float CritterMaxWidthPx = 96f;

    /// <summary>宝箱四色资源前缀（chest_{color}_{state}_{NN}，旧批 Chest 文件夹），按区越深越贵重：棕→蓝→紫→红。</summary>
    public static readonly string[] ChestColors = { "brown", "blue", "purple", "red" };
    public const int ChestShakeFrames = 8;
    public const int ChestOpenFrames = 8;
    /// <summary>宝箱显示高（px）：比事件图标大一档，读作"地上有只箱子"。</summary>
    public const float ChestHeightPx = 118f;
    /// <summary>
    /// 【2026-12-06 主人「宝箱什么的也一起放大，跟营地一样大」】宝箱专用宽度上限，
    /// 与 GridMapTile.IconMaxWidth 同值。原来宝箱误用 CritterMaxWidthPx=96 被反缩到 96×88，
    /// 比营地小一截；放宽到 142 后帧图 304×279 按 118 高得 128.6 宽，不再被压。
    /// 小生物仍走 CritterMaxWidthPx=96，不受影响。
    /// </summary>
    public const float ChestMaxWidthPx = 142f;

    /// <summary>
    /// 一种小生物的素材事实。
    /// hover = 悬浮类（幽灵/蝙蝠/火焰精灵）：枢轴在身体中点；其余底边落地（画布底 8px 余量）。
    /// </summary>
    public struct Def
    {
        public string id;      // 表 critter 列的值（= 帧文件前缀）
        public string folder;  // Resources 子目录（中文地区名，与 StageIcons 8 地区同名）
        public string prefix;  // 帧文件名前缀（prefix_00..）
        public int frames;     // 待机循环帧数（缺帧加载时 LogError 一次）
        public bool hover;     // 悬浮类：枢轴身体中点，落地类：底 8px 落格心

        public Def(string id, string folder, string prefix, int frames, bool hover)
        {
            this.id = id;
            this.folder = folder;
            this.prefix = prefix;
            this.frames = frames;
            this.hover = hover;
        }
    }

    /// <summary>
    /// 本轮在用的 16 只（帧数 = 2026-12-03 实测文件数；悬停三只按主人交接口径：幽灵/蝙蝠/火焰精灵）。
    /// 旧批 Bird/Butterfly/Cat/Fairy/Fox/Rabbit/Sheep/Slime 不进本表（素材保留），Fox/Rabbit 与新批同名但路径不同。
    /// </summary>
    public static readonly Def[] All =
    {
        new Def("ghost",    "亡灵", "ghost",    16, true),
        new Def("dragon",   "亡灵", "dragon",   24, false),
        new Def("fox",      "冰川", "fox",      16, false),
        new Def("penguin",  "冰川", "penguin",  16, false),
        new Def("leaf",     "森林", "leaf",     16, false),
        new Def("squirrel", "森林", "squirrel", 16, false),
        new Def("bat",      "洞穴", "bat",      16, true),
        new Def("mole",     "洞穴", "mole",     16, false),
        new Def("crab",     "海岸", "crab",     16, false),
        new Def("otter",    "海岸", "otter",    16, false),
        new Def("flame",    "熔岩", "flame",    16, true),
        new Def("lizard",   "熔岩", "lizard",   16, false),
        new Def("rabbit",   "田野", "rabbit",   16, false),
        new Def("sheep",    "田野", "sheep",    16, false),
        new Def("frog",     "雨林", "frog",     16, false),
        new Def("toucan",   "雨林", "toucan",   16, false),
    };

    static Def Find(string id)
    {
        for (int i = 0; i < All.Length; i++)
            if (All[i].id == id) return All[i];
        return default(Def);
    }

    /// <summary>是否悬浮类（枢轴计算用）；id 不存在 → false。</summary>
    public static bool IsHover(string id)
    {
        Def d = Find(id);
        return d.id != null && d.hover;
    }

    // ─────────────────────────────────────────────────────────────
    // 帧加载（Texture2D → Sprite.Create，全缓存；缺帧 LogError 可见，播到哪算哪）
    // ─────────────────────────────────────────────────────────────

    static readonly Dictionary<string, Sprite[]> _spriteCache = new Dictionary<string, Sprite[]>();

    static Sprite[] LoadFrames(string dir, string prefix, int count)
    {
        string key = dir + "/" + prefix;
        Sprite[] hit;
        if (_spriteCache.TryGetValue(key, out hit)) return hit;

        var list = new List<Sprite>(count);
        for (int i = 0; i < count; i++)
        {
            string path = RootDir + dir + "/" + prefix + "_" + i.ToString("00");
            Texture2D tex = Resources.Load<Texture2D>(path);
            if (tex == null)
            {
                Debug.LogError("[CritterDefs] 缺帧: Resources/" + path);
                break;   // 缺帧不静默：LogError 后按已加载的帧数播
            }
            list.Add(Sprite.Create(tex, new Rect(0f, 0f, tex.width, tex.height),
                new Vector2(0.5f, 0.5f), 100f));
        }
        if (list.Count == 0) return null;   // 整组缺失（第一帧就缺）→ 不显示
        Sprite[] arr = list.ToArray();
        _spriteCache[key] = arr;
        return arr;
    }

    /// <summary>小生物待机循环帧（缓存；id 不存在 / 整组缺图 → null，调用方不建实体）。</summary>
    public static Sprite[] LoadIdle(string id)
    {
        Def d = Find(id);
        if (d.id == null)
        {
            Debug.LogError("[CritterDefs] 出场表里配了未知生物 id: " + id);
            return null;
        }
        return LoadFrames(d.folder, d.prefix, d.frames);
    }

    /// <summary>宝箱三套帧之一：state = closed(1帧) / shake(8帧) / open(8帧)。缓存（旧批 Chest 文件夹）。</summary>
    public static Sprite[] LoadChestFrames(string color, string state)
    {
        int n = state == "closed" ? 1 : state == "shake" ? ChestShakeFrames : ChestOpenFrames;
        return LoadFrames("Chest", "chest_" + color + "_" + state, n);
    }

    // ─────────────────────────────────────────────────────────────
    // 出场表（critter_spawn.csv → bytes，照 ChapterThemeMapTable 范式）
    // ─────────────────────────────────────────────────────────────

    struct SpawnRow
    {
        public int chapter;
        public string critter;
        public int weight;
    }

    static readonly List<SpawnRow> _spawnRows = new List<SpawnRow>();
    static bool _tableLoaded;

    static void EnsureTable()
    {
        if (_tableLoaded) return;
        _tableLoaded = true;

        string raw = GameTableStore.LoadText(ContentPaths.Data.CritterSpawn);
        if (string.IsNullOrEmpty(raw))
        {
            Debug.LogError("[CritterDefs] 出场表缺失: " + ContentPaths.Data.CritterSpawn);
            return;
        }
        var lines = GameTableCsv.ParseRows(raw);
        for (int i = 1; i < lines.Count; i++)   // [0] 是列头
        {
            var c = lines[i];
            if (c.Length < 3) continue;
            int ch, w;
            if (!GameTableCsv.TryInt(c[0], out ch)) continue;
            if (!GameTableCsv.TryInt(c[2], out w)) continue;
            if (w <= 0 || string.IsNullOrEmpty(c[1])) continue;
            _spawnRows.Add(new SpawnRow { chapter = ch, critter = c[1].Trim(), weight = w });
        }
        Debug.Log("[CritterDefs] 出场表已加载 " + _spawnRows.Count + " 条");
    }

    /// <summary>
    /// 按章权重掷一种生物（同 seed 同图同结果）。
    /// 该章没配 / 表缺失 → 返回 null = 这一格不出生物（生态边界，不硬塞）。
    /// </summary>
    public static string PickCritter(int chapter, System.Random rnd)
    {
        EnsureTable();
        if (rnd == null || _spawnRows.Count == 0) return null;

        int total = 0;
        for (int i = 0; i < _spawnRows.Count; i++)
            if (_spawnRows[i].chapter == chapter) total += _spawnRows[i].weight;
        if (total <= 0) return null;

        int roll = rnd.Next(total);
        for (int i = 0; i < _spawnRows.Count; i++)
        {
            if (_spawnRows[i].chapter != chapter) continue;
            roll -= _spawnRows[i].weight;
            if (roll < 0) return _spawnRows[i].critter;
        }
        return null;
    }
}
