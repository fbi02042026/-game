using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// 格子地图界面（运行时建树，挂主 Canvas，无独立 Canvas）。
/// <para>· 只读 GridMapRun / GridMapFog，绝不回写领域数据；所有写操作都走状态机的 public 方法；</para>
/// <para>· 只实例化视口内（含 1 格外扩，实际留 220px 余量）的格子，滚动时池化复用；</para>
/// <para>· 🔴 分层渲染（2026-12-02 主人示例图拍板）：地面 / 装饰 / 事件图标 / 圆点 / 角色 / 迷雾各挂独立层容器，</para>
/// <para>  层间固定顺序、层内按 col+row 排序——装饰整层压在地面之上，前排地面不再截断后排装饰根部；</para>
/// <para>  Blocked 格只叠遮挡图且绝不带事件图标；迷雾顶层按状态整块切色不闪烁。</para>
/// <para>· 点击反馈 = GridMapTargetMarker：从上方落下 + 缩小 + 淡出后消失，只标出"点的是哪一格"，不指向；</para>
/// <para>· 路线指引 = 沿 A* 路径的均匀圆点（贴地 LayerDots）：整条常驻到走完再清，不是箭头；</para>
/// <para>· 进图默认不画圆点、不播点击标记，只在玩家主动点格子时出现。</para>
/// </summary>
public partial class GridMapUI : MonoBehaviour, IBeginDragHandler, IDragHandler, IEndDragHandler
{
    // 🔴 2026-12-03 主人拍板「地图最好单独一个脚本」：几何常量（StepX/StepY/TileHalfW/…）、
    //    贴图表（TileNames/BlockNames）、地面/遮挡选图、格子池、视口刷新全部搬到 GridMapUI.Map.cs；
    //    本文件只留交互、任务指引、走路、HUD、战斗桥接。改地图表现去 Map.cs，别往这里堆。

    /// <summary>路径圆点边长（贴地显示，沿 A* 每格一个，间距随格心天然均匀；贴图自带深色描边，放大到 44px 便于在浅色地块上看清）。</summary>
    const float PathDotSize = 44f;
    const float HpWidth = 360f;
    const float HpHeight = 24f;
    const int GambleStake = 10; // TODO：押注额走经济侧配表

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
    /// <summary>区域锁运行状态（见前后文）全局唯一出口。</summary>
    GridMapRegionLock _regionLock;
    /// <summary>【2026-12-05 钥匙制】钥匙钱包：任务+1、遭遇战胜15%掉、全区开后不掉。</summary>
    GridMapKeyWallet _keyWallet;
    /// <summary>锁区云遮盖层（按格心铺展，80% 不透 + 缓漂 + 缓落动态）。</summary>
    GridMapRegionCloud _regionCloud;
    Canvas _canvas;
    RectTransform _viewport;
    RectTransform _content;
    GridMapHud _hud;
    /// <summary>章节虚化背景（铺满视口、垫在地图下面、不随拖拽动）。</summary>
    Image _chapterBg;
    /// <summary>暗角遮罩：视口边缘渐暗，给地图四周加限定边界感（2026-12-06 主人「不要大片背景」）。</summary>
    Image _vignette;
    /// <summary>玩家出屏指示（头像+指向箭头，挂 Viewport 下，不随 content 移动）。</summary>
    GridMapOffscreenIndicator _offscreen;
    Image _hpFill;
    Text _phaseText;

    readonly List<GridMapTile> _active = new List<GridMapTile>();
    readonly List<GridMapTile> _pool = new List<GridMapTile>();
    readonly HashSet<int> _activeIndices = new HashSet<int>();
    readonly List<Image> _dotPool = new List<Image>();

    Sprite[] _tiles;
    Sprite[] _blocks;
    readonly Dictionary<GridCellKind, Sprite> _icons = new Dictionary<GridCellKind, Sprite>();
    readonly Dictionary<GridCellKind, Vector2> _iconSizes = new Dictionary<GridCellKind, Vector2>();
    /// <summary>按文件名缓存的图标（事件表 icon 列用）；null 也缓存，避免每格刷错误日志。</summary>
    readonly Dictionary<string, Sprite> _iconByName = new Dictionary<string, Sprite>();
    Sprite _dotSprite;
    Sprite _battleIcon;
    /// <summary>本局已经弹过告知窗的格子（同一格只弹一次，回头路不骚扰）。</summary>
    readonly HashSet<int> _noticeShown = new HashSet<int>();

    int _selectedQuest = -1;
    int _selectedQuestCell = -1;
    GridMapTile _selectedTile;
    float _pulseAlpha;
    bool _dragging;

    /// <summary>主线指引圆点：手动点当前主线节点后点亮，每走一步按新位置重算；进图默认关。
    /// 🔴 2026-12-08 主人澄清：「罗盘」专指遇敌概率减半的付费道具（GridMapRun.CompassRemain），
    /// 与本字段无关；本字段一律叫「指引圆点」。</summary>
    bool _autoGuide;
    /// <summary>当前指引格不可达只报一次（换目标时复位），避免每步刷屏。</summary>
    bool _guideUnreachableLogged;
    /// <summary>【2026-12-05 指引箭头】玩家静止计时（秒）；超过 3 秒自动亮罗盘。</summary>
    float _standStillTime;
    /// <summary>【2026-12-05 指引箭头】罗盘是否由玩家手动触发（点任务条/点任务格）：手动触发后走路不自动清。</summary>
    bool _guideManuallyTriggered;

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
            // 【2026-12-04 修复】进图先盖 loading 遮罩（GridMapEntryLoading 复用 LoadingUI 预制体，
            // 自带 Canvas、sortOrder=Loading），下一帧才开图。此时若用 FindObjectOfType<Canvas>()
            // 抓到 loading 的 Canvas，地图 UI 就会被挂进遮罩节点；1 秒后遮罩自毁会把地图一起
            // 销毁 —— 表现就是「loading 走完退回冒险界面，看不到地图」。
            // 必须显式挂到 GuildHallUI 主 Canvas（与 UICanvasSetup.ResolveUiCamera 同一口径）。
            if (GuildHallUI.Instance != null)
                parent = GuildHallUI.Instance.GetComponentInParent<Canvas>()?.transform;
            if (parent == null)
            {
                Canvas c = FindObjectOfType<Canvas>();
                parent = c != null ? c.transform : null;
            }
        }
        if (parent == null)
        {
            Debug.LogError("[GridMapUI] 找不到 Canvas，格子地图界面无法构建");
            return null;
        }
        var go = new GameObject("GridMapUI", typeof(RectTransform));
        go.transform.SetParent(parent, false);
        // 【2026-12-04 诊断】确认地图挂到了哪个 Canvas；若这里是 GridMapLoading 就是旧竞态复发。
        Debug.Log("[GridMapUI] 挂载 parent=" + parent.name +
                  " canvas=" + (go.GetComponentInParent<Canvas>() != null ? go.GetComponentInParent<Canvas>().name : "null"));
        Stretch(go.GetComponent<RectTransform>());
        Instance = go.AddComponent<GridMapUI>();
        Instance.Build();
        return Instance;
    }

    /// <summary>
    /// 显示地图。playIntro=true 只在首次进图传（GridMapBattleSession.EnterChapter），
    /// 战斗返回 / 体力不足恢复均默认 false，避免每次都重播过场。
    /// </summary>
    public static void Show(GridMapRun run, GridMapFog fog, bool playIntro = false,
        GridMapCostumeSnapshot costume = null)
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
        // 【2026-12-04 区域锁】运行时状态唯一出口：注入 CanEnter 钩子；换章重进都重建一份。
        // 【2026-12-05 钥匙制】区域解锁改为钥匙制：不再按任务进度自动解锁，改为玩家花钥匙手动开。
        ui._regionLock = new GridMapRegionLock(run.Data, run.QuestCount);
        ui._keyWallet = new GridMapKeyWallet(ui._regionLock);
        if (ui._regionCloud != null) ui._regionCloud.ResetAll();
        // 【2026-12-08 岛外云】换章 / 重进：旧章的云按旧格心绑定，必须先归还池。
        if (ui._islandCloud != null) ui._islandCloud.ResetAll();
        ui.Subscribe();
        ui.gameObject.SetActive(true);
        ui.transform.SetAsLastSibling();
        if (ui._hud != null) { ui._hud.Show(); ui._hud.RefreshKeyCount(0); }   // 【2026-12-05】进图初始化钥匙计数
        ui.ApplyChapterBg();   // 换章 / 首次进图都按当前章节重取一张
        // 顶条资源（金币/钻石/体力）走项目唯一资源条，借到本页；Hide 时归还（成对）。
        // 【2026-12-03 主人拍板「要有金币 钻石和体力 方便玩家直接获取体力」】
        // 用 GoldDiaStamina 三列一排（体力列临时迁进条根，否则被本页全屏遮罩盖住）；
        // 体力加号随列一起搬进来，点它 = 顶条同一条购买链 ResourceAdRewards.TryClaimStamina。
        // 【2026-12-04 修复】必须在 ApplyChapterBg 之后调：ChapterBg 铺满整屏，
        // 先调 Show 会被 ChapterBg 盖住（Show 里 SetAsLastSibling 虽在 ChapterBg 之后建，
        // 但 ApplyChapterBg 可能改 ChapterBg 属性覆盖条）。
        // 【2026-12-10 主人拍板「探索地图上只有钻石和探索币两个资源条」】
        bool stripOk = ResourceStrip.Show(ui.transform, ResourceStrip.Mode.DiamondMileage);
        Debug.Log("[GridMapUI] ResourceStrip.Show=" + stripOk + " hud=" + (ui._hud != null));
        // 【2026-12-06 修复】ResourceStrip.Show 会把自身置顶，盖住 HUD 的右上角按钮（撤离/设置）。
        // 把 HUD 拉回最上层，确保按钮可点。
        if (ui._hud != null) ui._hud.transform.SetAsLastSibling();
        // 云层按章开关：chapter_theme_map 表 clouds 列驱动（off=无云，其余=有云），换章即生效（2026-12-03 主人要求）
        int cloudChapter = ChapterManager.Instance != null ? ChapterManager.Instance.currentChapter : 1;
        GridMapCloudLayer.SetEnabled(ChapterThemeMapTable.CloudsEnabled(cloudChapter));
        // 换章 / 重进：停走路、棋子直接落位；回城时带上战斗穿戴快照，避免"只有人没有装备"
        ui.ResetWalkActors(costume);
        // 🔴 2026-12-03：默认拉近到 1.5 倍，必须在 CenterOnPlayer / ClampContent 之前设好，
        // 否则按 scale=1 算出来的落点会把玩家顶出屏幕（CenterOnPlayer/ClampContent 现已按 scale 反算）。
        ui._content.localScale = Vector3.one * DefaultContentScale;
        ui.CenterOnPlayer();
        // 【2026-12-03 主人拍板】出生点周边固定揭开（不走天气/夜晚减半径），
        // 配合 GridMapDefs.OpenSpawnArea 挖开的 5 格菱形 + CarveBaseCamp 5×5 方形，出生即看得见、走得开。
        // 【2026-12-04 主人反馈「初始区域应该是打开的 怎么才这么几个地块打开了」】半径 3→6，初始区域大面积可见，事件图标随之显示。
        ui._fog.RefreshVisible(ui._run.CurCol, ui._run.CurRow, 6);
        // 【2026-12-04 诊断】出生点迷雾揭开后抽查：中心格 + 半径2边缘格
        Debug.Log("[GridMapUI] 迷雾揭开: 中心(" + ui._run.CurCol + "," + ui._run.CurRow + ") 中心可见=" + ui._fog.VisibilityOfIndex(ui._run.Data.Index(ui._run.CurCol, ui._run.CurRow)));
        ui.RefreshAll();
        ui.RefreshPhaseText();
        // 【2026-12-03 主人拍板】🔴 进图不要一上来就画圆点路径/高亮任务格。
        // 圆点只在玩家主动点格子或任务节点时出现；玩家走一步消一个。
        ui._autoGuide = false;
        ui.ClearPath();
        ui.RebuildCritterViews();   // 【2026-12-03 小生物】按 run 状态重建装饰实体（回战斗/换章重进都恢复）
        ui.RebuildMonsterViews();   // 【2026-12-07 地块小怪】按 run 状态重建可见怪（已打赢的不再画）
        // 【2026-12-04 主人拍板】去掉"从地图中间推近到玩家"的过场：直接就是 CenterOnPlayer 定好的玩家落点。
        // 入图涟漪改成"地块从玩家格一圈圈出现"：首次进本章在这里起波，战斗返回 / 体力不足恢复（playIntro=false）
        // 不播——那些格子保持满显。🔴 不再调 PlayIntro（推近协程休眠保留，见 GridMapUI.Intro.cs）。
        if (playIntro) ui.TryPlayRipple();
        // 【2026-12-06 主人纠正「格子地图还是播放主界面的背景音乐怎么没改」】
        // 进格子地图 = 关卡图语义，切到专用曲「战后小歇」(bgm_stage_select)。
        // Show 是格子地图唯一开图/回图出口（首次进 / 体力不足恢复 / 战后回图都走它），
        // 曲子切换钉在这里一处；同曲 Play 内部 return，回图重进不会重播淡入。
        // 🔴 不用 SetPending：这里不走场景 loading，直接 Play 即可；静音期（战斗中）Play 自带拦截。
        GameBgm.Play(GameBgm.Track.StageSelect);
    }

    public void Hide()
    {
        SkipIntro();   // 收起地图时先把过场收尾，别把 content 缩放留在半路
        StopRipple();  // 涟漪中途收起：格子必须归位，否则下次进图地块是沉的
        if (_player != null) _player.Hide();   // 停玩家棋子的离屏相机渲染，省开销
        if (_marker != null) _marker.Hide();   // 收起点击落标，避免下次进图残留
        Unsubscribe();
        ResourceStrip.Release();   // 与 Show 里的 Show 成对：资源条归还主界面顶条
        if (_hud != null) _hud.Hide();
        gameObject.SetActive(false);
    }

    /// <summary>
    /// 【2026-12-05 钥匙制】格子地图遭遇战胜回调：由 GridMapBattleSession.TryFinish(won=true) 调用。
    /// 发钥匙（15% 掉 1），刷新 HUD 钥匙计数。
    /// </summary>
    public void NotifyGridBattleWon()
    {
        if (_keyWallet == null) return;
        _keyWallet.OnEncounterWon();
        if (_hud != null) _hud.RefreshKeyCount(_keyWallet.Count);
    }

    void Build()
    {
        _canvas = GetComponentInParent<Canvas>();
        LoadResources();

        // 【2026-12-04 主人反馈「顶部那一条深色的是什么 去掉头像和资源那个底条」】
        // Dim 不再铺满整屏：顶部 HUD 区域（132px）不盖深色，让主界面顶条透出来。
        // 底部 84px 仍保留 Dim（主界面底部导航条不需要透出）。
        var dimGo = new GameObject("Dim", typeof(RectTransform), typeof(Image));
        dimGo.transform.SetParent(transform, false);
        var dim = dimGo.GetComponent<Image>();
        dim.color = new Color(0.04f, 0.05f, 0.08f, 1f);
        dim.raycastTarget = true;
        var dimRt = dim.rectTransform;
        dimRt.anchorMin = Vector2.zero;
        dimRt.anchorMax = Vector2.one;
        dimRt.pivot = new Vector2(0.5f, 0.5f);
        dimRt.offsetMin = Vector2.zero;
        dimRt.offsetMax = new Vector2(0f, -132f);   // 顶部 132px 不盖（Dim 独立留边）

        // 🔴 章节虚化背景：全屏铺 root（2026-12-06 主人拍板「我要的全屏的」；此前误当视口铺，
        //    且居中坐标换算差半屏 → 大部分出屏看不见，根因见 ApplyChapterBg 注释），
        //    父节点是 root（不是 _viewport），顺序在 Dim 之后、Viewport 之前。
        //    cover 尺寸由 ApplyChapterBg 按 root rect 算，超出部分自然在屏外。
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
        // 【2026-12-06 主人「玩家移动的时候有被裁的痕迹 把mask放大点」】
        // 只把裁切框四周外扩，不动 Viewport 自身 rect ——
        // 地图/云层/HUD 布局一律不变，棋子走到视口边缘时形象不再被切头切脚。
        // 【2026-12-06 二次「把玩家裁切的区域再放大点」】48→96，配合走路不自动回中，给棋子更大活动余量。
        var vpMask = vpGo.GetComponent<RectMask2D>();
        vpMask.padding = new Vector4(-96f, -96f, -96f, -96f);
        // 【2026-12-06 主人「玩家出屏后出现头像和箭头指向」】出屏指示器挂 Viewport 下（content 的兄弟），
        // 用 viewport 局部坐标；必须在 _viewport 赋值后建。
        _offscreen = GridMapOffscreenIndicator.Create(vpGo.transform);
        _viewport = vpGo.GetComponent<RectTransform>();
        _viewport.anchorMin = Vector2.zero;
        _viewport.anchorMax = Vector2.one;
        // 🔴 右侧不再留 216：原来那 216 是给自建的「任务链」面板让位的，
        //    主人 2026-12-02 拍板「任务链是主界面左边那个，不是让你新加的」→ 面板已删，地图铺满屏。
        _viewport.offsetMin = new Vector2(0f, 84f);
        _viewport.offsetMax = new Vector2(0f, 0f);   // 视口顶贴屏顶（top=0）
        _viewport.pivot = new Vector2(0.5f, 0.5f);

        // 【2026-12-06 主人「不要大片背景」】暗角遮罩：边缘渐暗给地图加限定感；中间透明不遮地图 tiles。
        // 【12-06 修「最下面一行拼接痕迹」】原挂 Viewport：Viewport 底部 offsetMin.y=84 留白段没有暗角，
        // 露出亮青色 ChapterBg，与视口内被暗角压暗的背景形成一条水平分界线。改挂 root 全屏 Stretch，
        // 底部同压；SetSiblingIndex 插到 Viewport 之前，保持"暗角只压背景、不压地图 tiles"的层级不变。
        var vigGo = new GameObject("Vignette", typeof(RectTransform), typeof(Image));
        vigGo.transform.SetParent(transform, false);
        vigGo.transform.SetSiblingIndex(vpGo.transform.GetSiblingIndex());
        _vignette = vigGo.GetComponent<Image>();
        _vignette.raycastTarget = false;
        _vignette.type = Image.Type.Simple;
        _vignette.preserveAspect = false;
        _vignette.sprite = GenerateVignetteSprite();
        // 【2026-12-06 三次修「背景怎么还是黑的」】暗角 sprite 在半径 0.75 外 alpha=1，
        // 之前 color.a=1 整片压黑、0.32 又偏重；背景已提亮到 0.62，暗角收到 0.22 只做收边，
        // 不再往黑里压。
        _vignette.color = new Color(0.02f, 0.03f, 0.05f, 0.22f);
        Stretch(vigGo.GetComponent<RectTransform>());

        var contentGo = new GameObject("Content", typeof(RectTransform));
        contentGo.transform.SetParent(_viewport, false);
        _content = contentGo.GetComponent<RectTransform>();
        _content.anchorMin = _content.anchorMax = new Vector2(0.5f, 0.5f);
        _content.pivot = new Vector2(0.5f, 0.5f);
        _content.sizeDelta = Vector2.zero;
        _content.anchoredPosition = Vector2.zero;

        // 🔴 分层容器：地面 / 装饰 / 图标 / 角色 / 迷雾，层间固定顺序，层内再按深度排序。
        BuildLayerContainers();
        // 🔴 区域锁云层：挂在 _content 下、在图标层之上（按格心铺展），在 Actor 之下。
        // 【2026-12-08 岛外云落地后层数+1】siblingIndex 3→4：
        // IslandCloud(0)/Ground(1)/Block(2)/Icon(3) 之后、Critter(4) 之前。
        _regionCloud = GridMapRegionCloud.Create(_content, 4);
        BuildWalkActors();

        // 飘动的云 + 云形半透阴影（2026-12-03 主人要求）：屏幕空间层，挂 Viewport 下、Content 之后，
        // 压在地图上、被 RectMask2D 裁在地图区内、HUD 之下；漂移/回绕/云影自管，见 GridMapCloudLayer。
        GridMapCloudLayer.Create(_viewport);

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
            _run.OnWanderRelocated += OnWanderRelocatedUi;   // 【2026-12-03 探索层】
            _run.OnExploreMilestone += OnExploreMilestoneUi;
            _run.OnMonsterPounce += OnMonsterPounceUi;       // 【2026-12-07 地块小怪】靠近时扑击
        }
        if (_fog != null) _fog.OnChanged += OnFogChanged;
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
            _run.OnWanderRelocated -= OnWanderRelocatedUi;   // 【2026-12-03 探索层】
            _run.OnExploreMilestone -= OnExploreMilestoneUi;
            _run.OnMonsterPounce -= OnMonsterPounceUi;       // 【2026-12-07 地块小怪】
        }
        if (_fog != null) _fog.OnChanged -= OnFogChanged;
    }

    void OnDestroy()
    {
        Unsubscribe();
        if (Instance == this) Instance = null;
    }

    // ─────────────────────────────────────────────────────────────
    // 视口 / 池化 / 绘制
    // ─────────────────────────────────────────────────────────────

    void CenterOnPlayer()
    {
        if (_run == null || _content == null) return;
        // 屏幕位置 = ap + 格心×s；让玩家格落在视口中心 → ap = -格心×s
        _content.anchoredPosition = -TileCenter(_run.CurCol, _run.CurRow) * ContentScale();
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
        _chapterBg.material = AdventureUI.NewStageBlurMaterial;
        _chapterBg.color = Color.white;

        // 【2026-12-06 三次修「渲染了但看不见 / 主人要全屏」】
        // 旧 bug：把「视口中心」按父级左下角坐标 (84+rootH)/2=682 直接写进 anchoredPosition，
        // 但锚点是父级中心、anchoredPosition 相对锚点度量 → 整张模糊图被上移 rootH/2（半屏），
        // 大部分跑到屏外，只剩顶部一条透出来（先前「只有上面显示 下面黑的」真因）。
        // 【主人拍板】背景要全屏：cover 基准改为整个 root；锚点=父中心 ⇒ offset 写 0 即全屏居中。
        // 资源条/HUD 是 root 内后建兄弟节点，绘制在背景之上，不会被盖住。
        RectTransform host = _chapterBg.rectTransform.parent as RectTransform;
        float rw = host != null && host.rect.width > 1f ? host.rect.width : 720f;
        float rh = host != null && host.rect.height > 1f ? host.rect.height : 1280f;
        float aspect = sp.rect.width / Mathf.Max(1f, sp.rect.height);
        // cover：宽高各自取"能盖满"的那一档，短边不露底
        float w = Mathf.Max(rw, rh * aspect);
        float h = Mathf.Max(rh, rw / aspect);
        _chapterBg.rectTransform.sizeDelta = new Vector2(w, h);
        _chapterBg.rectTransform.anchoredPosition = Vector2.zero;   // 锚点=父中心 → 居父中心即全屏居中
    }

    /// <summary>
    /// 拖拽 / 居中的边界钳制。
    /// <para>🔴 边界 = 地块真实覆盖范围（菱形半宽 121.5、半高 100）+ <see cref="EdgeMargin"/> 一口气，
    ///   滑到头就停，不再像旧版那样按 ±160 的粗估矩形放出一大片空白（旧版 left/right 还写串了行列）。</para>
    /// </summary>
    void ClampContent()
    {
        if (_run == null || _content == null) return;
        // 【2026-12-03 过场】推镜轨迹由 IntroRoutine 自己算（全图中心→玩家格），
        // 此时钳制会把「拉远看全图」的位置拽回玩家附近，动画就废了。动画中跳过，
        // 结束由 CenterOnPlayer（scale 已归 1）正常钳制一次。
        if (_introPlaying) return;
        GridMapData data = _run.Data;
        float vw = _viewport.rect.width > 1f ? _viewport.rect.width : 720f;
        float vh = _viewport.rect.height > 1f ? _viewport.rect.height : 1100f;

        // 格心 x=(col-row)×StepX：最左 = row 最大、col=0；最右 = col 最大、row=0
        float minX = -(data.rows - 1) * StepX - TileHalfW;
        float maxX = (data.cols - 1) * StepX + TileHalfW;
        // 格心 y=-(col+row)×StepY：最高 = col+row==0；最低 = col+row 最大
        // 【2026-12-06 主人反馈「行走时被裁切」】棋子 RawImage 高 128、pivot 在底边，
        // 顶部超出格心 128px；原来 maxY 只留 TileHalfH(100)，滚到顶时棋子头被 RectMask2D 裁掉。
        // 补上棋子高度，让视口能多滚 128px，棋子完整可见。
        float minY = -(data.cols + data.rows - 2) * StepY - TileHalfH;
        float maxY = TileHalfH + GridMapPlayer.Height;

        // 🔴 2026-12-03：content 默认缩到 1.5 倍，格心/余量都要同乘 s 才是屏幕坐标。
        // 旧版按 s=1 算，放大后拖不到地图边缘、玩家也会被顶出屏幕。
        // 屏幕位置 = p + 格心×s；视口在「格心坐标」下覆盖 [(-v/2-p)/s, (v/2-p)/s]，要求别越过地块范围：
        //   (-v/2-p)/s >= minTile - m  →  p <= -minTile×s + m×s - v/2
        //   ( v/2-p)/s <= maxTile + m  →  p >= -maxTile×s - m×s + v/2
        float s = ContentScale();
        float m = EdgeMargin * s;
        float axMin = -maxX * s - m + vw * 0.5f;
        float axMax = -minX * s + m - vw * 0.5f;
        float ayMin = -maxY * s - m + vh * 0.5f;
        float ayMax = -minY * s + m - vh * 0.5f;

        Vector2 p = _content.anchoredPosition;
        // 地图比视口还窄/矮时：让地块包围盒中心落在屏幕中心（p 与格心反向，取负号）
        p.x = axMin > axMax ? -(minX + maxX) * 0.5f * s : Mathf.Clamp(p.x, axMin, axMax);
        p.y = ayMin > ayMax ? -(minY + maxY) * 0.5f * s : Mathf.Clamp(p.y, ayMin, ayMax);
        _content.anchoredPosition = p;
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
        _phaseText.text = label + " · " + _run.StepsToNextPhase + "步后变化 · 探索" + ExplorePercent() + "%";   // 【2026-12-03 探索层】零新节点挂百分比
    }

    // ─────────────────────────────────────────────────────────────
    // 任务链 / A* 指引
    // ─────────────────────────────────────────────────────────────

    /// <summary>手动点地图上的任务节点：点其它节点即接管指引（走一步即清）；点当前主线节点仍保持罗盘。</summary>
    public void SelectQuest(int questIndex)
    {
        // 【2026-12-03 补】点到当前主线节点 = 用户主动要罗盘：必须置 true，
        // 否则 OnRunCellEntered 里 _autoGuide 仍为 false，走一步就 ClearPath，和注释语义相反。
        // 进图默认仍是 false（Show 里关掉），所以"一上来就有指引"不受影响。
        bool isMainTarget = _run != null && questIndex == _run.QuestIndex;
        _autoGuide = isMainTarget;
        _guideManuallyTriggered = isMainTarget;   // 【2026-12-05】手动触发 → 走路不自动清
        ApplyQuestGuide(questIndex);
    }

    /// <summary>
    /// 【2026-12-05 指引箭头】点 HUD 任务条 → 铺指引圆点指向当前主线任务。
    /// 【2026-12-08 主人拍板「点主线任务条给指引 形象会自动走」】铺完圆点立刻沿 A* 自动走过去：
    /// 走 StartWalkTo 同一条链路（点哪走哪：圆点整条常驻、每步正常结算、
    /// 路上踩到必打格停下开打、走到格心再弹任务卡；走不过去弹 toast）。
    /// 🔴 术语口径：「罗盘」只属于遇敌概率减半的付费道具（GridMapRun.CompassRemain），
    /// 与指引无关；这里铺的统一叫「指引圆点」。
    /// </summary>
    public void ShowGuideFromHud()
    {
        if (_run == null || _run.IsChapterCompleted) return;
        int qi = _run.QuestIndex;
        if (qi < 0 || qi >= _run.QuestCount) return;
        _autoGuide = true;
        _guideManuallyTriggered = true;
        _standStillTime = 0f;
        AutoGuideToCurrentQuest();
        StartWalkTo(_run.Data.questIndices[qi]);
    }

    /// <summary>
    /// 进图自动指向当前主线节点；章节已完成 / 任务索引越界（-1）就彻底收起指引。
    /// <para>🔴 与「走一步即清」不同：这是指引圆点，每走一步都按新位置重算，直到主线全部走完。</para>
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

    /// <summary>指引唯一落点：高亮目标格 + 从玩家当前位置铺 A* 圆点。</summary>
    void ApplyQuestGuide(int questIndex)
    {
        if (_run == null || questIndex < 0 || questIndex >= _run.QuestCount) return;
        ClearPath();
        _selectedQuest = questIndex;
        _selectedQuestCell = _run.Data.questIndices[questIndex];
        _guideUnreachableLogged = false;
        // 【2026-12-06 主人「不要光」】不再点亮任务格，指引只留圆点。
        _selectedTile = FindActiveTile(_selectedQuestCell);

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
        DrawPathDots(path);
    }

    /// <summary>切走 / 到达即清：圆点路径与任务高亮都不常驻。</summary>
    public void ClearPath()
    {
        _selectedQuest = -1;
        _selectedQuestCell = -1;
        _selectedTile = null;
        for (int i = 0; i < _active.Count; i++) _active[i].ApplyQuestHighlight(false, 0f);
        for (int i = 0; i < _dotPool.Count; i++) _dotPool[i].enabled = false;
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

    Image GetDot(int i)
    {
        while (_dotPool.Count <= i)
        {
            var go = new GameObject("PathDot", typeof(RectTransform), typeof(Image));
            go.transform.SetParent(_dotLayer, false);
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.sizeDelta = new Vector2(PathDotSize, PathDotSize);
            var img = go.GetComponent<Image>();
            img.raycastTarget = false;
            img.enabled = false;
            _dotPool.Add(img);
        }
        return _dotPool[i];
    }

    /// <summary>路径圆点：沿 A* 每个目标格一个点，格心间距恒定 → 一条均匀点线；整条常驻到走完由 EndWalk 统一清。</summary>
    void DrawPathDots(List<int> path)
    {
        for (int i = 0; i < _dotPool.Count; i++) _dotPool[i].enabled = false;
        if (path == null || path.Count < 2 || _dotSprite == null || _run == null)
        {
            Debug.Log("[GridMapUI] DrawPathDots 跳过 path=" + (path == null ? "null" : path.Count.ToString()) + " dotSprite=" + (_dotSprite != null) + " run=" + (_run != null));
            return;
        }
        Debug.Log("[GridMapUI] DrawPathDots 画 " + path.Count + " 个点");

        int cols = _run.Data.cols;
        // 【2026-12-06 定稿】起点也画：整条路线从脚下铺到目标格，走的过程中不消点，
        // 避免"走一步少一点"让短路线一闪而过；收尾统一由 EndWalk 清。
        for (int i = 0; i < path.Count; i++)
        {
            Vector2 c = TileCenter(path[i] % cols, path[i] / cols);
            Image img = GetDot(i);
            img.enabled = true;
            img.sprite = _dotSprite;
            img.color = Color.white;   // 深色描边+浅色填充已烘进贴图，不再整体染色
            img.rectTransform.anchoredPosition = c;
            img.rectTransform.localEulerAngles = Vector3.zero;   // 圆点不指向
        }
    }

    /// <summary>代码生成「浅黄填充 + 深色描边」圆点贴图（不新增美术文件），浅色地块上也有清晰轮廓。</summary>
    static Sprite GenerateDotSprite()
    {
        const int size = 48;
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
        tex.filterMode = FilterMode.Bilinear;
        var px = new Color[size * size];
        float c = (size - 1) * 0.5f;
        float r = size * 0.5f;
        Color fill = new Color(1f, 0.88f, 0.38f, 1f);
        Color outline = new Color(0.12f, 0.10f, 0.08f, 1f);
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float dx = (x - c) / r;
                float dy = (y - c) / r;
                float d = Mathf.Sqrt(dx * dx + dy * dy);
                Color col = Color.Lerp(fill, outline, Mathf.SmoothStep(0.58f, 0.78f, d));
                col.a = 1f - Mathf.SmoothStep(0.78f, 1f, d);
                px[y * size + x] = col;
            }
        }
        tex.SetPixels(px);
        tex.Apply();
        return Sprite.Create(tex, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), 100f);
    }

    /// <summary>
    /// 【2026-12-06 主人「不要大片背景」】代码生成暗角贴图：中心透明、边缘渐暗，
    /// 铺在视口内 Content 之下，给地图四周加限定边界感（不新增美术文件）。
    /// </summary>
    static Sprite GenerateVignetteSprite()
    {
        const int size = 256;
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
        tex.filterMode = FilterMode.Bilinear;
        var px = new Color[size * size];
        float c = (size - 1) * 0.5f;
        float r = size * 0.5f;
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float dx = (x - c) / r;
                float dy = (y - c) / r;
                float d = Mathf.Sqrt(dx * dx + dy * dy);
                // 中心 0.35 半径内全透明；0.35→0.75 渐暗；0.75 外全黑
                float a = Mathf.SmoothStep(0.35f, 0.75f, d);
                px[y * size + x] = new Color(0f, 0f, 0f, a);
            }
        }
        tex.SetPixels(px);
        tex.Apply();
        return Sprite.Create(tex, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), 100f);
    }

    // ─────────────────────────────────────────────────────────────
    // 交互
    // ─────────────────────────────────────────────────────────────

    public void OnTileClicked(int col, int row)
    {
        if (_run == null) return;
        // 【2026-12-06 双指缩放】捏合中 / 刚结束 250ms 内的点击吞掉：两指快速点按不该触发走格
        if (_pinchActive || Time.unscaledTime - _pinchEndedAt < 0.25f) return;
        // 【2026-12-07】每次点击先清「强制弹任务卡」请求：只有点到任务点格才重新记（见下方 Story 分支）
        _questCardRequestIdx = -1;
        GridMapData data = _run.Data;
        int idx = data.Index(col, row);

        // 【2026-12-05 钥匙制】点未解锁区：弹钥匙解锁弹窗（够数就开/不够提示差几把），不铺路径、不走
        if (_regionLock != null && _regionLock.IsCellLocked(idx))
        {
            ShowRegionUnlockCard(GridMapDefs.RegionOf(data, idx));
            return;
        }
        // 【2026-12-08 主人「点击装饰物应该无反应也无法过去」】树/石/水/崖等阻挡格：
        // 整格静默吞掉点击——不播落点标记、不铺路线、不弹「过不去」提示。装饰格本来就走不过去，
        // 之前那句 toast 只会让人以为点错了。放在锁区分支之后：锁着的格仍走解锁弹窗。
        if (data.Get(col, row).kind == GridCellKind.Blocked) return;

        // 【2026-12-03 主人拍板】点它所在格它也跑掉：先吓跑（照常走路，玩家扑空），再落点击标记
        ScareCritterAt(col, row);

        // 【2026-12-03 主人拍板】点哪格就在哪格播一次"上方落下 + 缩小 + 淡出"标记，
        // 只确认落点、不指向；路线指引另走圆点，由 OnTileClickedWalk 画。
        if (_marker != null) _marker.PlayAt(TileCenter(col, row));

        // 【2026-12-08 主人「取消路口暗示」】路口不再画假 Event 图标，也不再点它弹传闻：
        // 否则点一个看着没图标的普通格却弹出"岔路口的传闻"，同样让人摸不着头脑。
        // ShowForkHint 实现与 forkHint 数据保留不删（项目铁律），只是这两个出口都断开。

        // 【2026-12-06 主人「点击地块不立即弹窗，移动到该地块再弹」】Story 格点击只选中罗盘指引、
        // 照常铺路走过去；任务卡改到玩家真正踩上该格时由 OnRunCellEntered → MaybeShowCellNotice 弹。
        // 【2026-12-07 主人「关闭弹窗后打不开 / 到了地块再弹」】点任务点格：
        //   · 已站在该格 → 立即重开任务卡；
        //   · 不在该格 → 记下格号走过去，到达该格格心时强制弹（见 MaybeShowCellNotice 的 force 分支）。
        if (_run.IsQuestCell(idx) && data.Get(col, row).kind != GridCellKind.Boss)
        {
            // 已站在任务点格上：点击直接重开任务卡（关掉后随时能再看）
            if (idx == _run.CurCellIndex) { ShowQuestNodeCard(idx); return; }
            for (int i = 0; i < data.questIndices.Count; i++)
                if (data.questIndices[i] == idx)
                {
                    SelectQuest(i);          // 罗盘指向该任务
                    break;
                }
            _questCardRequestIdx = idx;
        }

        // 【2026-12-05 支线】SideQuest 格点击触发：弹支线任务卡（复用 GridMapEventNotice）
        if (data.Get(col, row).kind == GridCellKind.SideQuest && !data.Get(col, row).consumed)
        {
            ShowSideQuestCard(idx);
            return;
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

        // 【2026-12-06 主人「点击地块不立即弹窗，移动到该地块再弹」】所有走得过去的地块一律点击直接铺路走；
        // 到达时由 OnRunCellEntered → MaybeShowCellNotice / 专属战斗·营地·赌格出口弹窗。未解锁区走不过去，前面已单独弹。
        if (NeedWalkConfirm(idx, data.Get(col, row)))
        {
            ShowWalkConfirm(col, row, idx);
            return;
        }

        // 🔴 2026-12-02 主人要求：点远处先落目标指示器，再沿 A* 一步步走过去（不是迈一步就到）。
        // 【2026-12-06 主人拍板】点击地块（箭头出现）时下沉一次作点击反馈；走路踩到地块不再下沉（见 Walk.cs StepOnce）。
        GridMapTile clicked = FindActiveTile(idx);
        if (clicked != null) clicked.PlayStepSink();
        OnTileClickedWalk(col, row, idx);
    }

    void OnRunCellEntered(int col, int row, GridCell cell)
    {
        // 【2026-12-05 指引箭头】玩家开始走：静止计时清零
        _standStillTime = 0f;
        // 【2026-12-06 防抖】走路中(_walking)任何来源把自动罗盘打开都不许清路线：
        // 手动点格铺的路线由 CoWalk 收尾统一清，中间被清 = 玩家看到「路线又没了」。
        // _walking 期间 _autoGuide 只会由 HUD 任务条/任务格等手动入口打开（手动入口走下面重算分支，不清）。
        // 【2026-12-06 约定】以后新增任何「自动罗盘」入口：必须照 ShowGuideFromHud 模式置
        // _guideManuallyTriggered=true（手动语义 = 走路不自动清、每步重算），
        // 并保证清路线只走这一行（带 !_walking 防抖）——否则清路线类回归会复活。
        if (_autoGuide && !_guideManuallyTriggered && !_walking) { _autoGuide = false; ClearPath(); }
        // 【2026-12-06 定稿】圆点路径整条常驻到走完：走的过程中不消点、不清路线，
        // 收尾统一由 EndWalk 清；只有主线指引（_autoGuide）按新位置重算剩余圆点。
        if (_autoGuide) AutoGuideToCurrentQuest();
        // 🔴 走一步揭一圈；迷雾只影响渲染，不进 TryWalk 的通行判定
        if (_fog != null) _fog.RevealAt(col, row, cell.weather, _run != null && _run.Phase == DayPhase.Night);
        _run.CheckExploreMilestone(ExplorePercent());   // 【2026-12-03 探索层】30/60/90 一次性发奖
        ScareNearbyCritters();   // 【2026-12-03 小生物】离玩家一格（八邻）就跑掉
        RefreshAll();         // 迷雾揭开、格子状态同步
        RefreshPhaseText();
        // 【2026-12-07 主人「到了任务点的地块再触发弹窗」】走路中先记下待弹格，
        // 由 CoWalk 在棋子真正走到该格格心后调 FlushPendingNotice 再弹（原来逻辑坐标一更新就弹，人还没到）。
        int enteredIdx = _run.Data.Index(col, row);
        if (_walking)
        {
            _pendingNoticeIdx = enteredIdx;
            _pendingNoticeCell = cell;
            _hasPendingNotice = true;
        }
        else MaybeShowCellNotice(enteredIdx, cell);
    }

    void OnBattleRequested(GridMapRun.BattleAsk ask)
    {
        // 【2026-12-06】走路中触发的战斗先缓存：TryWalk 一更新逻辑坐标就同步发请求，
        // 此时棋子视觉位置还在上一格滑行，直接切战斗会看到「人没到就开打」。
        // 由 CoWalk 等棋子走到触发格格心后，经 EndWalk → ForwardBattle 转发。
        if (_walking)
        {
            _deferredBattleAsk = ask;
            _hasDeferredBattle = true;
            return;
        }
        ForwardBattle(ask);
    }

    /// <summary>战斗请求转发唯一出口：地块上播完横条 → toast + 桥接。</summary>
    void ForwardBattle(GridMapRun.BattleAsk ask)
    {
        StartCoroutine(CoForwardBattle(ask));
    }

    /// <summary>
    /// 【2026-12-06】遭遇战横条移到「进战斗之前的地块上」播：棋子已走到触发格格心
    ///（走路缓存经 EndWalk 才进来），地图尚未收起。横滑条播完再转发桥接切战斗，
    /// 战斗场景内那次播放已删，避免同一条横幅播两遍。
    /// </summary>
    IEnumerator CoForwardBattle(GridMapRun.BattleAsk ask)
    {
        // 【2026-12-07 地块小怪】可见怪先扑一下（隐形伏击没实体，协程直接跳过），再播横条进战斗。
        yield return CoMonsterPounceIfAny(ask);
        // 【2026-12-03 主人拍板】遭遇战不确认：toast 提示一句直接进战斗（Boss 有战前剧情，不打扰）。
        // 【自检】toast 只给普通格（RollEncounter 只在 Walkable 上掷）——必打格玩家刚点过「过去打」
        // 确认，再喊一声「遭遇敌人」纯属复读。
        var toastCell = _run != null ? _run.Data.Get(ask.col, ask.row) : default(GridCell);
        if (!ask.boss && toastCell.kind == GridCellKind.Walkable)
            UIManager.Instance?.ShowToast("遭遇敌人！战斗开始！");

        yield return BattleWaveAnnounceUI.CoPlay(BattleWaveAnnounceUI.Kind.Encounter);

        // 🔴 不实现战斗：只把请求转给桥接挂点；可选战斗走下面的「打 / 绕开」弹窗
        var bridge = BattleBridge;
        if (bridge != null) bridge(ask);
        else Debug.LogWarning("[GridMapUI] 战斗桥接未接入，请求已挂起（cell=" + ask.cellIndex + "）");
    }

    void OnOptionalBattleOffered(GridMapRun.BattleAsk ask)
    {
        // 🔴 2026-12-08 主人「遇到遭遇怪不要弹窗，直接出现遭遇战来袭的图片然后进战斗」：
        // 可选战斗格到达后不再弹「有敌人/精英出没」确认窗，直接走 ForwardBattle
        // （播「遭遇战来袭」横条 → 桥接进战斗），与随机遇敌同一口径。
        // 支线线索目标 / 点击确认过的格子同样直接进战斗，无第二次询问。
        ForwardBattle(ask);
    }

    /// <summary>【2026-12-10 主人拍板】探索币 = ResourceType.Mileage（局外持久）。
    /// 原运行时内存 _gambleCoins（出图清零、与探索捡到的抽奖币两套账）已废，统一读 ResourceWallet 唯一真源。</summary>
    public static long GambleCoins
    {
        get
        {
            var data = SaveSystem.Instance?.Data;
            return data == null ? 0 : ResourceWallet.Get(data, ResourceWallet.ResourceType.Mileage);
        }
    }

    /// <summary>加探索币（战斗结算调用）。</summary>
    public static void AddGambleCoins(int amount)
    {
        if (amount <= 0) return;
        ResourceWallet.Add(ResourceWallet.ResourceType.Mileage, amount, save: true, notify: false);
        Debug.Log("[GridMapUI] 探索币 +" + amount + " → 余额 " + GambleCoins);
    }

    void OnGambleOffered(int cellIndex)
    {
        GridMapGambleUI.Show(pool =>
        {
            // 扣币 + 随机抽 buff + 品质
            if (GambleCoins < GridMapGambleUI.DrawCost)
            {
                UIManager.Instance?.ShowToast("探索币不足，去打几场赚回来");
                return;
            }
            ResourceWallet.TrySpend(ResourceWallet.ResourceType.Mileage, GridMapGambleUI.DrawCost);

            var poolDefs = GridMapGambleDefs.OfPool(pool);
            var rng = new System.Random(cellIndex * 733 ^ _run.Seed * 31 ^ _run.ChapterId * 104729);
            int pickIdx = rng.Next(poolDefs.Count);
            var def = poolDefs[pickIdx];
            var quality = GridMapGambleDefs.RollQuality(cellIndex * 17 ^ _run.Seed);

            // 显示结果
            GridMapGambleUI.ShowResult(def, quality, () =>
            {
                // TODO: buff 写入当前地图 buff 容器（后续接战斗 buff 注入）
                Debug.Log("[GridMapUI] 赌坊抽到 " + def.Name + " " + GambitDef.QualityName(quality));
                _run.ResolveGamble(cellIndex, true, GridMapGambleUI.DrawCost);
                RebindTileAt(cellIndex);
            });
        });
    }

    void OnCampOffered(int cellIndex)
    {
        StaminaConfirmPopup.ShowChoice("营地", "休息到天亮？体力回满并设检查点。",
            "休息", "继续赶路", () => _run.RestAtCamp(), null);
    }

    void OnQuestNodeCompleted(int cellIndex)
    {
        // 【2026-12-04 任务触发】到达新任务节点 → 推进 clear_stage 类主线任务（第 i 节点完成第 i-1 条）
        if (_run != null)
        {
            int nodeIdx = _run.QuestOrderIndexOf(cellIndex);
            if (nodeIdx > 0)   // 节点 0 不完成任何任务（第一条由节点 1 完成）
                MainQuestSystem.NotifyNodePassed(_run.ChapterId, nodeIdx);
        }
        UIManager.Instance?.ShowToast("任务节点完成，已推进任务链。");
        // 【2026-12-05 钥匙制】任务完成发钥匙（+1），不再自动解锁区域；玩家花钥匙手动开。
        if (_keyWallet != null)
        {
            _keyWallet.OnQuestCompleted();
            if (_hud != null) _hud.RefreshKeyCount(_keyWallet.Count);
        }
        // 索引已推进：自动罗盘立刻改指下一个节点（最后一环走完 → 内部自动收起）
        if (_autoGuide) AutoGuideToCurrentQuest();
    }

    /// <summary>
    /// 【2026-12-05 钥匙制】点锁区弹钥匙解锁弹窗：够数 → "解锁"按钮花钥匙开；不够 → 提示差几把。
    /// </summary>
    void ShowRegionUnlockCard(int region)
    {
        string name = RegionNameOf(region);
        int cost = GridMapKeyWallet.CostOf(region);
        int have = _keyWallet != null ? _keyWallet.Count : 0;
        string body = "解锁「" + name + "」需要 " + cost + " 把钥匙\n当前持有 " + have + " 把";

        if (have >= cost)
        {
            StaminaConfirmPopup.ShowChoice("区域解锁", body, "解锁", "取消",
                () =>
                {
                    if (_keyWallet != null && _keyWallet.TryUnlock(region))
                    {
                        RefreshAll();   // 撤云、恢复图标
                        UIManager.Instance?.ShowToast("「" + name + "」已解锁！");
                        if (_hud != null) _hud.RefreshKeyCount(_keyWallet.Count);
                    }
                },
                null);
        }
        else
        {
            int lack = cost - have;
            body += "\n钥匙不足，还差 " + lack + " 把";
            StaminaConfirmPopup.ShowNotice("钥匙不足", body, "知道了", null);
        }
    }

    /// <summary>五区显示名（定稿 §6：营地/林地/裂谷/遗迹/Boss 门）。</summary>
    static string RegionNameOf(int region)
    {
        switch (region)
        {
            case 0: return "起始营地";
            case 1: return "林地";
            case 2: return "裂谷";
            case 3: return "遗迹";
            case 4: return "首领之门";
            default: return "未知区域";
        }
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

    public void OnBeginDrag(PointerEventData eventData)
    {
        // 【2026-12-06 双指缩放】捏合期间的单指拖拽事件直接吞掉，避免与捏合抢 content 位移
        if (_pinchActive) return;
        // 过场中拖地图 = 玩家等不及，直接把镜头收尾到玩家格，再正常开始拖（不吞输入）
        SkipIntro();
        _dragging = true;
    }

    public void OnDrag(PointerEventData eventData)
    {
        if (_pinchActive || !_dragging || _content == null) return;
        float scale = _canvas != null && _canvas.scaleFactor > 0f ? _canvas.scaleFactor : 1f;
        _content.anchoredPosition += eventData.delta / scale;
        ClampContent();
        RefreshVisibleTiles();
    }

    public void OnEndDrag(PointerEventData eventData) { _dragging = false; }

    void Update()
    {
        if (!gameObject.activeSelf || _run == null)
        {
            // 地图收起时双指可能还按着：复位捏合状态，否则下次开图 OnBeginDrag 被永久吞掉
            _pinchActive = false;
            return;
        }
        // 【2026-12-06 双指缩放】必须在涟漪/走路之前：捏合改的是 _content 缩放与位移，
        // 先落定再让涟漪/棋子按最终位置算，避免一帧错位。
        TickPinch();
        // 【2026-12-03】入图涟漪：必须排在 TickWalkActors 之前 —— 棋子 Tick 会把
        // 「落点 + 涟漪位移」一次性写进 RectTransform，先算位移才不会晚一帧。
        // 也必须排在下面 _selectedQuest 早退之前，否则没选任务时涟漪不动。
        UpdateRipple(Time.unscaledDeltaTime);
        if (_regionCloud != null && _regionCloud.HasActive) _regionCloud.Tick(Time.unscaledDeltaTime);
        TickWalkActors(Time.unscaledDeltaTime);
        // 【2026-12-06 主人「玩家出屏后出现头像和箭头指向」】走路不回中后玩家会出屏，
        // 每帧按玩家在 viewport 的位置决定指示器显隐/贴边/箭头方向。
        if (_offscreen != null && _content != null)
        {
            Vector2 pp = _content.anchoredPosition + TileCenter(_run.CurCol, _run.CurRow) * ContentScale();
            _offscreen.Tick(pp, _viewport.rect.width, _viewport.rect.height);
        }
        TickCritters(Time.unscaledDeltaTime);   // 【2026-12-03 小生物】待机帧动画 + 逃跑插值 + 宝箱 shake/open
        TickMonsterViews(Time.unscaledDeltaTime);   // 【2026-12-07 地块小怪】迷雾压暗 + 涟漪显现（扑击由协程接管）
        RefreshHp();
        RefreshPhaseText();

        // 【2026-12-08 主人「一上来就有线 我还没点格子呢」】取消闲置 3 秒自动铺线：
        // 只有玩家主动点 HUD 主线任务条（ShowGuideFromHud → AutoGuideToCurrentQuest）才铺圆点，
        // 进图 / 站着不动都不再自动画路线。原有的 3 秒计时块保留不删（死代码，勿当现行流程），
        // 只是不再触发自动铺线；_standStillTime 仍每帧归零，避免留半截状态。
        _standStillTime = 0f;

        if (_selectedQuest < 0) return;
        // 【2026-12-06 主人「不要光」】任务格高亮彻底关掉：此前常亮淡黄光块已按主人要求撤除。
        // 保留 _selectedTile 绑定供 ClearPath 清理池化残留，不再给任何格子加高亮。
        _selectedTile = FindActiveTile(_selectedQuestCell);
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
