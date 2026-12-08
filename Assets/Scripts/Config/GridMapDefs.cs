using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 格子地图的数据定义与生成器（第一章起）。
///
/// 设计口径（主人 2026-12-01 拍板，详见 Docs/《格子地图玩法》_待办任务清单.md）：
/// - 一章 = 一张开放格子图，规模走 <see cref="SpecOf"/>，第一章 40×34≈1360 格，越往后越大；
/// - 锚点钉死不随机：起点=底行中间、Boss=顶行中间、营地=起点 + 1/3 + 2/3 处；
/// - 任务链按地图分区与剧情编排，不受原 10 关结构约束；
/// - 战斗格占 30–40%，普通格是大头；普通怪不显示、走格随机遇（本文件只提供概率，不掷）；
/// - 迷雾/昼夜只影响表现，不进通行判定（本文件不掺和）。
///
/// 🔴 只做数据与生成，不碰战斗、不碰 UI、不碰存档。
/// </summary>
public enum GridCellKind
{
    /// <summary>普通可行走格（走上去只扣体力，可能随机遇怪）</summary>
    Walkable = 0,
    /// <summary>可选战斗格（看得见，可绕开，打了有奖励）</summary>
    BattleOptional = 1,
    /// <summary>必要战斗格（任务链必经，打赢才放行）</summary>
    BattleRequired = 2,
    /// <summary>精英格（看得见，可绕，高奖励）</summary>
    Elite = 3,
    /// <summary>章节终点 Boss</summary>
    Boss = 4,
    /// <summary>商店</summary>
    Shop = 5,
    /// <summary>休息点（回少量体力）</summary>
    Rest = 6,
    /// <summary>营地（回满体力 + 存档 + 过夜）</summary>
    Camp = 7,
    /// <summary>传送点（已探索互跳）</summary>
    Portal = 8,
    /// <summary>剧情 / 任务节点</summary>
    Story = 9,
    /// <summary>随机事件</summary>
    Event = 10,
    /// <summary>宝箱</summary>
    Chest = 11,
    /// <summary>赌格</summary>
    Gamble = 12,
    /// <summary>被侵蚀的危险格</summary>
    Corrupt = 13,
    /// <summary>不可通行（水、悬崖、地图外）</summary>
    Blocked = 14,
    /// <summary>【2026-12-03 剑与远征2式探索】野外采集散点：踩上即得金币/体力补给，toast 照发不弹窗、不打断走位</summary>
    Spot = 15,
    /// <summary>【2026-12-05 支线】支线任务格：点击触发支线任务卡，完成给奖励</summary>
    SideQuest = 16,
    /// <summary>【2026-12-08 主人拍板】骰子抽奖点：踩上开抽奖弹窗，消耗抽奖币掷物资奖池（金币/体力/徽记/碎片/礼物/钻石/装备）</summary>
    Dice = 17,
}

/// <summary>格子天气（Clear/Rain/Snow 与项目已有 WeatherType 对齐，另加阴与雾）。</summary>
public enum GridWeather
{
    Clear = 0,
    Rain = 1,
    Snow = 2,
    /// <summary>阴天：纯氛围，无战斗影响</summary>
    Overcast = 3,
    /// <summary>雾：格子图视野半径 -1</summary>
    Fog = 4,
}

/// <summary>遮挡物种类（树/岩/水/崖）。🔴 只决定叠哪张遮挡图，绝不参与通行判定。</summary>
public enum GridBlockKind
{
    None = 0,
    Tree = 1,
    Rock = 2,
    Water = 3,
    Cliff = 4,
}

/// <summary>地面种类（BareEdge/StoneEdge 为草↔非草过渡块）。🔴 只决定铺哪张地面图。</summary>
public enum GridGroundKind
{
    Grass = 0,
    Bare = 1,
    Stone = 2,
    BareEdge = 3,
    StoneEdge = 4,
    Entry = 5,
    BossGate = 6,
    /// <summary>【2026-12-07 岛形轮廓】岛外格：渲染层整格跳过（露出章节背景），仍属 Blocked 不可进入。</summary>
    Void = 7,
}

/// <summary>地图上的一个格子。刻意做成 struct，120 格一张图不必担心分配。</summary>
public struct GridCell
{
    public GridCellKind kind;
    public GridWeather weather;
    /// <summary>遮挡物种类：只影响选图；通行仍只看 kind != Blocked。</summary>
    public GridBlockKind blockKind;
    /// <summary>地面种类：只影响选图；全部地面都可走。</summary>
    public GridGroundKind groundKind;
    /// <summary>玩家是否走过（用于"已探索"判定，迷雾渲染读它）</summary>
    public bool visited;
    /// <summary>是否已消耗：宝箱开了 / 可选战斗打完了 / 赌格玩过了 —— 重进不再给奖励</summary>
    public bool consumed;
    /// <summary>贴图变体序号（地面底块随机挑图用，纯表现）</summary>
    public byte variant;
    /// <summary>
    /// 【2026-12-08】装饰贴图变体（树/石/水的形态，纯表现）与地面 variant 拆开，
    /// 这样编辑器能把每个变体单独作为笔刷、地面与装饰可分别指定，不再共用一个序号被带着乱变。
    /// 程序生成时同步 variant 保持原表现；仅编辑器覆盖文件会写不同的值。
    /// </summary>
    public byte blockVariant;
    /// <summary>
    /// 【2026-12-03 剧情/事件数据化】本格绑定的内容行号（grid_map_event.csv 的 slot，1 起；0 = 未指定）。
    /// 🔴 只给 Story / Event 格用：点格子时按它取标题/正文/图标，以后接 StoryDirector 也读它。
    /// </summary>
    public byte contentId;
}

/// <summary>
/// 每章的规模参数。
/// 🔴 2026-12-03 主人拍板「章节不要写死」：真源已搬到 <c>Assets/Data/Source/Tables/grid_map.csv</c>，
///    本结构只是生成器读表后的快照，代码里不再有任何章节魔法数字。
/// </summary>
public struct ChapterGridSpec
{
    public int cols;
    public int rows;
    /// <summary>任务链节点数（含 Boss）</summary>
    public int questNodes;
    /// <summary>战斗格目标占比（0.30–0.40）</summary>
    public float battleRatio;
    /// <summary>天气块边长（3 = 3×3 一片同天气）</summary>
    public int weatherBlock;
    /// <summary>普通格基础遇敌概率（夜晚会乘系数，见 §2.7）</summary>
    public float encounterChance;
    /// <summary>起始探索体力（按玩家等级另算的部分由体力侧负责，这里只给基线）</summary>
    public int staminaBudget;
    /// <summary>可走格占全图百分比（24 = 只留主路 + 细支路）</summary>
    public int walkablePercent;
    /// <summary>营地数</summary>
    public int campCount;
    /// <summary>末尾几个营地不设传送点</summary>
    public int portalSkipTail;
    /// <summary>起点 / Boss 坐标（表里留空时 = 底行中间 / 顶行中间）</summary>
    public int startCol;
    public int startRow;
    public int bossCol;
    public int bossRow;
    /// <summary>分区切割点（长度 = 区数 + 1）</summary>
    public float[] regionCuts;
    /// <summary>天气权重 [晴, 雨, 雪, 阴, 雾]</summary>
    public int[] weatherWeights;
}

/// <summary>一张生成好的格子地图（纯数据，可序列化）。</summary>
public class GridMapData
{
    public int chapterId;
    public int seed;
    public int cols;
    public int rows;
    /// <summary>行优先：index = row * cols + col</summary>
    public GridCell[] cells;

    public int startCol;
    public int startRow;
    public int bossCol;
    public int bossRow;

    /// <summary>营地格索引（钉死：起点附近 + 1/3 + 2/3 处）</summary>
    public List<int> campIndices = new List<int>();
    /// <summary>传送点格索引</summary>
    public List<int> portalIndices = new List<int>();
    /// <summary>任务链节点格索引（按推进顺序，最后一个恒为 Boss）</summary>
    public List<int> questIndices = new List<int>();
    /// <summary>【2026-12-03】主路格索引（起点→Boss 有序）：必经门卫 / 铺土路 / 树石封路都读它。</summary>
    public List<int> mainPathIndices = new List<int>();
    /// <summary>【2026-12-04 B 方案】每格所属区号（-1 = 阻挡格）：按最近主路锚点的推进进度切五区，
    /// 盆地 / 小路 / 死胡同一律有区号；BuildRouteRegions 填格，任务配额等全读它。</summary>
    public int[] regionOfCell;
    /// <summary>【2026-12-03】岔路口暗示：路口格 → 进去能到的死胡同奖励格（平行表，保持数据可序列化）。</summary>
    public List<int> forkHintCells = new List<int>();
    public List<int> forkHintGoals = new List<int>();

    /// <summary>【2026-12-07 通道-广场】广场格索引（散布用：宝箱/精英/线索优先落在广场内）。</summary>
    public List<int> plazaIndices = new List<int>();
    /// <summary>【2026-12-07】每个广场中心的格索引（线索/解锁/提示挂这里）。</summary>
    public List<int> plazaCenters = new List<int>();
    /// <summary>【2026-12-07】通道格索引（窄路，两侧封树石）。</summary>
    public List<int> corridorIndices = new List<int>();

    /// <summary>这个格是不是"有东西的岔路口"；唯一查询出口，UI 画图标与点路口都走它。</summary>
    public bool TryForkHintGoal(int cellIndex, out int goalCellIndex)
    {
        for (int i = 0; i < forkHintCells.Count; i++)
        {
            if (forkHintCells[i] != cellIndex) continue;
            goalCellIndex = forkHintGoals[i];
            return true;
        }
        goalCellIndex = -1;
        return false;
    }

    /// <summary>【2026-12-03】反查：这个死胡同末端对应哪个路口暗示格（开箱后撤暗示用）。</summary>
    public bool TryForkCellOfGoal(int goalCellIndex, out int forkCellIndex)
    {
        for (int i = 0; i < forkHintGoals.Count; i++)
        {
            if (forkHintGoals[i] != goalCellIndex) continue;
            forkCellIndex = forkHintCells[i];
            return true;
        }
        forkCellIndex = -1;
        return false;
    }

    public int Index(int col, int row) => row * cols + col;
    public bool InBounds(int col, int row) => col >= 0 && col < cols && row >= 0 && row < rows;

    public GridCell Get(int col, int row)
    {
        if (!InBounds(col, row)) return new GridCell { kind = GridCellKind.Blocked };
        return cells[row * cols + col];
    }

    public void Set(int col, int row, GridCell cell)
    {
        if (!InBounds(col, row)) return;
        cells[row * cols + col] = cell;
    }

    /// <summary>
    /// 🔴 区域锁定判定钩子（由 GridMapRegionLock 注入）。生成期不注入=null，不影响生成；运行期注入后走位/A* 自动绕开锁区。</summary>
    public Func<int, int, bool> IsLocked { get; set; }

    /// <summary>能不能站上去。🔴 只认格子类型，不读迷雾/天气/遇敌概率。</summary>
    public bool CanEnter(int col, int row)
    {
        var k = Get(col, row).kind;
        if (k == GridCellKind.Blocked) return false;
        // 🔴 区域锁：生成期钩子为 null 不影响；运行期锁区不放行。
        if (IsLocked != null && IsLocked(col, row)) return false;
        return true;
    }
}

/// <summary>
/// 格子地图生成器：钉锚点 → 铺主通路 → 长分支 → 布任务链/营地/传送 → 填战斗格 → 撒天气。
/// 同一 (chapterId, seed) 永远产出完全一致的地图。
/// </summary>
public static partial class GridMapDefs
{
    /// <summary>格子边长（像素，UI 用；2 倍图 256）</summary>
    public const int CELL_SIZE = 120;

    /// <summary>
    /// 【2026-12-06 主人「地点不动、地点下方增加地块」】地图底部额外行数：
    /// 起点仍在配表原 rows-1（现相当于 rows-1-SpawnFootRows），其下方多出的行铺不规则平台，
    /// 补掉截图里出生点下方那片空。起点绝对位置 / 主路 / Boss 一律不动。
    /// </summary>
    const int SpawnFootRows = 4;

    /// <summary>四方向（上/下/左/右）</summary>
    public static readonly int[] DirCol = { 0, 0, -1, 1 };
    public static readonly int[] DirRow = { -1, 1, 0, 0 };

    /// <summary>
    /// 每章规模：**只查表**（<see cref="GridMapChapterTable"/> → grid_map.csv）。
    /// 🔴 2026-12-03 主人拍板「章节不要写死，以后只改数据就行」——原来的 8 章 switch 已整体搬进表，
    ///    这里不再出现任何章节号分支；表缺失时由表加载器回退定稿硬编码，生成器无感。
    /// </summary>
    public static ChapterGridSpec SpecOf(int chapterId)
    {
        var def = GridMapChapterTable.Get(chapterId);
        var s = new ChapterGridSpec();
        s.cols = def.cols;
        // 【2026-12-06 主人「地点不动、地点下方增加地块」】行数比配表多 SpawnFootRows 行，
        // 给起点下方留出不规则地块的绘制空间；startRow 仍取配表原值（= 原 rows-1），
        // 于是起点绝对位置不变，主路长度 / Boss(顶行0) / 任务链全部不受影响。
        s.rows = def.rows + SpawnFootRows;
        s.questNodes = def.questNodes;
        s.battleRatio = def.battleRatio;
        s.weatherBlock = def.weatherBlock;
        s.encounterChance = def.encounterChance;
        s.staminaBudget = def.staminaBudget;
        s.walkablePercent = def.walkablePercent;
        s.campCount = def.campCount;
        s.portalSkipTail = def.portalSkipTail;
        s.startCol = def.ResolvedStartCol;
        s.startRow = def.ResolvedStartRow;
        s.bossCol = def.ResolvedBossCol;
        s.bossRow = def.ResolvedBossRow;
        s.regionCuts = def.regionCuts;
        s.weatherWeights = def.weatherWeights;
        return s;
    }

    /// <summary>
    /// 生成一张章节地图。seed 相同则结果完全一致（可复现，便于验收与回放）。
    /// </summary>
    public static GridMapData Generate(int chapterId, int seed)
    {
        var spec = SpecOf(chapterId);
        var map = new GridMapData();
        map.chapterId = chapterId;
        map.seed = seed;
        map.cols = spec.cols;
        map.rows = spec.rows;
        map.cells = new GridCell[spec.cols * spec.rows];

        // 全部先铺成 Blocked，后面挖出通路
        for (int i = 0; i < map.cells.Length; i++)
        {
            map.cells[i].kind = GridCellKind.Blocked;
            map.cells[i].weather = GridWeather.Clear;
            map.cells[i].visited = false;
            map.cells[i].consumed = false;
            map.cells[i].variant = 0;
            map.cells[i].blockKind = GridBlockKind.None;
            map.cells[i].groundKind = GridGroundKind.Grass;
            map.cells[i].contentId = 0;
        }

        // 主随机流：章节号参与异或，避免每章同 seed 长一样
        var rnd = new System.Random(unchecked(seed * 397 ^ chapterId * 7919));

        // ── 1. 钉锚点（坐标可被章节表覆盖，留空才用默认：底行中间 → 顶行中间）──
        // 🔴 分区切割点也是每章数据（grid_map.csv 的 regionCuts 列），生成全程读 _regionCuts 快照，
        //    保证同一张图里「任务链配额 / 战斗格配额 / 死胡同类型」用的是同一套区。
        _regionCuts = spec.regionCuts != null && spec.regionCuts.Length >= 2
            ? spec.regionCuts : GridMapChapterTable.DefaultRegionCuts;
        map.startCol = Mathf.Clamp(spec.startCol, 0, spec.cols - 1);
        map.startRow = Mathf.Clamp(spec.startRow, 0, spec.rows - 1);
        map.bossCol = Mathf.Clamp(spec.bossCol, 0, spec.cols - 1);
        map.bossRow = Mathf.Clamp(spec.bossRow, 0, spec.rows - 1);

        // ── 2. 主通路：从起点向上游走，保证一定能到顶 ──
        var mainPath = CarveMainPath(map, rnd);
        // 【2026-12-03 主人拍板】主路进数据：必经怪 / 土路 / 树石走廊 / 罗盘都读同一份，不再靠猜
        map.mainPathIndices.Clear();
        map.mainPathIndices.AddRange(mainPath);
        // 【2026-12-07 v8】岛形向上收窄 + 行内空洞会让主线斜跳断链，先补接再往下生成。
        RepairMainPath(map, mainPath);

        // ── 3. 出生营地 5×5 方形空地（2026-12-04 主人反馈「初始区域只有这么小」）──
        // 主路只挖了 1 格宽，初始区域太小。先在起点挖一块 5×5 方形空地当"村庄"，
        // 让玩家出生就看见一片开阔地，而不是被岩壁围着的单格通道。
        CarveBaseCamp(map, map.startCol, map.startRow);

        // ── 4. 不规则矩形平台并集（§2 定稿形状）：脊柱 + 左右错落平台，块外 = VOID ──
        // 【2026-12-06 主人反馈「地图怎么又方方正正了，不是说了要不规则的 按区域制作的」】
        // 旧版细支路 + 3×3 空地交替挖，连片后整体轮廓又收成一个大方块；改为脊柱贯通 +
        // 左右交替错落的矩形平台并集，长短不一、位置错落，块外完全不渲染。
        CarvePlatforms(map, rnd, spec.cols * spec.rows * spec.walkablePercent / 100);
        // 【2026-12-06 主人「地点下方增加地块、不规则、别方方正正」】起点下方额外行铺错落平台：
        // 每行随机宽度 + 随机左右偏移，贴着底边连成锯齿状，不是整块方形。
        CarveSpawnFootprint(map, rnd);
        // 【2026-12-07 通道-广场】从主路分叉挖窄通道→3×3广场→串链→回路回主线（只第一章，只挖Blocked→Walkable）
        BuildPlazaNetwork(map, rnd);
        // 【2026-12-04 B 方案】切区：按主路路线分区（盆地、小路、死胡同都有区号）
        BuildRouteRegions(map);

        // ── 4. 把挖出来的格子先统一成 Walkable ──
        for (int i = 0; i < map.cells.Length; i++)
        {
            if (map.cells[i].kind == GridCellKind.Blocked) continue;
            map.cells[i].kind = GridCellKind.Walkable;
            map.cells[i].variant = (byte)rnd.Next(4);
        }

        // 【2026-12-07 主人参考图「路面之外密林封死，只留路和广场」】
        // 封路收口：非通行区 Walkable → Blocked+树石水崖 / 深处 Void。
        // 🔴 必须在撒战斗格/内容点之前：后续只挑 Walkable，内容自然全落在路/广场。
        ApplyIslandSqueeze(map);

        // ── 5. 先落锚点：任务链 / 营地 / 传送 ──
        // 🔴 2026-12-03 自检修正：PaintGround 原在锚点之前跑，那时的 questIndices/campIndices/portalIndices
        // 全是空的，keep[] 只保护了起点和 Boss，靠 ProtectMainlineGround 事后补救。
        // 现在锚点先落位，铺地形时一次就算对；铺完再 Protect 兜一次底。
        BuildQuestChain(map, mainPath, spec.questNodes);
        // 【2026-12-06 主人「让第一个出生区域就看到主线任务标志」】主线节点本体画金感叹号（Story 图标）：
        // 原来 questIndices 上的格只是 Walkable，没有任何图标，玩家只能靠罗盘找。
        // 现在整条链（Boss 除外）都是 Story 类型 → 全部显示主线图标；Boss 门保持自己的图标。
        for (int i = 0; i < map.questIndices.Count - 1; i++)
            PutPoint(map, map.questIndices[i], GridCellKind.Story);
        BuildCamps(map, mainPath, spec.campCount);
        BuildPortals(map, mainPath, spec.portalSkipTail);

        // ── 6. 铺地形表现（地面 + 遮挡，只影响选图，绝不进 CanEnter；算法见 GridMapDefs.Terrain.cs）──
        PaintGround(map, rnd);
        PaintBlocks(map, rnd);
        ProtectMainlineGround(map);
        // 【2026-12-03 主人拍板】主路铺裸土"路"、两侧 Blocked 强制树/石封成走廊（只改选图，不进 CanEnter）
        PaintMainRoad(map);
        PaintCorridorBlocks(map, rnd);

        // ── 7. 填战斗格（目标占比 30–40%，按 5 区加权，出生安全区与 Boss 门前留空）──
        FillBattleCells(map, rnd, spec.battleRatio);

        // ── 8. 撒剧情 / 商店 / 休息 / 宝箱 / 事件 / 赌格（按区分配额，不叠出生安全区）──
        SprinklePoints(map, rnd);
        // 【2026-12-03 主人拍板】死胡同按区分类型、绝不空；值钱死胡同口给可见暗示
        PlaceDeadEndRewards(map, rnd);
        // 【2026-12-07 通道-广场】每广场中心=支线线索格、内圈落 1 宝箱+1 精英（不覆盖已有内容）
        ApplyPlazaContent(map);
        // 【2026-12-03 剧情/事件数据化】给 Story / Event 格掷具体内容（grid_map_event.csv），
        // 行号写进 cell.contentId —— 以后加剧情 / 改文案只改表，UI 按 contentId 取文本与图标。
        AssignEventContent(map, rnd);
        BuildForkHints(map);
        // 【2026-12-08 主人「怎么没看到随机出现的金币道具」】金币道具（Spot）回归：
        // 出生点附近就有、离怪近的加档、BOSS/精英/宝箱附近不出现（规则见 ScatterExploreSpots）。
        // 图标（运行时星光）与踩格奖励（GrantSpotReward）都是现成实现，只把撒点调用接回来。
        ScatterExploreSpots(map, rnd);
        // 【2026-12-08 主人拍板】骰子抽奖点：每章 2 个（出生点 8~12 格 + 后半图各一），
        // 排在采集点之后跑：候选只收普通 Walkable 格，绝不覆盖已有内容/采集点。
        ScatterDiceCells(map, rnd);

        // ── 9. 天气按块刷（一片同天气，不逐格乱撒）──
        PaintWeather(map, rnd, spec.weatherBlock, spec.weatherWeights);

        // ── 10. 起点与 Boss 兜底矫正 ──
        ForceKind(map, map.startCol, map.startRow, GridCellKind.Walkable);
        // 【2026-12-04 主人反馈「初始区域只有这么小」】半径 3→5，出生区菱形 ~61 格，
        // 配合 CarvePlatforms 前的 CarveBaseCamp 5×5 方形空地，初始区域像个小村庄。
        OpenSpawnArea(map, map.startCol, map.startRow, 5);
        PlaceSpawnOutskirts(map, rnd);
        ForceKind(map, map.bossCol, map.bossRow, GridCellKind.Boss);
        if (!map.questIndices.Contains(map.Index(map.bossCol, map.bossRow)))
            map.questIndices.Add(map.Index(map.bossCol, map.bossRow));

        // 【2026-12-07 岛形轮廓】把岛外格收口成不渲染（只有第一章配了位图，其余章零行为变化）
        ApplyIslandOutline(map);
        // 【2026-12-07】探索区树石围栏 + 岛边缘石头/崖围合（只改 blockKind，不进 CanEnter）
        ApplyIslandDecor(map);

        // 生成后自检：遮挡覆盖率 / 地面合法值 / 草地占比 / 主线可达（不静默）
        ValidateTerrain(map);
        ValidateLayout(map);

        // 【2026-12-08】装饰变体默认跟地面变体同值 → 无编辑器文件时表现与改造前完全一致；
        // 有编辑器文件时 GridMapEditLoader.Apply 会按格覆盖本字段，实现地面/装饰分别选图。
        for (int i = 0; i < map.cells.Length; i++) map.cells[i].blockVariant = map.cells[i].variant;

        return map;
    }

    // ─────────────────────────────────────────────────────────────
    // 生成步骤
    // ─────────────────────────────────────────────────────────────

    /// <summary>
    /// 从起点向上游走挖出主通路：每行最多左右各 2 步再上升一格，到顶后横移到 Boss 列。
    /// 产出的是有序的格索引列表，后续任务链/营地都沿它取点。
    /// </summary>
    static List<int> CarveMainPath(GridMapData map, System.Random rnd)
    {
        var path = new List<int>(map.rows * 4);
        int col = map.startCol;
        int row = map.startRow;

        Carve(map, col, row);
        path.Add(map.Index(col, row));

        // 【2026-12-07 主人反馈「路线怎么都偏右、左边那么大区域是什么」】
        // 旧版每上行就朝 Boss 列靠拢 10%，主线被吸到右半边。改为 S 形贯穿全岛：
        // 起点→左→右→左→右→中→Boss，每段按行插值，左右两侧都有主路经过。
        if (HasOutline(map.chapterId))
        {
            int span = map.startRow - map.bossRow;
            const int SEG = 6;
            for (int seg = 1; seg <= SEG && span > 0; seg++)
            {
                int fromRow = map.startRow - Mathf.RoundToInt(span * (seg - 1) / (float)SEG);
                int toRow = map.startRow - Mathf.RoundToInt(span * seg / (float)SEG);
                int ilo, ihi;
                if (!IslandRowSpan(map.chapterId, toRow, map.cols, out ilo, out ihi)) continue;
                int target;
                // 【2026-12-07 主人反馈「不要全是左右的道，上下的也要有」】
                // 第 3 / 5 段保持当前列不动 → 各走出一条真正的竖向主干道；
                // 第 1/4 段扫左、第 2 段扫右，末段回 Boss，左右覆盖不变。
                if (seg == SEG) target = map.bossCol;                   // 末段对齐 Boss
                else if (seg == 3 || seg == 5) target = col;            // 竖路：本段不横移
                else if (seg == 2) target = ihi - 1;                    // 偏右
                else target = ilo + 1;                                  // seg1 / seg4 偏左
                target = Mathf.Clamp(target, Math.Max(1, ilo + 1), Math.Min(map.cols - 2, ihi - 1));

                int fromCol = col;
                for (int rr = fromRow - 1; rr >= toRow; rr--)
                {
                    if (rr < 0) break;
                    int l2, h2;
                    if (!IslandRowSpan(map.chapterId, rr, map.cols, out l2, out h2)) continue;
                    float t = (fromRow - rr) / (float)Mathf.Max(1, fromRow - toRow);
                    int tc = Mathf.RoundToInt(Mathf.Lerp(fromCol, target, t));
                    int nc = Mathf.Clamp(tc, Mathf.Max(1, l2 + 1), Mathf.Min(map.cols - 2, h2 - 1));
                    // 【断链修复】换到新行先落"上一行的列"这一格，保证与上一行首尾相连；
                    // 若不先落，直接横移到 nc 会斜跳一格，整条主线变一堆孤立点。
                    col = Mathf.Clamp(col, Mathf.Max(1, l2 + 1), Mathf.Min(map.cols - 2, h2 - 1));
                    Carve(map, col, rr);
                    path.Add(map.Index(col, rr));
                    while (col != nc)
                    {
                        col += col < nc ? 1 : -1;
                        Carve(map, col, rr);
                        path.Add(map.Index(col, rr));
                    }
                }
            }
        }
        else
        {
            while (row > map.bossRow)
            {
                int ilo = 0, ihi = map.cols - 1;
                IslandRowSpan(map.chapterId, row, map.cols, out ilo, out ihi);
                col = Clamp(col, ilo, ihi);
                int side = rnd.Next(3) - 1;              // -1 / 0 / 1
                int steps = side == 0 ? 0 : 1 + rnd.Next(2);   // 1 或 2
                for (int i = 0; i < steps; i++)
                {
                    int nc = Clamp(col + side, Math.Max(1, ilo), Math.Min(map.cols - 2, ihi));
                    if (nc == col) break;
                    col = nc;
                    Carve(map, col, row);
                    path.Add(map.Index(col, row));
                }
                row--;
                Carve(map, col, row);
                path.Add(map.Index(col, row));
            }
        }

        // 顶行横移到 Boss 列，保证 Boss 与主通路相连
        while (col != map.bossCol)
        {
            col += col < map.bossCol ? 1 : -1;
            // 【2026-12-07 岛形前置约束】顶行横移不出岛（万一夹到边界外则跳过该格）
            if (!IsIslandCell(map.chapterId, col, map.bossRow)) continue;
            Carve(map, col, map.bossRow);
            path.Add(map.Index(col, map.bossRow));
        }

        return path;
    }

    /// <summary>
    /// 【2026-12-06 主人反馈「地图怎么又方方正正了，不是说了要不规则的 按区域制作的」】
    /// §2 定稿形状：不规则矩形平台并集（边对齐）——
    /// <para>· 脊柱：mid-1..mid+1 贯通上下（起点下行中央 → Boss 上行中央，硬约束）；</para>
    /// <para>· 左右两侧各四段行带、上下错开，左右交替铺 8 块网格轴对齐矩形平台，
    ///   宽 24~36% 列数、高 ≤22% 行数，段内位置/尺寸随机（同 seed 同结果）；</para>
    /// <para>· 每块平台贴死脊柱（共边）→ 整图连通不用额外校验；块外 = VOID（Blocked，不渲染）；</para>
    /// <para>· 可走格数按 walkablePercent 收口，铺满 8 块或达标即停。</para>
    /// </summary>
    static void CarvePlatforms(GridMapData map, System.Random rnd, int wantWalkable)
    {
        int cols = map.cols, rows = map.rows;
        int mid = cols / 2;

        // 脊柱：mid-1..mid+1 贯通上下
        for (int r = 0; r < rows; r++)
            for (int c = mid - 1; c <= mid + 1; c++) Carve(map, c, r);

        // 左右两侧各四段行带、上下错开（互不齐平 → 并集呈锯齿状，不是大矩形）；
        // 平台右缘/左缘贴死脊柱 → 每块天然与脊柱共边，连通性不用额外校验。
        float[][] leftBands  = { new float[]{ 0.02f, 0.22f }, new float[]{ 0.28f, 0.48f }, new float[]{ 0.54f, 0.74f }, new float[]{ 0.80f, 0.98f } };
        float[][] rightBands = { new float[]{ 0.08f, 0.28f }, new float[]{ 0.34f, 0.54f }, new float[]{ 0.60f, 0.80f }, new float[]{ 0.86f, 0.99f } };

        // 左右交替 × 行带轮转：8 块平台，长短不一（宽 24~36% 列数、高 ≤22% 行数）
        for (int i = 0; i < 8 && CountWalkable(map) < wantWalkable; i++)
        {
            bool left = (i & 1) == 0;                       // 左右交替
            float[] band = (left ? leftBands : rightBands)[i / 2];
            float bandH = band[1] - band[0];
            float wF = 0.24f + (float)rnd.NextDouble() * 0.12f;                       // 0.24 ~ 0.36
            float hF = Mathf.Min(0.22f, bandH * (0.60f + (float)rnd.NextDouble() * 0.40f));
            int w = Mathf.Max(4, Mathf.RoundToInt(cols * wF));
            int h = Mathf.Max(3, Mathf.RoundToInt(rows * hF));
            int bandRows = Mathf.RoundToInt(rows * bandH);
            if (h > bandRows) h = Mathf.Max(3, bandRows);
            // 段内纵向随机错动（块与块不齐平）
            int yJitter = (int)((rows * bandH - h) * (float)rnd.NextDouble());
            int r0 = Mathf.RoundToInt(rows * band[0]) + yJitter;
            int r1 = Mathf.Min(rows - 1, r0 + h - 1);
            int c0, c1;
            if (left) { c1 = mid - 1; c0 = Mathf.Max(1, mid - w); }   // 右缘贴死脊柱左侧
            else      { c0 = mid + 2; c1 = Mathf.Min(cols - 2, mid + 1 + w); }   // 左缘贴死脊柱右侧
            for (int r = r0; r <= r1; r++)
                for (int c = c0; c <= c1; c++) Carve(map, c, r);
        }
    }

    /// <summary>
    /// 【2026-12-06 主人「地点下方增加地块、不规则、别方方正正」】起点下方 SpawnFootRows 行铺错落平台。
    /// 逐行随机宽度与左右偏移，贴住底边，宽处窄处交替 → 锯齿/梯形轮廓，不是整块方形。
    /// 只挖 Blocked→Walkable，贴着地图底边；起点绝对位置不变（仍在原 rows-1）。
    /// </summary>
    static void CarveSpawnFootprint(GridMapData map, System.Random rnd)
    {
        if (map == null || map.cells == null) return;
        int cols = map.cols, rows = map.rows;
        int mid = cols / 2;
        int r0 = rows - SpawnFootRows;
        // 逐行：宽度在 [cols*0.45, cols*0.85] 随机，中心在 mid 附近左右抖 ±cols*0.1
        for (int r = r0; r < rows; r++)
        {
            float wF = 0.45f + (float)rnd.NextDouble() * 0.40f;
            int w = Mathf.Max(5, Mathf.RoundToInt(cols * wF));
            int jitter = (int)((cols * 0.10f) * (rnd.NextDouble() * 2.0 - 1.0));
            int center = mid + jitter;
            int c0 = Mathf.Clamp(center - w / 2, 1, cols - 2);
            int c1 = Mathf.Clamp(c0 + w - 1, c0, cols - 2);
            for (int c = c0; c <= c1; c++) Carve(map, c, r);
        }
    }

    static int CountWalkable(GridMapData map)
    {
        int n = 0;
        for (int i = 0; i < map.cells.Length; i++)
            if (map.cells[i].kind != GridCellKind.Blocked) n++;
        return n;
    }

    /// <summary>挖一块 2×2 小平台，给地图制造"空旷的落脚处"。</summary>
    static void CarveOnePocket(GridMapData map, System.Random rnd)
    {
        int c = 1 + rnd.Next(Math.Max(1, map.cols - 3));
        int r = 1 + rnd.Next(Math.Max(1, map.rows - 3));
        for (int dr = 0; dr < 2; dr++)
        {
            for (int dc = 0; dc < 2; dc++)
            {
                Carve(map, c + dc, r + dr);
            }
        }
    }

    // ── 一章 N 区（默认 5 区，定稿 §6）：起始营地 / 中段林地 / 支线裂谷 / 深层遗迹 / Boss 门 ──
    // t = 0 在起点（下行），t = 1 在 Boss（上行）；最后一区只占顶部 10% 做 Boss 缓冲。
    // 🔴 2026-12-03 主人拍板「章节不要写死」：切割点改为每章数据（grid_map.csv 的 regionCuts 列），
    //    Generate 开头把本章的快照写进 _regionCuts，本图所有静态步骤统一读它（生成是同步的，无并发）。
    static float[] _regionCuts = GridMapChapterTable.DefaultRegionCuts;

    /// <summary>本图生效的分区切割点（只读；生成期有效）。</summary>
    internal static float[] RegionCuts => _regionCuts;

    static int RegionOfProgress(float t)
    {
        for (int r = RegionCuts.Length - 2; r >= 0; r--)
            if (t >= RegionCuts[r]) return r;
        return 0;
    }

    /// <summary>按行号判断所属区（主通路大致自下而上，行号即可代表推进进度）。</summary>
    internal static int RegionOfRow(GridMapData map, int row)
    {
        // 【2026-12-04 B 方案】优先读每格区号（该行第一个可走格的区），旧按行公式仅作无区号时兜底
        if (map != null && map.regionOfCell != null && row >= 0 && row < map.rows)
        {
            for (int c = 0; c < map.cols; c++)
            {
                int r = map.regionOfCell[c + row * map.cols];
                if (r >= 0) return r;
            }
        }
        float t = (map.rows - 1 - row) / (float)Math.Max(1, map.rows - 1);
        return RegionOfProgress(t);
    }

    /// <summary>【2026-12-04 B 方案】按格索引查区号（唯一出口）：阻挡格/未初始化回 0。</summary>
    internal static int RegionOf(GridMapData map, int idx)
    {
        if (map == null || map.regionOfCell == null || idx < 0 || idx >= map.regionOfCell.Length) return 0;
        int r = map.regionOfCell[idx];
        return r < 0 ? 0 : r;
    }

    /// <summary>把 total 个配额尽量均分给 5 个区，余数给靠前的区。</summary>
    static int[] RegionQuota(int total, int regions)
    {
        var q = new int[regions];
        if (total <= 0 || regions <= 0) return q;
        int each = total / regions;
        int rest = total % regions;
        for (int i = 0; i < regions; i++) q[i] = each + (i < rest ? 1 : 0);
        // 【2026-12-06 主人「前期主线之间的距离不要过远」】起始区加密：按《格子地图玩法结构设计》§3
        // 起始营地放 4 个主线节点；从最深的非 Boss 区挪 1 个过来，节点总数不变（不动配表）。
        if (regions >= 3 && q[0] < 4)
        {
            for (int i = regions - 1; i >= 1; i--)
            {
                if (q[i] <= 1) continue;
                q[i]--; q[0]++;
                break;
            }
        }
        return q;
    }

    /// <summary>出生点菱形半径 radius 内（含起点）：这些格不许长战斗/事件/剧情。</summary>
    static bool NearStart(GridMapData map, int col, int row, int radius)
    {
        return Math.Abs(col - map.startCol) + Math.Abs(row - map.startRow) <= radius;
    }

    /// <summary>
    /// 【2026-12-08 主人「离得近了就不要有事件」】事件格专属出生保护半径（曼哈顿 12 格）。
    /// 通用保护半径是 2 格（IsProtectedPoint），事件单独放宽到 12：出生一大片干净，
    /// 事件只落在中后段探索区（广场 / 通道 / 死胡同）。只判 Event，不影响其它内容。
    /// </summary>
    internal const int EventSpawnMinDistFromStart = 12;

    static bool TooCloseToSpawnForEvent(GridMapData map, int idx)
    {
        if (map == null || idx < 0 || idx >= map.cells.Length) return true;
        return NearStart(map, idx % map.cols, idx / map.cols, EventSpawnMinDistFromStart);
    }

    static bool NearBoss(GridMapData map, int col, int row, int radius)
    {
        return Math.Abs(col - map.bossCol) + Math.Abs(row - map.bossRow) <= radius;
    }

    /// <summary>沿主通路找空闲落脚点：锚点不许盖任务格 / 营地 / 起点 / Boss，也不许贴出生区。</summary>
    static int FindFreePathIndex(GridMapData map, List<int> mainPath, int want)
    {
        if (mainPath.Count == 0) return -1;
        want = Clamp(want, 0, mainPath.Count - 1);
        int start = map.Index(map.startCol, map.startRow);
        int boss = map.Index(map.bossCol, map.bossRow);
        for (int off = 0; off < mainPath.Count; off++)
        {
            for (int sign = 0; sign < 2; sign++)
            {
                int i = sign == 0 ? want + off : want - off;
                if (i < 0 || i >= mainPath.Count) continue;
                int cell = mainPath[i];
                if (cell == start || cell == boss) continue;
                if (map.questIndices.Contains(cell) || map.campIndices.Contains(cell)) continue;
                int c = cell % map.cols, r = cell / map.cols;
                if (NearStart(map, c, r, 3)) continue;
                return i;
            }
        }
        return -1;
    }

    /// <summary>
    /// 任务链：按 5 区配额沿主通路取 N-1 个点（底→顶），最后一环恒为 Boss。
    /// 区配额让剧情节奏跟着地形走，不再是把路径长度简单等分。
    /// </summary>
    static void BuildQuestChain(GridMapData map, List<int> mainPath, int nodeCount)
    {
        map.questIndices.Clear();
        if (nodeCount < 2) nodeCount = 2;
        int need = nodeCount - 1;   // 末尾留给 Boss
        var quota = RegionQuota(need, RegionCuts.Length - 1);
        int pathCount = mainPath.Count;

        int firstPick = -1;   // 起始区首个节点在主路上的位次，后续起始区节点按它均分
        for (int r = 0; r < quota.Length; r++)
        {
            int q = quota[r];
            if (q <= 0 || pathCount <= 2) continue;
            for (int k = 0; k < q; k++)
            {
                // 【2026-12-06 主人「让第一个出生区域就看到主线任务标志」】
                // 第 1 个节点必须落在开局迷雾半径内（GridMapFog.RadiusOf=2），否则进图根本看不见。
                // 主路前 4 格一定在起点 1~2 格内，取第一个空闲的；拿不到才退回原寻位逻辑。
                if (r == 0 && k == 0)
                {
                    int first = -1;
                    for (int p = 1; p < pathCount && p <= 4; p++)
                    {
                        int cell = mainPath[p];
                        if (map.questIndices.Contains(cell) || map.campIndices.Contains(cell)) continue;
                        int c = cell % map.cols, rr = cell / map.cols;
                        if (NearStart(map, c, rr, 2)) { first = p; break; }
                    }
                    if (first >= 0) { firstPick = first; map.questIndices.Add(mainPath[first]); }
                    else
                    {
                        firstPick = FindFreePathIndex(map, mainPath, 1);
                        if (firstPick >= 0) map.questIndices.Add(mainPath[firstPick]);
                    }
                    continue;
                }
                float t;
                if (r == 0 && firstPick >= 0 && q > 1)
                {
                    // 【2026-12-06】起始区剩余节点均分到区尾，别让第 1 个节点后空一大段路。
                    int regionEnd = Clamp((int)(RegionCuts[1] * (pathCount - 1)), firstPick + 1, pathCount - 2);
                    int earlyWant = firstPick + (regionEnd - firstPick) * k / (q - 1);
                    int earlyPick = FindFreePathIndex(map, mainPath, earlyWant);
                    if (earlyPick >= 0) map.questIndices.Add(mainPath[earlyPick]);
                    continue;
                }
                t = RegionCuts[r] + (RegionCuts[r + 1] - RegionCuts[r]) * ((k + 1f) / (q + 1f));
                int want = Clamp((int)(t * (pathCount - 1)), 1, pathCount - 2);
                int pick = FindFreePathIndex(map, mainPath, want);
                if (pick >= 0) map.questIndices.Add(mainPath[pick]);
            }
        }

        map.questIndices.Add(map.Index(map.bossCol, map.bossRow));
    }

    /// <summary>
    /// 营地沿主通路按区中心落位，钉死不随 seed 乱跳。
    /// 🔴 数量走章节表（grid_map.csv 的 campCount 列），代码里不再有「第 5 章起 6 个」这种写死。
    /// </summary>
    static void BuildCamps(GridMapData map, List<int> mainPath, int campCount)
    {
        map.campIndices.Clear();
        if (campCount <= 0) return;
        int pathCount = mainPath.Count;
        for (int r = 0; r < campCount; r++)
        {
            float t = (r + 0.5f) / campCount;
            t = Mathf.Clamp(t, 0.08f, 0.93f);   // float 必须走 Mathf；本文件私有 Clamp 只收 int
            int want = Clamp((int)(t * (pathCount - 1)), 1, pathCount - 2);
            int pick = FindFreePathIndex(map, mainPath, want);
            if (pick < 0) continue;
            int idx = mainPath[pick];
            // 相邻区落点不许挤在一起（主通路拐弯时可能靠得很近）
            bool tooClose = false;
            for (int i = 0; i < map.campIndices.Count; i++)
            {
                int c = map.campIndices[i] % map.cols, rr = map.campIndices[i] / map.cols;
                int nc = idx % map.cols, nr = idx / map.cols;
                if (Math.Abs(c - nc) + Math.Abs(rr - nr) < 6) { tooClose = true; break; }
            }
            if (tooClose) continue;
            map.campIndices.Add(idx);
            var cell = map.cells[idx];
            cell.kind = GridCellKind.Camp;
            map.cells[idx] = cell;
        }
    }

    /// <summary>
    /// 传送点：每个营地上下左右找一个可通行邻格。
    /// 🔴 末尾 <paramref name="skipTail"/> 个营地不设（防直接跳过 Boss），该值走章节表 portalSkipTail 列。
    /// </summary>
    static void BuildPortals(GridMapData map, List<int> mainPath, int skipTail)
    {
        map.portalIndices.Clear();
        if (skipTail < 0) skipTail = 0;
        int last = map.campIndices.Count - skipTail;
        for (int i = 0; i < last; i++)
        {
            int idx = map.campIndices[i];
            int col = idx % map.cols;
            int row = idx / map.cols;
            for (int d = 0; d < 4; d++)
            {
                int nc = col + DirCol[d];
                int nr = row + DirRow[d];
                if (!map.InBounds(nc, nr)) continue;
                var cell = map.Get(nc, nr);
                if (cell.kind != GridCellKind.Walkable) continue;
                // 🔴 任务节点 / 出生安全区优先：传送点不许盖在上面
                if (map.questIndices.Contains(map.Index(nc, nr))) continue;
                if (NearStart(map, nc, nr, 2)) continue;
                cell.kind = GridCellKind.Portal;
                map.Set(nc, nr, cell);
                map.portalIndices.Add(map.Index(nc, nr));
                break;
            }
        }
    }

    /// <summary>锚点自身、出生安全区、Boss 门前缓冲——这些格不许撒战斗 / 事件。</summary>
    static bool IsProtectedPoint(GridMapData map, int idx)
    {
        if (idx == map.Index(map.startCol, map.startRow)) return true;
        if (idx == map.Index(map.bossCol, map.bossRow)) return true;
        if (map.questIndices.Contains(idx) || map.campIndices.Contains(idx) || map.portalIndices.Contains(idx)) return true;
        int c = idx % map.cols, r = idx / map.cols;
        return NearStart(map, c, r, 2) || NearBoss(map, c, r, 2);
    }

    /// <summary>
    /// 填战斗格：按 5 区权重从"还能改的普通格"里挑（越往深处怪越密、精英越多），
    /// 出生安全区与 Boss 门前 2 格留空；每个任务节点下方再放一个必要战斗当门卫。
    /// </summary>
    static void FillBattleCells(GridMapData map, System.Random rnd, float ratio)
    {
        var candidates = new List<int>();
        for (int i = 0; i < map.cells.Length; i++)
        {
            if (map.cells[i].kind != GridCellKind.Walkable) continue;
            if (IsProtectedPoint(map, i)) continue;
            candidates.Add(i);
        }

        // 区权重：起始区少一点，中段/裂谷/遗迹多一点，Boss 门再收一点（门前不做消耗战）
        // 🔴 2026-12-03 主人拍板：权重与精英率走 grid_map_region.csv（GridMapSpawnTable），改数值只改表。
        var groups = new List<int>[RegionCuts.Length - 1];
        for (int r = 0; r < groups.Length; r++) groups[r] = new List<int>();

        float[] regionWeight = new float[groups.Length];
        float[] eliteChance = new float[groups.Length];
        for (int r = 0; r < groups.Length; r++)
            GridMapSpawnTable.GetRegion(r, out regionWeight[r], out eliteChance[r]);

        // 🔴 占比口径：战斗格 ÷ **可走格**（不含水/崖等阻挡格），不是 ÷ 全图。
        int target = (int)(candidates.Count * ratio);
        int made = 0;

        // 按区分配额（不是加权洗牌）：模拟发现加权洗牌会让 Boss 区只剩 12 个战斗格、
        // 精英又挤在遗迹区。分区定配额，区间密度才可预期；区内仍随机。
        for (int i = 0; i < candidates.Count; i++)
        {
            int reg = Clamp(RegionOf(map, candidates[i]), 0, groups.Length - 1);
            groups[reg].Add(candidates[i]);
        }
        for (int r = 0; r < groups.Length; r++) Shuffle(groups[r], rnd);

        float weightSum = 0f;
        for (int r = 0; r < groups.Length; r++) weightSum += regionWeight[r];
        int[] quota = new int[groups.Length];
        for (int r = 0; r < quota.Length; r++)
            quota[r] = Math.Min(groups[r].Count, (int)(target * regionWeight[r] / weightSum));

        // 配额零头 / 某区格子不够：从剩余普通格里补齐，保证总数贴近 target
        var leftover = new List<int>();
        for (int r = 0; r < groups.Length; r++)
            for (int k = quota[r]; k < groups[r].Count; k++) leftover.Add(groups[r][k]);
        Shuffle(leftover, rnd);
        for (int r = 0; r < groups.Length; r++)
        {
            for (int k = 0; k < quota[r] && made < target; k++)
            {
                MakeBattleCell(map, groups[r][k], rnd, eliteChance[r]);
                made++;
            }
        }
        for (int i = 0; i < leftover.Count && made < target; i++)
        {
            int reg = RegionOf(map, leftover[i]);
            MakeBattleCell(map, leftover[i], rnd, eliteChance[Clamp(reg, 0, eliteChance.Length - 1)]);
            made++;
        }

        // 【2026-12-03 主人拍板】必要战斗落主路上任务节点的"前一格"，沿罗盘走必踩、不打赢走不出。
        // 旧版放"任务节点下方邻格"：玩家可以从支路绕过去，门卫形同虚设。
        PlaceMainPathGateGuards(map, rnd);
    }

    /// <summary>
    /// 点缀格子：剧情 / 商店 / 休息 / 宝箱 / 随机事件 / 赌格 / 采集散点。
    /// 🔴 2026-12-03 自检：旧版只做一次全局洗牌，点位全靠运气扎堆，且 Story 从没生成过（白加载 altar 图）。
    /// 现在按 5 区给配额、同类保持间距、避出生安全区与 Boss 门前。
    /// 🔴 2026-12-03 二次拍板：**配额与允许区全走 grid_map_point.csv**（GridMapSpawnTable），
    ///    这里不再有 area/270、area/340 这类写死公式；加一类格子 = 表里加一行。
    /// </summary>
    static void SprinklePoints(GridMapData map, System.Random rnd)
    {
        var pool = new List<int>();
        for (int i = 0; i < map.cells.Length; i++)
        {
            if (map.cells[i].kind != GridCellKind.Walkable) continue;
            if (IsProtectedPoint(map, i)) continue;
            pool.Add(i);
        }
        for (int i = pool.Count - 1; i > 0; i--)
        {
            int j = rnd.Next(i + 1);
            int tmp = pool[i];
            pool[i] = pool[j];
            pool[j] = tmp;
        }

        int area = map.cols * map.rows;
        var rules = GridMapSpawnTable.Points;
        for (int i = 0; i < rules.Count; i++)
        {
            var rule = rules[i];
            // Spot 有专属撒法（避主路/岔路口，见 ScatterExploreSpots），这里只认配额，不重复撒
            if (rule.kind == GridCellKind.Spot) continue;
            // 【2026-12-08 主人「事件跟探索关联」「离得近了不要有事件」】通用撒点不再撒 Event：
            // 事件只来自广场 / 通道 / 死胡同（ApplyPlazaContent + PlaceDeadEndRewards），全是探索内容；
            // 且那些路径已有出生点 12 格保护。表和实现保留不删（项目铁律），只是这里不调用。
            if (rule.kind == GridCellKind.Event) continue;
            int count = rule.CountFor(area);
            if (count <= 0) continue;
            AssignInRegions(map, pool, count, rule.kind, rule.regions, rule.spacing);
        }
    }

    /// <summary>
    /// 按区均分配额放置：先把 count 均摊到 allowed 各区，每区内部先守间距、放不满再放宽。
    /// 🔴 2026-12-03 模拟发现：只判"允许区"会让 5 个休息点全落在起始区（洗牌前几张都在那儿），
    /// 必须按区分配额才叫"按 5 区设计"。只改仍是 Walkable 的格，前面步骤占掉的自动跳过。
    /// </summary>
    static void AssignInRegions(GridMapData map, List<int> pool, int count, GridCellKind kind,
        int[] allowed, int spacing)
    {
        if (count <= 0) return;
        if (allowed == null || allowed.Length == 0) allowed = AllRegions();
        int each = count / allowed.Length;
        int rest = count % allowed.Length;
        var used = new List<int>();
        int placed = 0;

        for (int a = 0; a < allowed.Length && placed < count; a++)
        {
            int region = allowed[a];
            int quota = each + (a < rest ? 1 : 0);
            int regionPlaced = 0;
            // 两轮：①同类保持间距；②该区格子不够时放宽间距，仍限定在本区
            for (int pass = 0; pass < 2 && regionPlaced < quota; pass++)
            {
                for (int i = 0; i < pool.Count && regionPlaced < quota; i++)
                {
                    int idx = pool[i];
                    if (map.cells[idx].kind != GridCellKind.Walkable) continue;
                    if (RegionOf(map, idx) != region) continue;
                    if (pass == 0 && TooCloseToSameKind(map, idx, used, spacing)) continue;
                    PutPoint(map, idx, kind);
                    used.Add(idx);
                    regionPlaced++;
                    placed++;
                }
            }
        }

        // 兜底：某区可走格实在不够（极小图 / 被战斗占满），剩余配额全图找空位补齐
        for (int i = 0; i < pool.Count && placed < count; i++)
        {
            int idx = pool[i];
            if (map.cells[idx].kind != GridCellKind.Walkable) continue;
            PutPoint(map, idx, kind);
            used.Add(idx);
            placed++;
        }
    }

    /// <summary>全区序号数组（长度跟本章分区数走）。</summary>
    static int[] AllRegions()
    {
        int n = Mathf.Max(1, RegionCuts.Length - 1);
        var arr = new int[n];
        for (int i = 0; i < n; i++) arr[i] = i;
        return arr;
    }

    /// <summary>
    /// 【2026-12-03 剧情/事件数据化】给每格剧情点 / 随机事件掷一条具体内容，行号写进 <c>cell.contentId</c>。
    /// 抽取条件 = 格子类型 + 章节 + 所在区（全在 grid_map_event.csv 里配）。
    /// 🔴 表缺失 / 该章该区没配 → contentId 留 0，UI 回退按格子类型的默认文案，绝不弹空窗。
    /// </summary>
    static void AssignEventContent(GridMapData map, System.Random rnd)
    {
        if (!GridMapEventTable.HasData) return;
        for (int i = 0; i < map.cells.Length; i++)
        {
            var kind = map.cells[i].kind;
            if (kind != GridCellKind.Story && kind != GridCellKind.Event) continue;
            int region = RegionOf(map, i);
            var def = GridMapEventTable.Pick(kind, map.chapterId, region, rnd);
            if (def == null || def.slot <= 0 || def.slot > 255) continue;
            var cell = map.cells[i];
            cell.contentId = (byte)def.slot;
            map.cells[i] = cell;
        }
    }

    static bool TooCloseToSameKind(GridMapData map, int idx, List<int> used, int spacing)
    {
        if (spacing <= 0) return false;
        int c = idx % map.cols, r = idx / map.cols;
        for (int i = 0; i < used.Count; i++)
        {
            int uc = used[i] % map.cols, ur = used[i] / map.cols;
            if (Math.Abs(c - uc) + Math.Abs(r - ur) < spacing) return true;
        }
        return false;
    }

    static void PutPoint(GridMapData map, int idx, GridCellKind kind)
    {
        var cell = map.cells[idx];
        cell.kind = kind;
        map.cells[idx] = cell;
    }

    /// <summary>
    /// 天气按块刷：weatherBlock×weatherBlock 一片同一天气，避免逐格乱撒像马赛克。
    /// 🔴 权重走章节表（grid_map.csv 的 weatherWeights 列），代码里不再有「第 8 章才下雪」这种写死。
    /// </summary>
    static void PaintWeather(GridMapData map, System.Random rnd, int block, int[] weights)
    {
        if (block < 1) block = 3;
        for (int br = 0; br < map.rows; br += block)
        {
            for (int bc = 0; bc < map.cols; bc += block)
            {
                var w = RollWeather(weights, rnd);
                if (w == GridWeather.Clear) continue;
                for (int r = br; r < br + block && r < map.rows; r++)
                {
                    for (int c = bc; c < bc + block && c < map.cols; c++)
                    {
                        int idx = map.Index(c, r);
                        if (map.cells[idx].kind == GridCellKind.Blocked) continue;
                        map.cells[idx].weather = w;
                    }
                }
            }
        }
    }

    /// <summary>按权重掷天气：weights 顺序 = GridWeather 枚举序号（晴/雨/雪/阴/雾）。</summary>
    static GridWeather RollWeather(int[] weights, System.Random rnd)
    {
        if (weights == null || weights.Length == 0) weights = GridMapChapterTable.DefaultWeatherWeights;
        int sum = 0;
        for (int i = 0; i < weights.Length; i++) if (weights[i] > 0) sum += weights[i];
        if (sum <= 0) return GridWeather.Clear;

        int roll = rnd.Next(sum);
        int acc = 0;
        for (int i = 0; i < weights.Length; i++)
        {
            if (weights[i] <= 0) continue;
            acc += weights[i];
            if (roll < acc) return (GridWeather)i;
        }
        return GridWeather.Clear;
    }

    // ─────────────────────────────────────────────────────────────
    // 小工具
    // ─────────────────────────────────────────────────────────────

    static void Shuffle(List<int> list, System.Random rnd)
    {
        for (int i = list.Count - 1; i > 0; i--)
        {
            int j = rnd.Next(i + 1);
            int tmp = list[i];
            list[i] = list[j];
            list[j] = tmp;
        }
    }

    static void MakeBattleCell(GridMapData map, int idx, System.Random rnd, float eliteChance)
    {
        var cell = map.cells[idx];
        if (cell.kind != GridCellKind.Walkable) return;
        cell.kind = rnd.NextDouble() < eliteChance ? GridCellKind.Elite : GridCellKind.BattleOptional;
        map.cells[idx] = cell;
    }

    static void Carve(GridMapData map, int col, int row)
    {
        if (!map.InBounds(col, row)) return;
        // 【2026-12-07 岛形前置约束】岛外格不挖：主路/平台/出生区只在岛内生成，
        // 主线/支线/营地/传送随之按岛形重布（无位图的章 IsIslandCell 恒 true，零行为变化）。
        if (!IsIslandCell(map.chapterId, col, row)) return;
        int idx = map.Index(col, row);
        if (map.cells[idx].kind == GridCellKind.Blocked)
            map.cells[idx].kind = GridCellKind.Walkable;
    }

    static void ForceKind(GridMapData map, int col, int row, GridCellKind kind)
    {
        if (!map.InBounds(col, row)) return;
        int idx = map.Index(col, row);
        map.cells[idx].kind = kind;
    }

    /// <summary>
    /// 【2026-12-04 主人反馈「初始区域只有这么小」】出生营地 5×5 方形空地：
    /// 在起点周围挖一块 5×5 的方形可走区（当"村庄"），只挖 Blocked→Walkable，
    /// 不覆盖任务/战斗/事件格；清遮挡与坏天气。配合 OpenSpawnArea 半径 5 的菱形，
    /// 初始区域 = 方形 25 格 + 菱形外扩 ~36 格 ≈ 61 格开阔地。
    /// </summary>
    static void CarveBaseCamp(GridMapData map, int col, int row)
    {
        if (map == null || map.cells == null) return;
        int half = 2;   // 5×5 = half*2+1
        for (int dr = -half; dr <= half; dr++)
        {
            for (int dc = -half; dc <= half; dc++)
            {
                int c = col + dc, r = row + dr;
                if (!map.InBounds(c, r)) continue;
                int idx = map.Index(c, r);
                GridCell cell = map.cells[idx];
                if (cell.kind == GridCellKind.Blocked) cell.kind = GridCellKind.Walkable;
                cell.blockKind = GridBlockKind.None;
                cell.weather = GridWeather.Clear;
                map.cells[idx] = cell;
            }
        }
    }

    /// <summary>
    /// 【2026-12-03 主人拍板】出生点周边开放：菱形半径 radius 内只把 Blocked 挖成 Walkable，
    /// 不覆盖任务/战斗/商店/事件等已有玩法格；阻挡装饰与坏天气一并清掉，让出生区视觉开阔。
    /// 【2026-12-04 主人反馈「不要只有这么一小点」】半径 2→3→5。
    /// </summary>
    static void OpenSpawnArea(GridMapData map, int col, int row, int radius)
    {
        if (map == null || map.cells == null) return;
        for (int dr = -radius; dr <= radius; dr++)
        {
            for (int dc = -radius; dc <= radius; dc++)
            {
                if (Math.Abs(dc) + Math.Abs(dr) > radius) continue;
                int c = col + dc;
                int r = row + dr;
                if (!map.InBounds(c, r)) continue;
                int idx = map.Index(c, r);
                GridCell cell = map.cells[idx];
                if (cell.kind == GridCellKind.Blocked) cell.kind = GridCellKind.Walkable;
                cell.blockKind = GridBlockKind.None;   // 清岩壁/树/水等遮挡，视觉也开阔
                cell.weather = GridWeather.Clear;      // 出生区不刷雾/雨，避免揭开半径被减
                map.cells[idx] = cell;
            }
        }
    }

    /// <summary>
    /// 【2026-12-06 主人反馈「出生点周边太空」】四周扩展村口空地：左右各 5 列、上下各 2~3 行，约 24 格。
    /// 只把 Blocked 挖成 Walkable、清遮挡与坏天气，不覆盖任务/战斗/商店/事件等已有玩法格。
    /// 并在口袋内放 商店 / 休息 / 宝箱 三个 POI（已有玩法格的自动跳过，绝不覆盖）。
    /// </summary>
    static void PlaceSpawnOutskirts(GridMapData map, System.Random rnd)
    {
        if (map == null || map.cells == null) return;
        int sc = map.startCol, sr = map.startRow;
        int[][] pocket = new int[][] {
            // 左侧 6 格
            new[] { -3, 0 }, new[] { -4, 0 }, new[] { -5, 0 },
            new[] { -3, -1 }, new[] { -4, -1 }, new[] { -5, -1 },
            // 右侧 6 格
            new[] { 3, 0 }, new[] { 4, 0 }, new[] { 5, 0 },
            new[] { 3, 1 }, new[] { 4, 1 }, new[] { 5, 1 },
            // 上方 6 格
            new[] { -2, -3 }, new[] { 0, -3 }, new[] { 2, -3 },
            new[] { -1, -4 }, new[] { 1, -4 }, new[] { 0, -4 },
            // 下方 6 格（startRow 底行时可能越界，InBounds 自动跳过）
            new[] { -2, 1 }, new[] { 0, 1 }, new[] { 2, 1 },
            new[] { -1, 2 }, new[] { 1, 2 }, new[] { 0, 2 },
        };
        for (int i = 0; i < pocket.Length; i++)
        {
            int c = sc + pocket[i][0], r = sr + pocket[i][1];
            if (!map.InBounds(c, r)) continue;
            int idx = map.Index(c, r);
            var cell = map.cells[idx];
            if (cell.kind == GridCellKind.Blocked) cell.kind = GridCellKind.Walkable;
            cell.blockKind = GridBlockKind.None;
            cell.weather = GridWeather.Clear;
            cell.variant = (byte)rnd.Next(4);
            map.cells[idx] = cell;
        }
        // 三个点：商店 / 休息 / 宝箱（已有玩法格的自动跳过，绝不覆盖）
        int[][] pts = new int[][] { new[] { -4, -1 }, new[] { -5, 0 }, new[] { -3, -2 } };
        GridCellKind[] kinds = { GridCellKind.Shop, GridCellKind.Rest, GridCellKind.Chest };
        for (int i = 0; i < pts.Length; i++)
        {
            int c = sc + pts[i][0], r = sr + pts[i][1];
            if (!map.InBounds(c, r)) continue;
            int idx = map.Index(c, r);
            if (map.cells[idx].kind != GridCellKind.Walkable) continue;
            var cell = map.cells[idx];
            cell.kind = kinds[i];
            map.cells[idx] = cell;
        }
    }

    static int Clamp(int v, int min, int max)
    {
        if (v < min) return min;
        if (v > max) return max;
        return v;
    }

    /// <summary>
    /// 普通格遇敌概率（含昼夜系数）。🔴 只给数值，掷点由状态机做，且**不进 CanEnter**。
    /// 白天 ×1.0 / 黄昏 ×1.3 / 夜晚 ×1.8（三值，见方案 §2.7）。
    /// </summary>
    public static float EncounterChance(int chapterId, int dayPhase)
    {
        float baseChance = SpecOf(chapterId).encounterChance;
        switch (dayPhase)
        {
            case 1: return baseChance * 1.3f;   // 黄昏
            case 2: return baseChance * 1.8f;   // 夜晚
            default: return baseChance;         // 白天
        }
    }
}
