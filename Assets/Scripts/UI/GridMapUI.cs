using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// 格子地图界面（运行时建树，挂主 Canvas，无独立 Canvas）。
/// <para>· 只读 GridMapRun / GridMapFog，绝不回写领域数据；所有写操作都走状态机的 public 方法；</para>
/// <para>· 只实例化视口内（含 1 格外扩，实际留 220px 余量）的格子，滚动时池化复用；</para>
/// <para>· 🔴 四层渲染（2026-12-02 主人示例图拍板）：地面 / 装饰 / 事件图标 / 迷雾各挂独立层容器，</para>
/// <para>  层间固定顺序、层内按 col+row 排序——装饰整层压在地面之上，前排地面不再截断后排装饰根部；</para>
/// <para>  Blocked 格只叠遮挡图且绝不带事件图标；迷雾顶层按状态整块切色不闪烁。</para>
/// <para>· 任务箭头走 A*（4 方向绕 Blocked）：进图自动指向当前主线节点，走一步按新位置重算（罗盘）；</para>
/// <para>  手动点其它任务节点会接管指引，走一步即清（回到手动语义）；</para>
/// <para>· 🔴 箭头素材 UI/Art/格子地图/grid_mark_arrow 已入库（40 张之一），加载失败会 LogError，
///   箭头不渲染（不兜底、不新画）；进图默认就有罗盘，缺图会立刻暴露。</para>
/// </summary>
public partial class GridMapUI : MonoBehaviour, IBeginDragHandler, IDragHandler, IEndDragHandler
{
    // 🔴 拼接步进 2026-12-02 拍板，勿回退：
    //   素材实测顶面菱形 242×200、菱心 (127.5,127.5)；
    //   StepX = 半宽 121.5 收 2.5 = 119；StepY = 半高 100 − 每层下压 35 = 65。
    //   见 Docs/《格子地图生成规则》_唯一口径_§3.4。
    const float StepX = 119f;
    const float StepY = 65f;
    const float ViewPad = 220f;
    /// <summary>地块菱形在屏幕上的半宽 / 半高（素材实测 242×200 → 121.5 / 100）。</summary>
    const float TileHalfW = 121.5f;
    const float TileHalfH = 100f;
    /// <summary>拖到边时允许露出的空白（px）：只留一口气，不给大片空地。</summary>
    const float EdgeMargin = 32f;
    const string TileDir = "UI/Art/格子地图/";
    const string ArrowPath = TileDir + "grid_mark_arrow";
    /// <summary>指引箭头显示尺寸：素材 128 画布、内容约 69×93，88 时内容约 47×64（≈地块半宽）。</summary>
    const float ArrowSize = 88f;
    const float HpWidth = 360f;
    const float HpHeight = 24f;
    const int GambleStake = 10; // TODO：押注额走经济侧配表

    static readonly string[] TileNames =
    {
        "grid_tile_forest_grass_01", "grid_tile_forest_grass_02", "grid_tile_forest_grass_03",
        "grid_tile_forest_grass_04", "grid_tile_forest_grass_05", "grid_tile_forest_grass_06",
        "grid_tile_forest_bare_01", "grid_tile_forest_bare_02", "grid_tile_forest_bare_03",
        "grid_tile_forest_bare_04", "grid_tile_forest_bare_05", "grid_tile_forest_stone_01",
        "grid_tile_forest_stone_02", "grid_tile_forest_stone_03", "grid_tile_forest_entry_01",
        "grid_tile_forest_bossgate_01",
    };

    // 0 悬崖 / 1-2 石 / 3-5 树 / 6-7 水（按 blockKind 选图：树 0.80、石 0.86、水/崖 1.0）
    static readonly string[] BlockNames =
    {
        "grid_block_forest_cliff_01",
        "grid_block_forest_rock_01", "grid_block_forest_rock_02",
        "grid_block_forest_tree_01", "grid_block_forest_tree_02", "grid_block_forest_tree_03",
        "grid_block_forest_water_01", "grid_block_forest_water_02",
    };

    public static GridMapUI Instance { get; private set; }

    /// <summary>战斗桥接唯一挂点：由主人接 GridMapBattleBridge，本 UI 不实现战斗。</summary>
    public event Action<GridMapRun.BattleAsk> BattleBridge;
    /// <summary>章节完成后的 UI 通知（关间流程由主人接）。</summary>
    public event Action OnChapterCompletedUI;
    /// <summary>地图层血量百分比（0~1）真源注入；未注入默认满血。TODO：接血量真源。</summary>
    public Func<float> MapHpRatio;
    /// <summary>赌格结算由经济侧注入：返回是否中奖。TODO：接奖励出口。</summary>
    public Func<int, int, bool> GambleResolver;

    GridMapRun _run;
    GridMapFog _fog;
    Canvas _canvas;
    RectTransform _viewport;
    RectTransform _content;
    RectTransform _arrows;
    GridMapHud _hud;
    /// <summary>章节虚化背景（铺满视口、垫在地图下面、不随拖拽动）。</summary>
    Image _chapterBg;
    Image _hpFill;
    Text _phaseText;

    readonly List<GridMapTile> _active = new List<GridMapTile>();
    readonly List<GridMapTile> _pool = new List<GridMapTile>();
    readonly HashSet<int> _activeIndices = new HashSet<int>();
    readonly List<Image> _arrowPool = new List<Image>();
    readonly List<int> _path = new List<int>();

    Sprite[] _tiles;
    Sprite[] _blocks;
    readonly Dictionary<GridCellKind, Sprite> _icons = new Dictionary<GridCellKind, Sprite>();
    readonly Dictionary<GridCellKind, Vector2> _iconSizes = new Dictionary<GridCellKind, Vector2>();
    Sprite _arrowSprite;
    bool _arrowErrorLogged;
    Sprite _battleIcon;
    /// <summary>本局已经弹过告知窗的格子（同一格只弹一次，回头路不骚扰）。</summary>
    readonly HashSet<int> _noticeShown = new HashSet<int>();

    int _selectedQuest = -1;
    int _selectedQuestCell = -1;
    GridMapTile _selectedTile;
    float _pulseAlpha;
    bool _dragging;

    /// <summary>主线罗盘：进图自动点亮，每走一步按新位置重算。手动点别人的任务节点即退出。</summary>
    bool _autoGuide;
    /// <summary>当前指引格不可达只报一次（换目标时复位），避免每步刷屏。</summary>
    bool _guideUnreachableLogged;

    // 🔴 自动指引每走一步都要重算 A*，不能每步 new 四个数组（八章 3456 格 ≈ 45KB/步）。
    int[] _astarG;
    int[] _astarF;
    int[] _astarPrev;
    bool[] _astarClosed;
    readonly List<int> _astarOpen = new List<int>();

    // ─────────────────────────────────────────────────────────────
    // 生命周期
    // ─────────────────────────────────────────────────────────────

    /// <summary>挂主 Canvas（仿 StageShopPopupUI，无独立 Canvas）。</summary>
    public static GridMapUI Ensure(Transform parent)
    {
        if (Instance != null) return Instance;
        if (parent == null)
        {
            Canvas c = FindObjectOfType<Canvas>();
            parent = c != null ? c.transform : null;
        }
        if (parent == null)
        {
            Debug.LogError("[GridMapUI] 找不到 Canvas，格子地图界面无法构建");
            return null;
        }
        var go = new GameObject("GridMapUI", typeof(RectTransform));
        go.transform.SetParent(parent, false);
        Stretch(go.GetComponent<RectTransform>());
        Instance = go.AddComponent<GridMapUI>();
        Instance.Build();
        return Instance;
    }

    public static void Show(GridMapRun run, GridMapFog fog)
    {
        var ui = Ensure(null);
        if (ui == null || run == null || fog == null)
        {
            Debug.LogError("[GridMapUI] Show 失败：状态机 / 迷雾 / Canvas 缺失");
            return;
        }
        ui.Unsubscribe();
        ui.ResetTiles();      // 上一章的节点按旧索引绑定，换章必须先归还池
        ui._run = run;
        ui._fog = fog;
        run.IsExplored = fog.IsExploredIndex; // Portal 只跳已探索格
        ui.Subscribe();
        ui.gameObject.SetActive(true);
        ui.transform.SetAsLastSibling();
        if (ui._hud != null) ui._hud.Show();
        ui.ApplyChapterBg();   // 换章 / 首次进图都按当前章节重取一张
        ui.ResetWalkActors();  // 换章 / 重进：停走路、棋子直接落位
        ui.CenterOnPlayer();
        // 起点周围先揭开（雾天缩半径）
        ui._fog.RevealAt(ui._run.CurCol, ui._run.CurRow, ui._run.CurCell.weather, ui._run.Phase == DayPhase.Night);
        ui.RefreshAll();
        ui.RefreshPhaseText();
        ui.AutoGuideToCurrentQuest();   // 进图即指向当前主线节点
    }

    public void Hide()
    {
        Unsubscribe();
        if (_hud != null) _hud.Hide();
        gameObject.SetActive(false);
    }

    void Build()
    {
        _canvas = GetComponentInParent<Canvas>();
        LoadResources();

        // 全屏底图：raycastTarget=1，真模态，不接关闭（防误触穿透）
        var dimGo = new GameObject("Dim", typeof(RectTransform), typeof(Image));
        dimGo.transform.SetParent(transform, false);
        var dim = dimGo.GetComponent<Image>();
        dim.color = new Color(0.04f, 0.05f, 0.08f, 0.92f);
        dim.raycastTarget = true;
        Stretch(dim.rectTransform);

        // 🔴 章节虚化背景：**铺满整屏**，父节点是 root（不是 _viewport），
        //    顺序必须在 Dim 之后、Viewport 之前 —— 先建先画，背景在最底层，地图盖在它上面。
        //    为什么必须铺满整屏而不是只铺视口：视口上下还留着 84（顶栏）/132（底栏），
        //    且视口本身不带底，只铺视口的话四周露出来的就是 Dim 的近黑底（曾经表现为「右边一条黑边」：
        //    当时右侧 216 让给了自建任务链面板，面板只有 200×480 居中，上下两块直接露黑）。
        //    自建面板已删、视口铺满横向，但上下仍需背景兜底，所以一律铺满整屏。
        //    不裁切（没有 RectMask2D 包着），cover 尺寸由 ApplyChapterBg 按 root 的 rect 算，
        //    超出屏幕的部分自然在屏外，不需要再裁。
        var bgGo = new GameObject("ChapterBg", typeof(RectTransform), typeof(Image));
        bgGo.transform.SetParent(transform, false);
        _chapterBg = bgGo.GetComponent<Image>();
        _chapterBg.raycastTarget = false;   // 不吃点击，Dim 的模态拦截不受影响
        _chapterBg.type = Image.Type.Simple;
        _chapterBg.preserveAspect = false;
        // 🔴 不能用 Stretch：anchorMin=0/anchorMax=1 时 sizeDelta 是「相对父级多出多少」，
        //    ApplyChapterBg 再写 cover 尺寸就会变成 父宽+w × 父高+h（两倍大、拉成糊墙）。
        //    统一用「居中锚点 + 绝对 sizeDelta」，cover 尺寸由 ApplyChapterBg 按 root rect 算。
        var bgRt = bgGo.GetComponent<RectTransform>();
        bgRt.anchorMin = bgRt.anchorMax = new Vector2(0.5f, 0.5f);
        bgRt.pivot = new Vector2(0.5f, 0.5f);
        bgRt.anchoredPosition = Vector2.zero;
        bgRt.sizeDelta = new Vector2(720f, 1280f);

        // 视口：RectMask2D 裁切（🔴 不用 Mask），拖拽只动 content
        var vpGo = new GameObject("Viewport", typeof(RectTransform), typeof(RectMask2D));
        vpGo.transform.SetParent(transform, false);
        _viewport = vpGo.GetComponent<RectTransform>();
        _viewport.anchorMin = Vector2.zero;
        _viewport.anchorMax = Vector2.one;
        // 🔴 右侧不再留 216：原来那 216 是给自建的「任务链」面板让位的，
        //    主人 2026-12-02 拍板「任务链是主界面左边那个，不是让你新加的」→ 面板已删，地图铺满屏。
        _viewport.offsetMin = new Vector2(0f, 84f);
        _viewport.offsetMax = new Vector2(0f, -132f);
        _viewport.pivot = new Vector2(0.5f, 0.5f);

        var contentGo = new GameObject("Content", typeof(RectTransform));
        contentGo.transform.SetParent(_viewport, false);
        _content = contentGo.GetComponent<RectTransform>();
        _content.anchorMin = _content.anchorMax = new Vector2(0.5f, 0.5f);
        _content.pivot = new Vector2(0.5f, 0.5f);
        _content.sizeDelta = Vector2.zero;
        _content.anchoredPosition = Vector2.zero;

        // 🔴 分层容器：地面 / 装饰 / 图标 / 角色 / 迷雾，层间固定顺序，层内再按深度排序。
        BuildLayerContainers();
        BuildWalkActors();

        var arrowsGo = new GameObject("Arrows", typeof(RectTransform));
        arrowsGo.transform.SetParent(_content, false);
        _arrows = arrowsGo.GetComponent<RectTransform>();
        _arrows.anchorMin = _arrows.anchorMax = new Vector2(0.5f, 0.5f);
        _arrows.pivot = new Vector2(0.5f, 0.5f);
        _arrows.sizeDelta = Vector2.zero;
        _arrows.anchoredPosition = Vector2.zero;

        // 地图页 HUD：顶条头像 + 左侧任务条 + 体力（挂 root，不随 content 拖拽）
        _hud = GridMapHud.Create(transform);

        // 顶部血条：复用现有美术，水平拉伸（fill 的 sizeDelta.x 跟着百分比走）
        var hpBg = MakeImage(transform, "HpBg", Resources.Load<Sprite>("UI/Art/battle/血条底"));
        var hpBgRt = hpBg.rectTransform;
        hpBgRt.anchorMin = hpBgRt.anchorMax = new Vector2(0.5f, 1f);
        hpBgRt.pivot = new Vector2(0.5f, 1f);
        hpBgRt.anchoredPosition = new Vector2(-72f, -36f);
        hpBgRt.sizeDelta = new Vector2(HpWidth, HpHeight);
        hpBg.type = Image.Type.Simple;
        hpBg.raycastTarget = false;
        if (hpBg.sprite == null) Debug.LogError("[GridMapUI] 缺图: UI/Art/battle/血条底");

        _hpFill = MakeImage(transform, "HpFill", Resources.Load<Sprite>("UI/Art/battle/血条"));
        var fillRt = _hpFill.rectTransform;
        fillRt.anchorMin = fillRt.anchorMax = new Vector2(0.5f, 1f);
        fillRt.pivot = new Vector2(0f, 1f);
        fillRt.anchoredPosition = new Vector2(-72f - HpWidth * 0.5f, -36f);
        fillRt.sizeDelta = new Vector2(HpWidth, HpHeight);
        _hpFill.raycastTarget = false;
        if (_hpFill.sprite == null) Debug.LogError("[GridMapUI] 缺图: UI/Art/battle/血条");

        _phaseText = MakeText(transform, "Phase", 12, TextAnchor.MiddleRight, new Color(0.95f, 0.9f, 0.75f));
        var ptRt = _phaseText.rectTransform;
        ptRt.anchorMin = ptRt.anchorMax = new Vector2(1f, 1f);
        ptRt.pivot = new Vector2(1f, 1f);
        ptRt.anchoredPosition = new Vector2(-24f, -36f);
        ptRt.sizeDelta = new Vector2(200f, HpHeight);

        // 构建完先收起（五坑⑤：等 Show 再开）
        gameObject.SetActive(false);
    }

    void Subscribe()
    {
        if (_run != null)
        {
            _run.OnCellEntered += OnRunCellEntered;
            _run.OnBattleRequested += OnBattleRequested;
            _run.OnOptionalBattleOffered += OnOptionalBattleOffered;
            _run.OnGambleOffered += OnGambleOffered;
            _run.OnCampOffered += OnCampOffered;
            _run.OnQuestNodeCompleted += OnQuestNodeCompleted;
            _run.OnChapterCompleted += OnChapterCompleted;
        }
        if (_fog != null) _fog.OnChanged += OnFogChanged;
    }

    void ResetTiles()
    {
        ClearPath();
        for (int i = _active.Count - 1; i >= 0; i--)
        {
            _active[i].Recycle();
            _pool.Add(_active[i]);
        }
        _active.Clear();
        _activeIndices.Clear();
    }

    void Unsubscribe()
    {
        if (_run != null)
        {
            _run.OnCellEntered -= OnRunCellEntered;
            _run.OnBattleRequested -= OnBattleRequested;
            _run.OnOptionalBattleOffered -= OnOptionalBattleOffered;
            _run.OnGambleOffered -= OnGambleOffered;
            _run.OnCampOffered -= OnCampOffered;
            _run.OnQuestNodeCompleted -= OnQuestNodeCompleted;
            _run.OnChapterCompleted -= OnChapterCompleted;
        }
        if (_fog != null) _fog.OnChanged -= OnFogChanged;
    }

    void OnDestroy()
    {
        Unsubscribe();
        if (Instance == this) Instance = null;
    }

    // ─────────────────────────────────────────────────────────────
    // 资源加载（全 Resources.Load 路径；缺图 LogError，不兜底）
    // ─────────────────────────────────────────────────────────────

    static Sprite Load(string path)
    {
        Sprite s = Resources.Load<Sprite>(path);
        if (s == null) Debug.LogError("[GridMapUI] 缺图: " + path);
        return s;
    }

    void LoadResources()
    {
        _tiles = new Sprite[TileNames.Length];
        for (int i = 0; i < TileNames.Length; i++) _tiles[i] = Load(TileDir + TileNames[i]);
        _blocks = new Sprite[BlockNames.Length];
        for (int i = 0; i < BlockNames.Length; i++) _blocks[i] = Load(TileDir + BlockNames[i]);

        // 🔴 普通遭遇战不在地图上预告（规则册 §4）：这两种格不绑图标，踩上去才掷点。
        //    剑图标只在「战斗确认弹窗」里用，单独加载，不进 _icons 字典。
        _battleIcon = Load(TileDir + "grid_icon_battle");
        BindIcon(GridCellKind.Elite, "grid_icon_elite");
        BindIcon(GridCellKind.Boss, "grid_icon_boss");
        BindIcon(GridCellKind.Shop, "grid_icon_shop");
        BindIcon(GridCellKind.Rest, "grid_icon_rest");
        BindIcon(GridCellKind.Camp, "grid_icon_camp");
        BindIcon(GridCellKind.Portal, "grid_icon_portal");
        BindIcon(GridCellKind.Story, "grid_icon_altar");
        BindIcon(GridCellKind.Event, "grid_icon_event");
        BindIcon(GridCellKind.Chest, "grid_icon_chest");
        BindIcon(GridCellKind.Gamble, "grid_icon_gamble");
        BindIcon(GridCellKind.Corrupt, "grid_icon_corrupt");

        _arrowSprite = Resources.Load<Sprite>(ArrowPath);
        if (_arrowSprite == null && !_arrowErrorLogged)
        {
            // 🔴 素材清单只有 16 地面 / 8 遮挡 / 15 图标，没有 grid_mark_arrow。
            // 按「缺图 LogError 不兜底」处理：只报错，不画替代箭头、不新画美术。
            Debug.LogError("[GridMapUI] 缺图: " + ArrowPath + "（任务箭头将不渲染，请美术补图）");
            _arrowErrorLogged = true;
        }
    }

    void BindIcon(GridCellKind kind, string file)
    {
        Sprite s = Load(TileDir + file);
        _icons[kind] = s;
        _iconSizes[kind] = IconSizeOf(s);
    }

    static Vector2 IconSizeOf(Sprite s)
    {
        if (s == null) return new Vector2(GridMapTile.IconHeight, GridMapTile.IconHeight);
        float h = GridMapTile.IconHeight;
        float w = s.rect.width * h / Mathf.Max(1f, s.rect.height);
        if (w > GridMapTile.IconMaxWidth)
        {
            w = GridMapTile.IconMaxWidth;
            h = s.rect.height * w / Mathf.Max(1f, s.rect.width);
        }
        return new Vector2(w, h);
    }

    /// <summary>地面按 groundKind 选图，变体走 variant；缺图已在 LoadResources 阶段 LogError。</summary>
    Sprite GroundSpriteOf(GridCell cell)
    {
        if (_tiles == null || _tiles.Length == 0) return null;
        switch (cell.groundKind)
        {
            case GridGroundKind.Bare:      return _tiles[6 + cell.variant % 2];              // bare_01/02
            case GridGroundKind.Stone:     return _tiles[11 + cell.variant % 2];             // stone_01/02
            case GridGroundKind.BareEdge:  return _tiles[cell.variant % 2 == 0 ? 8 : 10];    // bare_03/05
            case GridGroundKind.StoneEdge: return _tiles[13];                                // stone_03
            case GridGroundKind.Entry:     return _tiles[14];                                // entry_01
            case GridGroundKind.BossGate:  return _tiles[15];                                // bossgate_01
            default:                       return _tiles[cell.variant % 6];                  // grass_01~06
        }
    }

    /// <summary>遮挡按 blockKind 选图；None 不叠层。</summary>
    Sprite BlockSpriteOf(GridCell cell)
    {
        if (_blocks == null || _blocks.Length == 0) return null;
        switch (cell.blockKind)
        {
            case GridBlockKind.Tree:  return _blocks[3 + cell.variant % 3]; // tree_01~03
            case GridBlockKind.Rock:  return _blocks[1 + cell.variant % 2]; // rock_01/02
            case GridBlockKind.Water: return _blocks[6 + cell.variant % 2]; // water_01/02
            case GridBlockKind.Cliff: return _blocks[0];                    // cliff_01
            default:                  return null;                          // None：不叠
        }
    }

    /// <summary>
    /// 遮挡缩放。🔴 2026-12-02 定稿：一律 1（不缩放），与预览图口径一致。
    /// <para>旧的树 0.80 / 石 0.86 是配「按下角对齐」写的补偿，换成同图幅零位移后
    /// 再缩会让人树石底部离地悬空；要统一调大小只改这个返回值（1 = 原尺寸）。</para>
    /// <para>cell 参数保留：将来若要按 blockKind 差异化（例如水面压平）从这里分叉，不要另开出口。</para>
    /// </summary>
    static float BlockScaleOf(GridCell cell)
    {
        return 1f;
    }

    // ─────────────────────────────────────────────────────────────
    // 视口 / 池化 / 绘制
    // ─────────────────────────────────────────────────────────────

    static Vector2 TileCenter(int col, int row)
    {
        // 文档公式用屏幕向下为正的 y；Unity UI 向上为正，故取负
        return new Vector2((col - row) * StepX, -(col + row) * StepY);
    }

    void CenterOnPlayer()
    {
        if (_run == null || _content == null) return;
        _content.anchoredPosition = -TileCenter(_run.CurCol, _run.CurRow);
        ClampContent();
    }

    /// <summary>
    /// 按当前章节换背景：图铺满整屏（cover，等比放大到盖满、超出部分在屏外），
    /// 整体压暗偏冷，只做氛围。取不到资源就整层隐藏（不兜底假图）。
    /// </summary>
    void ApplyChapterBg()
    {
        if (_chapterBg == null) return;

        int chapter = ChapterManager.Instance != null ? ChapterManager.Instance.currentChapter : 1;
        Sprite sp = GridMapChapterBg.SpriteOf(chapter);
        if (sp == null)
        {
            _chapterBg.enabled = false;
            return;
        }

        _chapterBg.enabled = true;
        _chapterBg.sprite = sp;
        _chapterBg.color = GridMapChapterBg.Tint;

        // cover 基准是**整屏 root**（背景铺满屏，不再只铺视口）；取不到就按 720×1280 兜。
        RectTransform host = _chapterBg.rectTransform.parent as RectTransform;
        float vw = host != null && host.rect.width > 1f ? host.rect.width : 720f;
        float vh = host != null && host.rect.height > 1f ? host.rect.height : 1280f;
        float aspect = sp.rect.width / Mathf.Max(1f, sp.rect.height);
        // cover：宽高各自取"能盖满"的那一档，短边不露底
        float w = Mathf.Max(vw, vh * aspect);
        float h = Mathf.Max(vh, vw / aspect);
        _chapterBg.rectTransform.sizeDelta = new Vector2(w, h);
        _chapterBg.rectTransform.anchoredPosition = Vector2.zero;
    }

    /// <summary>
    /// 拖拽 / 居中的边界钳制。
    /// <para>🔴 边界 = 地块真实覆盖范围（菱形半宽 121.5、半高 100）+ <see cref="EdgeMargin"/> 一口气，
    ///   滑到头就停，不再像旧版那样按 ±160 的粗估矩形放出一大片空白（旧版 left/right 还写串了行列）。</para>
    /// </summary>
    void ClampContent()
    {
        if (_run == null || _content == null) return;
        GridMapData data = _run.Data;
        float vw = _viewport.rect.width > 1f ? _viewport.rect.width : 720f;
        float vh = _viewport.rect.height > 1f ? _viewport.rect.height : 1100f;

        // 格心 x=(col-row)×StepX：最左 = row 最大、col=0；最右 = col 最大、row=0
        float minX = -(data.rows - 1) * StepX - TileHalfW;
        float maxX = (data.cols - 1) * StepX + TileHalfW;
        // 格心 y=-(col+row)×StepY：最高 = col+row==0；最低 = col+row 最大
        float minY = -(data.cols + data.rows - 2) * StepY - TileHalfH;
        float maxY = TileHalfH;

        // 🔴 位移方向别搞反：屏幕位置 = p + 格心，CenterOnPlayer 里 p = -格心。
        //   视口在「格心坐标」下覆盖 [-v/2 - p, +v/2 - p]，要求它别越过地块范围：
        //     -v/2 - p >= minTile - m  →  p <= -minTile + m - v/2
        //     +v/2 - p <= maxTile + m  →  p >= -maxTile - m + v/2
        float axMin = -maxX - EdgeMargin + vw * 0.5f;
        float axMax = -minX + EdgeMargin - vw * 0.5f;
        float ayMin = -maxY - EdgeMargin + vh * 0.5f;
        float ayMax = -minY + EdgeMargin - vh * 0.5f;

        Vector2 p = _content.anchoredPosition;
        // 地图比视口还窄/矮时：让地块包围盒中心落在屏幕中心（p 与格心反向，取负号）
        p.x = axMin > axMax ? -(minX + maxX) * 0.5f : Mathf.Clamp(p.x, axMin, axMax);
        p.y = ayMin > ayMax ? -(minY + maxY) * 0.5f : Mathf.Clamp(p.y, ayMin, ayMax);
        _content.anchoredPosition = p;
    }

    void RefreshAll()
    {
        if (_run == null || _fog == null) return;
        RefreshVisibleTiles();
        RefreshFog();
        RefreshHp();
    }

    void RefreshVisibleTiles()
    {
        if (_run == null || _content == null) return;
        GridMapData data = _run.Data;
        float vw = _viewport.rect.width > 1f ? _viewport.rect.width : 720f;
        float vh = _viewport.rect.height > 1f ? _viewport.rect.height : 1100f;
        Vector2 ap = _content.anchoredPosition;
        Rect bounds = new Rect(-vw * 0.5f - ap.x - ViewPad, -vh * 0.5f - ap.y - ViewPad,
            vw + ViewPad * 2f, vh + ViewPad * 2f);

        // 先回收视口外的节点（含 1 格外扩的余量）
        for (int i = _active.Count - 1; i >= 0; i--)
        {
            GridMapTile t = _active[i];
            Vector2 c = TileCenter(t.Col, t.Row);
            if (c.x >= bounds.xMin && c.x <= bounds.xMax && c.y >= bounds.yMin && c.y <= bounds.yMax) continue;
            int oldIdx = data.Index(t.Col, t.Row); // Recycle 会清坐标，先存索引
            t.Recycle();
            _pool.Add(t);
            _active.RemoveAt(i);
            _activeIndices.Remove(oldIdx);
        }

        // 再绑定视口内还没实例的格子
        for (int i = 0; i < data.cells.Length; i++)
        {
            Vector2 c = TileCenter(i % data.cols, i / data.cols);
            if (c.x < bounds.xMin || c.x > bounds.xMax || c.y < bounds.yMin || c.y > bounds.yMax) continue;
            if (_activeIndices.Contains(i)) continue;

            GridMapTile tile = AcquireTile();
            tile.Bind(i % data.cols, i / data.cols, c, data.cells[i],
                GroundSpriteOf(data.cells[i]), BlockSpriteOf(data.cells[i]), BlockScaleOf(data.cells[i]),
                GetIcon(data.cells[i].kind), GetIconSize(data.cells[i].kind),
                _fog.VisibilityOfIndex(i));
            _activeIndices.Add(i);
        }

        // 🔴 2026-12-02 分层：层间顺序固定、层内前排压后排；排序与置顶统一在 SortTilesByLayer。
        SortTilesByLayer();

        _selectedTile = FindActiveTile(_selectedQuestCell);
        if (_selectedTile != null) _selectedTile.ApplyQuestHighlight(true, _pulseAlpha);
    }

    static int SortByDepth(GridMapTile a, GridMapTile b)
    {
        int da = a.Col + a.Row;
        int db = b.Col + b.Row;
        return da != db ? da.CompareTo(db) : a.Col.CompareTo(b.Col);
    }

    GridMapTile AcquireTile()
    {
        GridMapTile tile;
        if (_pool.Count > 0)
        {
            int last = _pool.Count - 1;
            tile = _pool[last];
            _pool.RemoveAt(last);
        }
        else
        {
            tile = GridMapTile.Create(_groundLayer, _blockLayer, _iconLayer, _fogLayer, this);
        }
        _active.Add(tile);
        return tile;
    }

    GridMapTile FindActiveTile(int cellIndex)
    {
        if (cellIndex < 0 || _run == null) return null;
        int col = cellIndex % _run.Data.cols;
        int row = cellIndex / _run.Data.cols;
        for (int i = 0; i < _active.Count; i++)
            if (_active[i].Col == col && _active[i].Row == row) return _active[i];
        return null;
    }

    Sprite GetIcon(GridCellKind kind)
    {
        Sprite s;
        return _icons.TryGetValue(kind, out s) ? s : null;
    }

    Vector2 GetIconSize(GridCellKind kind)
    {
        Vector2 s;
        return _iconSizes.TryGetValue(kind, out s) ? s : new Vector2(GridMapTile.IconHeight, GridMapTile.IconHeight);
    }

    void RefreshFog()
    {
        if (_fog == null || _run == null) return;
        for (int i = 0; i < _active.Count; i++)
        {
            GridMapTile t = _active[i];
            int idx = _run.Data.Index(t.Col, t.Row);
            t.ApplyFog(_fog.VisibilityOfIndex(idx));
        }
    }

    void RefreshHp()
    {
        if (_hpFill == null) return;
        float r = MapHpRatio != null ? Mathf.Clamp01(MapHpRatio()) : 1f;
        _hpFill.rectTransform.sizeDelta = new Vector2(HpWidth * r, HpHeight);
    }

    void RefreshPhaseText()
    {
        if (_phaseText == null || _run == null) return;
        string label;
        switch (_run.Phase)
        {
            case DayPhase.Dusk: label = "黄昏"; break;
            case DayPhase.Night: label = "夜晚"; break;
            default: label = "白天"; break;
        }
        _phaseText.text = label + " · " + _run.StepsToNextPhase + "步后变化";
    }

    // ─────────────────────────────────────────────────────────────
    // 任务链 / A* 指引
    // ─────────────────────────────────────────────────────────────

    /// <summary>手动点地图上的任务节点：点其它节点即接管指引（走一步即清）；点当前主线节点仍保持罗盘。</summary>
    public void SelectQuest(int questIndex)
    {
        // 点到当前主线节点本来就是罗盘目标，别把手动语义套上去（否则走一步就撒手）
        bool isMainTarget = _run != null && questIndex == _run.QuestIndex;
        if (!isMainTarget) _autoGuide = false;
        ApplyQuestGuide(questIndex);
    }

    /// <summary>
    /// 进图自动指向当前主线节点；章节已完成 / 任务索引越界（-1）就彻底收起指引。
    /// <para>🔴 与「走一步即清」不同：这是罗盘，每走一步都按新位置重算，直到主线全部走完。</para>
    /// </summary>
    void AutoGuideToCurrentQuest()
    {
        if (_run == null || _run.IsChapterCompleted)
        {
            _autoGuide = false;
            ClearPath();
            return;
        }
        int qi = _run.QuestIndex;
        if (qi < 0 || qi >= _run.QuestCount)
        {
            _autoGuide = false;
            ClearPath();
            return;
        }
        _autoGuide = true;
        ApplyQuestGuide(qi);
    }

    /// <summary>指引唯一落点：高亮目标格 + 从玩家当前位置画 A* 箭头。</summary>
    void ApplyQuestGuide(int questIndex)
    {
        if (_run == null || questIndex < 0 || questIndex >= _run.QuestCount) return;
        ClearPath();
        _selectedQuest = questIndex;
        _selectedQuestCell = _run.Data.questIndices[questIndex];
        _guideUnreachableLogged = false;
        _selectedTile = FindActiveTile(_selectedQuestCell);
        if (_selectedTile != null) _selectedTile.ApplyQuestHighlight(true, _pulseAlpha);

        List<int> path = FindPath(_run.CurCellIndex, _selectedQuestCell);
        if (path.Count == 0 && _selectedQuestCell != _run.CurCellIndex)
        {
            // 不可达：不画穿墙直线，但留一条警告方便查生成器（每目标只报一次）
            if (!_guideUnreachableLogged)
            {
                _guideUnreachableLogged = true;
                Debug.LogWarning("[GridMapUI] 主线节点不可达：cell=" + _selectedQuestCell
                    + "（col=" + (_selectedQuestCell % _run.Data.cols) + ", row=" + (_selectedQuestCell / _run.Data.cols) + "）");
            }
        }
        DrawPath(path);
    }

    /// <summary>切走 / 到达即清：箭头与高亮都不常驻。</summary>
    public void ClearPath()
    {
        _selectedQuest = -1;
        _selectedQuestCell = -1;
        _selectedTile = null;
        _path.Clear();
        for (int i = 0; i < _active.Count; i++) _active[i].ApplyQuestHighlight(false, 0f);
        for (int i = 0; i < _arrowPool.Count; i++) _arrowPool[i].enabled = false;
    }

    /// <summary>A*：4 方向、绕 Blocked（只认 data.CanEnter，不读迷雾）。</summary>
    List<int> FindPath(int start, int goal)
    {
        var result = new List<int>();
        if (_run == null) return result;
        GridMapData data = _run.Data;
        if (start < 0 || start >= data.cells.Length || goal < 0 || goal >= data.cells.Length) return result;
        if (start == goal)
        {
            result.Add(start);
            return result;
        }

        int n = data.cells.Length;
        EnsureAstarBuffers(n);
        int[] g = _astarG;
        int[] f = _astarF;
        int[] prev = _astarPrev;
        bool[] closed = _astarClosed;
        List<int> open = _astarOpen;
        Array.Clear(closed, 0, n);
        open.Clear();
        for (int i = 0; i < n; i++)
        {
            g[i] = int.MaxValue;
            f[i] = int.MaxValue;
            prev[i] = -1;
        }
        g[start] = 0;
        f[start] = Heuristic(start, goal, data.cols);
        open.Add(start);

        while (open.Count > 0)
        {
            int best = 0;
            for (int i = 1; i < open.Count; i++)
                if (f[open[i]] < f[open[best]]) best = i;
            int cur = open[best];
            open.RemoveAt(best);
            if (closed[cur]) continue;
            if (cur == goal)
            {
                for (int p = goal; p >= 0; p = prev[p])
                {
                    result.Add(p);
                    if (p == start) break;
                }
                result.Reverse();
                return result;
            }
            closed[cur] = true;

            int col = cur % data.cols;
            int row = cur / data.cols;
            for (int d = 0; d < 4; d++)
            {
                int nc = col + GridMapDefs.DirCol[d];
                int nr = row + GridMapDefs.DirRow[d];
                if (!data.InBounds(nc, nr) || !data.CanEnter(nc, nr)) continue;
                int ni = data.Index(nc, nr);
                if (closed[ni]) continue;
                int tentative = g[cur] + 1;
                if (tentative >= g[ni]) continue;
                g[ni] = tentative;
                f[ni] = tentative + Heuristic(ni, goal, data.cols);
                prev[ni] = cur;
                if (!open.Contains(ni)) open.Add(ni);
            }
        }
        return result; // 不可达：空路径，不画穿墙直线
    }

    /// <summary>按需扩容并长久复用；缓冲区只在 FindPath 内使用，不跨帧保存结果。</summary>
    void EnsureAstarBuffers(int n)
    {
        if (_astarG != null && _astarG.Length >= n) return;
        _astarG = new int[n];
        _astarF = new int[n];
        _astarPrev = new int[n];
        _astarClosed = new bool[n];
    }

    static int Heuristic(int a, int b, int cols)
    {
        return Mathf.Abs(a % cols - b % cols) + Mathf.Abs(a / cols - b / cols);
    }

    Image GetArrow(int i)
    {
        while (_arrowPool.Count <= i)
        {
            var go = new GameObject("Arrow", typeof(RectTransform), typeof(Image));
            go.transform.SetParent(_arrows, false);
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.sizeDelta = new Vector2(ArrowSize, ArrowSize);
            var img = go.GetComponent<Image>();
            img.raycastTarget = false;
            img.enabled = false;
            _arrowPool.Add(img);
        }
        return _arrowPool[i];
    }

    void DrawPath(List<int> path)
    {
        for (int i = 0; i < _arrowPool.Count; i++) _arrowPool[i].enabled = false;
        _path.Clear();
        if (path == null || path.Count < 2 || _arrowSprite == null || _run == null) return;

        int cols = _run.Data.cols;
        for (int i = 1; i < path.Count; i++)
        {
            Image img = GetArrow(i - 1);
            img.enabled = true;
            img.sprite = _arrowSprite;
            img.rectTransform.anchoredPosition = TileCenter(path[i] % cols, path[i] / cols);

            Vector2 a = TileCenter(path[i - 1] % cols, path[i - 1] / cols);
            Vector2 b = TileCenter(path[i] % cols, path[i] / cols);
            // 素材箭头默认朝上，故 -90°
            img.rectTransform.localEulerAngles = new Vector3(0f, 0f,
                Mathf.Atan2(b.y - a.y, b.x - a.x) * Mathf.Rad2Deg - 90f);
            _path.Add(path[i]);
        }
    }

    // ─────────────────────────────────────────────────────────────
    // 交互
    // ─────────────────────────────────────────────────────────────

    public void OnTileClicked(int col, int row)
    {
        if (_run == null) return;
        GridMapData data = _run.Data;
        int idx = data.Index(col, row);

        if (_run.IsQuestCell(idx))
        {
            for (int i = 0; i < data.questIndices.Count; i++)
                if (data.questIndices[i] == idx) { SelectQuest(i); return; }
        }

        // 站在传送点上点另一个传送点：只跳已探索格
        if (data.Get(col, row).kind == GridCellKind.Portal && _run.CurCell.kind == GridCellKind.Portal)
        {
            if (_run.TryPortal(idx))
            {
                CenterOnPlayer();
                RefreshAll();
            }
            return;
        }

        // 🔴 2026-12-02 主人要求：点远处先落目标指示器，再沿 A* 一步步走过去（不是迈一步就到）。
        OnTileClickedWalk(col, row, idx);
    }

    void OnRunCellEntered(int col, int row, GridCell cell)
    {
        // 自动罗盘：走一步就按新位置重算（箭头跟着人走）；手动选的指引：到达 / 走开即清
        if (_autoGuide) AutoGuideToCurrentQuest();
        else ClearPath();
        // 🔴 走一步揭一圈；迷雾只影响渲染，不进 TryWalk 的通行判定
        if (_fog != null) _fog.RevealAt(col, row, cell.weather, _run != null && _run.Phase == DayPhase.Night);
        RefreshAll();         // 迷雾揭开、格子状态同步
        RefreshPhaseText();
        MaybeShowCellNotice(_run.Data.Index(col, row), cell);
    }

    void OnBattleRequested(GridMapRun.BattleAsk ask)
    {
        // 🔴 不实现战斗：只把请求转给桥接挂点；可选战斗走下面的「打 / 绕开」弹窗
        var bridge = BattleBridge;
        if (bridge != null) bridge(ask);
        else Debug.LogWarning("[GridMapUI] 战斗桥接未接入，请求已挂起（cell=" + ask.cellIndex + "）");
    }

    void OnOptionalBattleOffered(GridMapRun.BattleAsk ask)
    {
        int idx = ask.cellIndex;
        StaminaConfirmPopup.ShowChoice("战斗格",
            ask.elite ? "精英守在这里：打（高奖励）还是绕开？" : "前方有敌人：打还是绕开？",
            "迎战", "绕开",
            () => _run.AcceptOptionalBattle(idx),
            () => _run.DeclineOptionalBattle(idx),
            icon: ask.elite ? GetIcon(GridCellKind.Elite) : _battleIcon);
    }

    void OnGambleOffered(int cellIndex)
    {
        StaminaConfirmPopup.ShowChoice("赌格", "押上 " + GambleStake + " 押注？结果由经济侧结算。",
            "押注", "离开",
            () =>
            {
                bool win = GambleResolver != null ? GambleResolver(cellIndex, GambleStake) : false;
                if (GambleResolver == null)
                    Debug.LogWarning("[GridMapUI] 赌格结算未接入（TODO），本格按未中奖消耗");
                _run.ResolveGamble(cellIndex, win, GambleStake);
            },
            null);
    }

    void OnCampOffered(int cellIndex)
    {
        StaminaConfirmPopup.ShowChoice("营地", "休息到天亮？体力回满并设检查点。",
            "休息", "继续赶路", () => _run.RestAtCamp(), null);
    }

    void OnQuestNodeCompleted(int cellIndex)
    {
        UIManager.Instance?.ShowToast("任务节点完成，已推进任务链。");
        // 索引已推进：自动罗盘立刻改指下一个节点（最后一环走完 → 内部自动收起）
        if (_autoGuide) AutoGuideToCurrentQuest();
    }

    void OnChapterCompleted()
    {
        _autoGuide = false;
        ClearPath();
        var h = OnChapterCompletedUI;
        if (h != null) h();
    }

    void OnFogChanged()
    {
        RefreshFog();
    }

    // ─────────────────────────────────────────────────────────────
    // 拖拽（只动 content，不动 Canvas）
    // ─────────────────────────────────────────────────────────────

    public void OnBeginDrag(PointerEventData eventData) { _dragging = true; }

    public void OnDrag(PointerEventData eventData)
    {
        if (!_dragging || _content == null) return;
        float scale = _canvas != null && _canvas.scaleFactor > 0f ? _canvas.scaleFactor : 1f;
        _content.anchoredPosition += eventData.delta / scale;
        ClampContent();
        RefreshVisibleTiles();
    }

    public void OnEndDrag(PointerEventData eventData) { _dragging = false; }

    void Update()
    {
        if (!gameObject.activeSelf || _run == null) return;
        TickWalkActors(Time.unscaledDeltaTime);
        RefreshHp();
        RefreshPhaseText();

        if (_selectedQuest < 0) return;
        _pulseAlpha = 0.35f + 0.65f * Mathf.PingPong(Time.unscaledTime * 1.6f, 1f);
        GridMapTile tile = FindActiveTile(_selectedQuestCell);
        _selectedTile = tile;
        if (tile != null) tile.ApplyQuestHighlight(true, _pulseAlpha);
    }

    // ─────────────────────────────────────────────────────────────
    // 小工具
    // ─────────────────────────────────────────────────────────────

    static Image MakeImage(Transform parent, string name, Sprite sprite)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Image));
        go.transform.SetParent(parent, false);
        var img = go.GetComponent<Image>();
        img.sprite = sprite;
        img.raycastTarget = false;
        return img;
    }

    static Text MakeText(Transform parent, string name, int size, TextAnchor anchor, Color color)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        var t = go.AddComponent<Text>();
        t.font = GameFonts.GetChinese();
        t.fontSize = size;
        t.alignment = anchor;
        t.color = color;
        t.raycastTarget = false;
        t.horizontalOverflow = HorizontalWrapMode.Wrap;
        t.verticalOverflow = VerticalWrapMode.Overflow;
        return t;
    }

    static void Stretch(RectTransform rt)
    {
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;
    }
}
