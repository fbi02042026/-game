using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 格子地图「地图本体」脚本：几何常量、贴图资源、地面/遮挡选图、格子池、视口刷新。
/// <para>🔴 2026-12-03 主人拍板「地图最好单独一个脚本」：地图这一层从 GridMapUI 主文件里独立出来，
/// 主文件只留交互 / 任务指引 / 走路 / HUD / 战斗桥接。改地图表现（换图、改间距、改池化范围）只看本文件。</para>
/// <para>· 只负责「把 GridMapData 画出来」，不读任务链、不掷点、不碰战斗；</para>
/// <para>· 只实例化视口内（含 ViewPad 像素余量）的格子，滚动时池化复用，40×34 也只在屏上留十几个节点；</para>
/// <para>· 分层容器在 <c>GridMapUI.Layers.cs</c>，本文件只管往层里塞节点。</para>
/// </summary>
public partial class GridMapUI
{
    // 🔴 拼接步进 2026-12-02 拍板，勿回退：
    //   素材实测顶面菱形 242×200、菱心 (127.5,127.5)；
    //   StepX = 半宽 121.5 收 2.5 = 119；StepY = 半高 100 − 每层下压 15 = 85。
    //   【2026-12-06 主人「地块被压的地方过多」】下压 35→15（StepY 65→85）：
    //   相邻行图像重叠 200−2×85 = 30px（原 70px），地块露出更多；每屏约 6 格。
    //   🔴 热区不跟着改：仍按图像菱形 121.5/100 判（GridMapTile.IsRaycastLocationValid），不是格心间距。
    //   见 Docs/《格子地图生成规则》_唯一口径_§3.4。
    const float StepX = 119f;
    const float StepY = 85f;
    const float ViewPad = 220f;
    /// <summary>地块菱形在屏幕上的半宽 / 半高（素材实测 242×200 → 121.5 / 100）。</summary>
    /// <para>internal：GridMapTile 点击热区与 ClampContent 共用同一几何真源，避免两处各写一份数字。</para>
    internal const float TileHalfW = 121.5f;
    internal const float TileHalfH = 100f;
    /// <summary>
    /// 【2026-12-03 主人拍板】默认镜头拉近：一屏约上下 6 格、左右 3 格。
    /// 同一条 col-row 线上相邻格屏幕间隔 = 2×StepY = 170 → 1064/170 ≈ 6.3，连头尾约 6 格；
    /// 同一条 col+row 线上相邻格间隔 = 2×StepX = 238 → 720/(238×1.5) ≈ 2.0，连头尾约 3 格。
    /// 🔴 只缩放 _content；StepX/StepY 是素材几何真源，绝不为调镜头去改。
    /// 【2026-12-06 主人反馈「离得有点近」】1.8→1.5 回退，视角拉远；【2026-12-06 主人要求】1.5→1 再拉远。
    /// </summary>
    const float DefaultContentScale = 1f;
    /// <summary>拖到边时允许露出的空白（px）：只留一口气，不给大片空地。</summary>
    const float EdgeMargin = 32f;
    const string TileDir = "UI/Art/格子地图/";

    static readonly string[] TileNames =
    {
        "grid_tile_forest_grass_01", "grid_tile_forest_grass_02", "grid_tile_forest_grass_03",
        "grid_tile_forest_grass_04", "grid_tile_forest_grass_05", "grid_tile_forest_grass_06",
        "grid_tile_forest_bare_01", "grid_tile_forest_bare_02", "grid_tile_forest_bare_03",
        "grid_tile_forest_bare_04", "grid_tile_forest_bare_05", "grid_tile_forest_stone_01",
        "grid_tile_forest_stone_02", "grid_tile_forest_stone_03",
    };

    // 0 悬崖 / 1-2 石 / 3-5 树 / 6-7 水（按 blockKind 选图）
    // 【2026-12-06 主人拍板「石门要跟装饰阻挡一样的加载方式」】8=entry 门图 / 9=bossgate 门图：
    // 门图从地面图数组挪进装饰图数组，走与树石完全相同的 BlockSpriteOf 路径（含 BlockLift/BlockScale）。
    static readonly string[] BlockNames =
    {
        "grid_block_forest_cliff_01",
        "grid_block_forest_rock_01", "grid_block_forest_rock_02",
        "grid_block_forest_tree_01", "grid_block_forest_tree_02", "grid_block_forest_tree_03",
        "grid_block_forest_water_01", "grid_block_forest_water_02",
        "grid_tile_forest_entry_01", "grid_tile_forest_bossgate_01",
    };

    // 【2026-12-04 主人拍板「云用 grid_fog_cloud 那张图」】未探索迷雾云雾贴图：单张 grid_fog_cloud
    Sprite _fogCloud;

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
        // 【2026-12-04 主人拍板「云用 grid_fog_cloud 那张图」】未探索迷雾用单张 grid_fog_cloud（与区域锁云同一张）
        _fogCloud = Load(TileDir + "grid_fog_cloud");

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
        // 【2026-12-06 主人拍板】主线=金杯感叹号（grid_icon_altar），支线=同款但感叹号染蓝（grid_icon_altar_blue），
        // 石座与周围碎屑保持原色；两格一眼可分，支线不再借主线图标。
        BindIcon(GridCellKind.SideQuest, "grid_icon_altar_blue");

        // 圆点由代码生成（与战斗 TargetIndicator.GenerateRingSprite 同口径），不新增美术文件。
        _dotSprite = GenerateDotSprite();
        // 【2026-12-03 探索层】采集点星光图标也由代码生成（不新增美术文件）
        InitSpotIcon();
        // 【2026-12-08 主人拍板】骰子抽奖点图标：复用命名页那张骰子图（PlayerNaming/dice，单 Sprite 导入），
        // 不在 TileDir 下故单独加载；缺图 LogError 不兜底（铁律 14）。
        var diceSprite = Load("UI/PlayerNaming/dice");
        _icons[GridCellKind.Dice] = diceSprite;
        _iconSizes[GridCellKind.Dice] = IconSizeOf(diceSprite);
    }

    /// <summary>
    /// 图标 PNG 的有效像素框（x, y自下而上, w, h），2026-12-03 用 PNG alpha 扫描实测。
    /// 🔴 预览脚本 map_render.py 是「先裁 bbox 再统一高 82」，旧 C# 直接拿 128×128 画布算，
    ///   实际可见图标小 20% 左右——这就是主人说「图标显示不对」的根因之一。
    ///   美术换图要同步这里；源图不是 128×128 时跳过裁剪，不硬套。
    /// </summary>
    static readonly Dictionary<string, Rect> IconContentRects = new Dictionary<string, Rect>
    {
        { "grid_icon_altar",   new Rect(15f,  5f, 97f, 118f) },
        { "grid_icon_altar_blue", new Rect(15f, 5f, 97f, 118f) },   // 支线：与主线同款同裁切框，仅感叹号染蓝
        { "grid_icon_boss",    new Rect( 5f, 18f, 118f, 92f) },
        { "grid_icon_camp",    new Rect( 5f, 23f, 118f, 83f) },
        { "grid_icon_chest",   new Rect( 5f,  6f, 118f, 117f) },
        { "grid_icon_corrupt", new Rect( 5f, 15f, 118f, 98f) },
        { "grid_icon_elite",   new Rect( 5f, 13f, 118f, 103f) },
        { "grid_icon_event",   new Rect( 5f, 14f, 118f, 101f) },
        { "grid_icon_gamble",  new Rect( 5f, 23f, 118f, 81f) },
        { "grid_icon_portal",  new Rect( 5f,  9f, 118f, 111f) },
        { "grid_icon_rest",    new Rect( 5f, 19f, 118f, 91f) },
        { "grid_icon_shop",    new Rect( 5f, 12f, 118f, 104f) },
    };

    /// <summary>加载图标并按有效像素裁出 Sprite（新实例，不改 Resources 原图），尺寸表随之按真实比例算。</summary>
    void BindIcon(GridCellKind kind, string file)
    {
        Sprite raw = Load(TileDir + file);
        Sprite use = raw;
        Rect bbox;
        if (raw != null && IconContentRects.TryGetValue(file, out bbox)
            && raw.texture.width == 128 && raw.texture.height == 128)
        {
            use = Sprite.Create(raw.texture, bbox, new Vector2(0.5f, 0.5f), raw.pixelsPerUnit);
            use.name = raw.name + "_content";
        }
        _icons[kind] = use;
        Vector2 size = IconSizeOf(use);
        // 【2026-12-06 主人「主线标志太小 放大一倍」】放大主线祭坛感叹号（Story），
        // 在 IconSizeOf 的 MaxWidth 截断之后乘，确保真·两倍。
        // 【2026-12-07 主人「任务标志太大缩小20%」】2f → 1.6f（原放大值 ×0.8）。
        // 【2026-12-08 主人「主线图标变大了为什么支线的没改」】支线蓝款与主线同款同尺寸：
        // 两者都用 grid_icon_altar 裁切框、都是任务标志，必须一样大，否则支线显得小一号。
        if (kind == GridCellKind.Story || kind == GridCellKind.SideQuest) size *= 1.6f;
        // 【2026-12-08 主人「精英和BOSS 营地这一批图片放大50%」】精英/Boss/营地 ×1.5，
        // 商店/休息/剧情/事件等其它图标一律不动；宝箱走独立实体尺寸也不动。
        else if (kind == GridCellKind.Elite || kind == GridCellKind.Boss || kind == GridCellKind.Camp) size *= 1.5f;
        _iconSizes[kind] = size;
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
            // 【2026-12-08 变体全开放】裸土 5 种 / 石路 3 种全可选；编辑器按 variant 直接选图
            case GridGroundKind.Bare:      return _tiles[6 + cell.variant % 5];              // bare_01~05
            case GridGroundKind.Stone:     return _tiles[11 + cell.variant % 3];             // stone_01~03
            case GridGroundKind.BareEdge:  return _tiles[cell.variant % 2 == 0 ? 8 : 10];    // bare_03/05
            case GridGroundKind.StoneEdge: return _tiles[13];                                // stone_03
            // 【2026-12-04 主人二次拍板】门图从地面层挪到装饰层画（跟树石一样上移 BlockLift）。
            // 地面层改垫普通草地（填门洞/台阶底部缝隙），门图本体只画一次、不双影。
            case GridGroundKind.Entry:     return _tiles[cell.variant % 6];                  // 门下垫草地
            case GridGroundKind.BossGate:  return _tiles[cell.variant % 6];                  // 门下垫草地
            default:                       return _tiles[cell.variant % 6];                  // grass_01~06
        }
    }

    /// <summary>
    /// 遮挡按 blockKind 选图；None 不叠层。
    /// 【2026-12-06 主人拍板「石门要跟装饰阻挡一样的加载方式」】entry/bossgate 门图已从 _tiles
    /// 挪进 _blocks（见 BlockNames 8/9）：本方法对门格返回装饰图数组里的门图本体，
    /// 与树/石/水共用同一条 _blocks 路径 + 同一套 BlockLift/BlockScale 规则；
    /// 相邻草地仍按 col+row 排序，不再截断台阶/拱门。
    /// </summary>
    Sprite BlockSpriteOf(GridCell cell)
    {
        if (cell.groundKind == GridGroundKind.Entry || cell.groundKind == GridGroundKind.BossGate)
        {
            // 门格：装饰图数组取门图本体（BlockNames 8/9），不再叠普通装饰
            if (_blocks == null || _blocks.Length <= 9) return null;
            return cell.groundKind == GridGroundKind.Entry ? _blocks[8] : _blocks[9];
        }
        if (_blocks == null || _blocks.Length == 0) return null;
        switch (cell.blockKind)
        {
            // 【2026-12-08】装饰用独立 blockVariant（编辑器可逐格指定树/石/水形态，不再跟地面变体串）
            case GridBlockKind.Tree:  return _blocks[3 + cell.blockVariant % 3]; // tree_01~03
            case GridBlockKind.Rock:  return _blocks[1 + cell.blockVariant % 2]; // rock_01/02
            case GridBlockKind.Water: return _blocks[6 + cell.blockVariant % 2]; // water_01/02
            case GridBlockKind.Cliff: return _blocks[0];                    // cliff_01
            default:                  return null;                          // None：不叠
        }
    }

    /// <summary>【2026-12-04 主人拍板「云用 grid_fog_cloud 那张图」】云雾贴图：单张 grid_fog_cloud。</summary>
    Sprite FogSpriteOf(GridCell cell)
    {
        return _fogCloud;
    }

    /// <summary>
    /// 遮挡缩放。🔴 2026-12-02 定稿：树/石/崖一律 1（不缩放）。
    /// <para>【2026-12-04 主人反馈】水面和石门需单独缩放：
    ///   · Water → 0.78：水块 256×256 全尺寸画会溢出菱形（242×200）压住相邻土块，缩到 200×200 收进菱形。
    ///   · Entry/BossGate → 0.5：门图素材画的是跨两格的宽拱门，全尺寸画占了一个多地块，缩半收进一格。
    /// </para>
    /// </summary>
    static float BlockScaleOf(GridCell cell)
    {
        if (cell.blockKind == GridBlockKind.Water) return 0.78f;
        // 【2026-12-06 主人拍板】石门与 Boss 门一起缩放：0.5→0.8（主人看截图「缩的太小了」）。
        // 门图虽与地块同为 256×256 图幅，但拱门素材横向铺满整张图，1:1 画会溢出格心横向间距
        // (StepX=119)、压到相邻地块。0.8 半宽 102 < 119，仍收在单格内。
        // 12-04 曾拍板取消 0.5 按 1f 画满，12-06 先改回 0.5、再按截图放大到 0.8。
        if (cell.groundKind == GridGroundKind.Entry || cell.groundKind == GridGroundKind.BossGate) return 0.8f;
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

    static int SortByDepth(GridMapTile a, GridMapTile b)
    {
        int da = a.Col + a.Row;
        int db = b.Col + b.Row;
        return da != db ? da.CompareTo(db) : a.Col.CompareTo(b.Col);
    }

    /// <summary>整盘归还格子节点（换章 / 重进图必须先做：旧节点按旧索引绑定）。</summary>
    void ResetTiles()
    {
        StopRipple();    // 上一章的涟漪必须停掉并让地块归位，否则新图开局地块是沉的
        ClearPath();
        for (int i = _active.Count - 1; i >= 0; i--)
        {
            _active[i].Recycle();
            _pool.Add(_active[i]);
        }
        _active.Clear();
        _activeIndices.Clear();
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

    void RefreshAll()
    {
        if (_run == null || _fog == null) return;
        RefreshVisibleTiles();
        RefreshFog();
        RefreshHp();
    }

    /// <summary>
    /// 按当前 content 位置与缩放重铺视口内的格子（只建屏幕里看得见的，滚出去的回池）。
    /// 🔴 content 缩到 s 后，格子的屏幕位置 = anchoredPosition + 格心×s，视口覆盖范围要按 s 反解，
    ///    否则放大到 1.5 倍后会出现「屏中间没格、屏外反而建了」。
    /// </summary>
    void RefreshVisibleTiles()
    {
        if (_run == null || _content == null) return;
        GridMapData data = _run.Data;
        // 【2026-12-03 过场】视口是屏幕坐标（不缩放），content 缩到 s：
        // 格子地图坐标 c 的屏幕位置 = ap + c*s，视口覆盖 [-vpW/2-pad, +vpW/2+pad]。
        // 反解 c ∈ [(-vpW/2-pad-ap.x)/s, (vpW/2+pad-ap.x)/s]；s=1 时与原逻辑完全等价。
        float s = ContentScale();
        float vpW = _viewport.rect.width > 1f ? _viewport.rect.width : 720f;
        float vpH = _viewport.rect.height > 1f ? _viewport.rect.height : 1100f;
        Vector2 ap = _content.anchoredPosition;
        float pad = ViewPad;   // 像素余量，留在屏幕空间，不随 s 缩放
        Rect bounds = new Rect((-vpW * 0.5f - pad - ap.x) / s, (-vpH * 0.5f - pad - ap.y) / s,
            (vpW + pad * 2f) / s, (vpH + pad * 2f) / s);

        bool tilesChanged = false;

        // 【2026-12-08 岛外云】先回收「不再是 Void / 已滚出视口」的云，再在绑定循环里逐格 ensure。
        // 与区域锁云同一节奏（先 Sweep 后 Ensure），保证云节点不会只增不减。
        if (_islandCloud != null)
        {
            _islandCloud.Sweep(
                idx => data.cells[idx].groundKind == GridGroundKind.Void,
                (cc, cr) =>
                {
                    Vector2 p = TileCenter(cc, cr);
                    return p.x >= bounds.xMin && p.x <= bounds.xMax && p.y >= bounds.yMin && p.y <= bounds.yMax;
                },
                data.cells.Length, data.cols);
        }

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
            tilesChanged = true;
        }

        // 再绑定视口内还没实例的格子
        for (int i = 0; i < data.cells.Length; i++)
        {
            Vector2 c = TileCenter(i % data.cols, i / data.cols);
            if (c.x < bounds.xMin || c.x > bounds.xMax || c.y < bounds.yMin || c.y > bounds.yMax) continue;
            if (_activeIndices.Contains(i)) continue;
            // 【2026-12-07 岛形轮廓】岛外格（groundKind=Void）整格不建 tile → 完全透明露出章节背景，
            // 形成浮空岛悬空效果；不绑定就不会画地面/遮挡/图标/雾（比逐个 sprite 返回 null 更干净）。
            if (data.cells[i].groundKind == GridGroundKind.Void)
            {
                // 【2026-12-08 主人「云托着地块」】岛外格不建地块，改铺一朵云（位置偏下）。
                if (_islandCloud != null) _islandCloud.EnsureForCell(i % data.cols, i / data.cols, i, c);
                continue;
            }

            GridMapTile tile = AcquireTile();
            // 【2026-12-03 主人拍板】值钱死胡同的路口借现有事件图当"里面有东西"暗示，不新增美术
            // 【2026-12-03 探索层】游荡怪蹲的格画精英图标（IconKindOf 统一出口）
            GridCellKind iconKind = IconKindOf(i);
            // 【2026-12-04 区域锁】锁区不画事件图标/底框（只留地块 + 阻挡）；解锁后重绑即恢复。
            if (_regionLock != null && _regionLock.IsCellLocked(i)) iconKind = GridCellKind.Walkable;
            tile.Bind(i % data.cols, i / data.cols, c, data.cells[i],
                GroundSpriteOf(data.cells[i]), BlockSpriteOf(data.cells[i]), BlockScaleOf(data.cells[i]),
                GetIcon(iconKind), GetIconSize(iconKind),
                FogSpriteOf(data.cells[i]),
                _fog.VisibilityOfIndex(i));
            // 【2026-12-04 入图涟漪】波前推进途中新绑定的格子按当前波前显现度缩放在场，避免"突然满显"露馅
            tile.SetAppear(RevealForBoundTile(i % data.cols, i / data.cols));
            _activeIndices.Add(i);
            tilesChanged = true;
        }

        // 【2026-12-04 区域锁云】只对视口内锁区格铺云：先回收失效节点，再逐格 ensure。
        if (_regionLock != null && _regionCloud != null)
        {
            _regionCloud.Sweep(_regionLock.IsCellLocked, data.cells.Length, data.cols);
            for (int i = 0; i < data.cells.Length; i++)
            {
                Vector2 cc = TileCenter(i % data.cols, i / data.cols);
                if (cc.x < bounds.xMin || cc.x > bounds.xMax || cc.y < bounds.yMin || cc.y > bounds.yMax) continue;
                if (!_regionLock.IsCellLocked(i)) continue;
                _regionCloud.EnsureForCell(i % data.cols, i / data.cols, i, cc);
            }
        }
        // 🔴 2026-12-02 分层：层间顺序固定、层内前排压后排；排序与置顶统一在 SortTilesByLayer。
        // 【2026-12-05 修闪烁】只在格子增减时重排，没变化就跳过——每帧 SetAsLastSibling 会触发 UI 重建。
        if (tilesChanged) SortTilesByLayer();

        // 【2026-12-06 主人「不要光」】重绑可见格时不再补任务格高亮。
        _selectedTile = FindActiveTile(_selectedQuestCell);
    }

    Sprite GetIcon(GridCellKind kind)
    {
        Sprite s;
        return _icons.TryGetValue(kind, out s) ? s : null;
    }

    /// <summary>
    /// 按文件名取图标（grid_map_event.csv 的 icon 列，路径固定 UI/Art/格子地图/）。
    /// 找不到报错一次并缓存 null，调用方回退格子类型的默认图标。
    /// </summary>
    Sprite GetIconByName(string name)
    {
        if (string.IsNullOrEmpty(name)) return null;
        Sprite s;
        if (_iconByName.TryGetValue(name, out s)) return s;
        s = Resources.Load<Sprite>(TileDir + name);
        _iconByName[name] = s;
        if (s == null) Debug.LogError("[GridMapUI] 缺图: " + TileDir + name);
        return s;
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
}
