using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 格子地图精英格「俯视竞技场」表现层（2026-12-03 第三版，主人口径）：
/// <b>镜头/UI/背景一律不动（原来什么样就什么样）；战斗规则零改动。</b>
///
/// <para>本类只做六件事，OnDestroy 全量还原：</para>
/// 1) 置 <see cref="GridArena"/> 开关与场地中心（轴交换唯一真源：逻辑前进=世界 Y、车道=世界 X）；
///    Boss 两种形态（施法型/冲锋型）由怪种类自带（arena_elite_boss 表 form 列 → Monster.arenaIsCaster），
///    不再随机切换（主人 2026-12-04 拍板）；
/// 2) 摆出生点：玩家队伍在屏幕下方、Boss 线在上方（spawnPoint/endPoint 运行时重设，退出还原）；
/// 3) 镜头：ortho 收紧到场地尺度；位置交给 <see cref="GridArenaCommand"/> 拖拽（不跟随玩家）；
/// 4) 背景：预制体战斗背景同源的该章图 cover 铺满 + 材质球模糊（2026-12-05 主人拍板，替代旧拉伸法阵森林图）；
/// 5) 场上人物缩放 <see cref="GridArena.UnitScaleMul"/>、Boss 再乘 <see cref="GridArena.BossScaleMul"/>（Boss 要比人物大得多）；
/// 6) HUD 精简（主人拍板：这模式不要抽奖/装备界面，只留技能+头像，底栏往下移腾画面）。
/// </summary>
public sealed class TopDownArenaPresenter : MonoBehaviour
{
    const float ArenaOrtho = 8f;          // 镜头正交半高：视野 16 世界高
    const float FieldHalfY = 6f;          // 出生线/Boss 线距场地中心的世界 Y
    const float LaneHalf = 4.5f;          // 车道半宽（世界 X）：≈7-8 个人物宽度
    const float CamPanMargin = 2.2f;      // 镜头可拖出场地边界的余量
    const float HudShiftDown = 130f;      // 技能底栏下移量（px，参考分辨率 720×1280）
    const float DraftScanInterval = 0.5f; // 抽卡面板精简扫描节流

    static TopDownArenaPresenter _active;
    public static bool IsActive => _active != null;
    /// <summary>供 CameraFollow / GameConfig / WavePlanner 读取的俯视正交半高；NaN = 未启用。</summary>
    public static float ArenaOrthoSize = float.NaN;

    Camera _cam;
    Vector3 _camPosBefore;
    bool _followBefore;
    CameraFollow _follow;
    ParallaxBackground _parallax;
    bool _parallaxEnabledBefore;
    BattleManager _bm;
    Vector3 _spawnBefore, _endBefore;
    bool _spawnBeforeValid, _endBeforeValid;
    GameObject _bgGo;
    GameObject _cmdGo;
    bool _restored;

    // —— HUD 精简状态 ——
    RectTransform _skillBar;
    Vector2 _skillBarPosBefore;
    bool _skillBarMoved;
    readonly List<KeyValuePair<GameObject, bool>> _hiddenUi = new List<KeyValuePair<GameObject, bool>>();
    float _draftScanTimer;

    // —— 单位缩放还原表（怪物回池复用，退出必须除回去）——
    readonly Dictionary<Transform, Vector3> _scaledUnits = new Dictionary<Transform, Vector3>();

    /// <summary>战斗开局唯一入口：幂等；Camera.main 缺失时报可见错误，不静默降级成横版。</summary>
    public static void Apply()
    {
        if (_active != null) return;
        var cam = Camera.main;
        if (cam == null)
        {
            Debug.LogError("[TopDownArena] Camera.main 为空，俯视竞技场未启用");
            return;
        }
        var go = new GameObject("TopDownArenaPresenter");
        go.AddComponent<TopDownArenaPresenter>().Init(cam);
    }

    void Init(Camera cam)
    {
        _active = this;
        _cam = cam;
        _camPosBefore = cam.transform.position;
        _bm = BattleManager.Instance;

        // —— 1) 轴交换开关与场地中心（镜头位置不挪，以当前镜头中心为场地中心）——
        float cx = _camPosBefore.x;
        float cy = _camPosBefore.y;
        GridArena.Active = true;
        GridArena.CenterX = cx;
        // 前进轴世界范围：游走型冲锋目标点取用（Restore 清零）
        GridArena.MinForward = cy - FieldHalfY;
        GridArena.MaxForward = cy + FieldHalfY;
        GridArena.LaneHalf = LaneHalf;
        // 【2026-12-04 主人澄清】Boss 两种形态 = 两种怪种类（施法型/冲锋型），由 arena_elite_boss
        // 表 form 列按怪种类定死，写进 Monster.arenaIsCaster——不再本局随机切换。

        // —— 2) 出生点：玩家队伍屏幕下方、Boss 线上方 ——
        float z = _bm != null && _bm.unitRoot != null ? _bm.unitRoot.position.z : 0f;
        if (_bm != null && _bm.spawnPoint != null)
        {
            _spawnBefore = _bm.spawnPoint.position;
            _spawnBeforeValid = true;
            _bm.spawnPoint.position = new Vector3(cx, cy - FieldHalfY, z);
        }
        if (_bm != null && _bm.endPoint != null)
        {
            _endBefore = _bm.endPoint.position;
            _endBeforeValid = true;
            _bm.endPoint.position = new Vector3(cx, cy + FieldHalfY, z);
        }

        // —— 3) 镜头：ortho 收紧；位置交给拖拽（暂停跟随），并下发可拖拽范围 ——
        ArenaOrthoSize = ArenaOrtho;
        cam.orthographicSize = ArenaOrtho;
        _follow = cam.GetComponent<CameraFollow>();
        if (_follow != null)
        {
            _followBefore = _follow.FollowXEnabled;
            _follow.PauseFollowX();
        }
        GridArenaCommand.ResetAll();
        GridArenaCommand.CamMin = new Vector2(cx - CamPanMargin, cy - FieldHalfY - CamPanMargin);
        GridArenaCommand.CamMax = new Vector2(cx + CamPanMargin, cy + FieldHalfY + CamPanMargin);
        _cmdGo = new GameObject("GridArenaCommand");
        _cmdGo.AddComponent<GridArenaCommand>();

        BattleLaneBounds.SetArenaOverride(true, -LaneHalf, LaneHalf);

        // —— 横版视差停用（全屏背景替代）——
        _parallax = Object.FindObjectOfType<ParallaxBackground>(true);
        if (_parallax != null)
        {
            _parallaxEnabledBefore = _parallax.enabled;
            _parallax.enabled = false;
        }

        // —— 4) 背景 ——
        CreateArenaBackground();

        Debug.Log($"[TopDownArena] 已启用：场地中心=({cx:F1},{cy:F1}) ortho={ArenaOrtho} lane=±{LaneHalf} " +
                  $"Boss 种类形态按 arena_elite_boss 表 form 列定死；镜头可拖拽、点地整队走位");
    }

    /// <summary>
    /// 【2026-12-05 主人拍板「直接用现在预制体里的背景加个材质球当模糊背景」】
    /// 背景 = 预制体战斗背景同源的该章图（ChapterBackgroundPaths 路径加载），
    /// cover 铺满 + 模糊材质球（PixelTown/UI/BlurBackdrop）当模糊背景。
    /// 旧版专用「精英战法阵森林」图 658×1426 被放大 2.7 倍铺满 = 主人看到的「拉伸后的模糊图」，停用。
    /// 挂第一个战斗 Canvas 最底层；不新增/不改任何美术文件与预制体。
    /// </summary>
    void CreateArenaBackground()
    {
        int chapter = _bm != null ? _bm.CurrentChapter : 1;
        var sprite = ParallaxBackground.GetChapterBackdropSprite(chapter);
        if (sprite == null)
        {
            Debug.LogError("[TopDownArena] 该章战斗背景缺失（ParallaxBackground.GetChapterBackdropSprite），背景未铺");
            return;
        }
        Canvas host = null;
        var canvases = Object.FindObjectsOfType<Canvas>(false);
        for (int i = 0; i < canvases.Length; i++)
        {
            var c = canvases[i];
            if (c == null || c.renderMode != RenderMode.ScreenSpaceCamera) continue;
            if (c.gameObject.scene.name == "DontDestroyOnLoad") continue;   // DDOL 弹窗不碰
            host = c;
            break;
        }
        if (host == null)
        {
            Debug.LogError("[TopDownArena] 未找到战斗 Canvas，背景未铺");
            return;
        }
        _bgGo = new GameObject("ArenaChapterBackdrop", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        _bgGo.transform.SetParent(host.transform, false);
        _bgGo.transform.SetAsFirstSibling();
        var rt = _bgGo.GetComponent<RectTransform>();
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.anchoredPosition = Vector2.zero;
        // cover 铺满（等比放大裁边，不拉伸变形）：按画布实际尺寸算
        float cw = host.GetComponent<RectTransform>().rect.width;
        float ch = host.GetComponent<RectTransform>().rect.height;
        if (cw <= 1f || ch <= 1f) { cw = GameConfig.DESIGN_WIDTH; ch = GameConfig.DESIGN_HEIGHT; }
        float cover = Mathf.Max(cw / Mathf.Max(1f, sprite.rect.width), ch / Mathf.Max(1f, sprite.rect.height));
        rt.sizeDelta = new Vector2(sprite.rect.width * cover, sprite.rect.height * cover);
        var img = _bgGo.GetComponent<Image>();
        img.sprite = sprite;
        img.type = Image.Type.Simple;
        img.raycastTarget = false;    // 不挡拖拽镜头/点地走位
        // 材质球模糊背景：该章图模糊 + 去饱和 + 压暗 当氛围底（不抢战斗）
        var blurMat = NewStageBlurMaterialForArena();
        if (blurMat != null) img.material = blurMat;
    }

    /// <summary>共享模糊材质（PixelTown/UI/BlurBackdrop；缺 shader LogError 返回 null，背景直出不模糊）。</summary>
    static Material _arenaBlurMat;
    static Material NewStageBlurMaterialForArena()
    {
        if (_arenaBlurMat != null) return _arenaBlurMat;
        var sh = Shader.Find("PixelTown/UI/BlurBackdrop");
        if (sh == null)
        {
            Debug.LogError("[TopDownArena] 缺 Shader PixelTown/UI/BlurBackdrop（Assets/Shaders/UIBlurBackdrop.shader），竞技场模糊背景不可用");
            return null;
        }
        var m = new Material(sh) { hideFlags = HideFlags.HideAndDontSave };
        m.SetFloat("_Radius", 4f);     // 全屏大图，±8 texel ≈ 屏幕 30~40px 模糊
        m.SetFloat("_Desat", 0.5f);    // 去饱和，不抢战斗
        m.SetFloat("_Darken", 0.6f);   // 压暗，保证场上单位可读
        _arenaBlurMat = m;
        return m;
    }

    void LateUpdate()
    {
        // 入场过场等处可能恢复跟随：每帧按住（镜头位置由拖拽接管）
        if (_follow != null && _follow.FollowXEnabled) _follow.PauseFollowX();
        ScaleNewUnits();
        SlimBattleHud();
    }

    /// <summary>扫描新进场的战斗单位，统一缩小（幂等，缩放前记录原值供还原）。</summary>
    void ScaleNewUnits()
    {
        var root = _bm != null ? _bm.unitRoot : null;
        if (root == null) return;
        for (int i = 0; i < root.childCount; i++)
        {
            var t = root.GetChild(i);
            if (t == null || _scaledUnits.ContainsKey(t)) continue;
            var unit = t.GetComponent<UnitBase>();
            if (unit == null) continue;
            _scaledUnits[t] = t.localScale;
            // 【2026-12-03 主人拍板】人物放大到原尺寸（比例不协调可放大）；
            // Boss 单独再放大一档——Boss 要比人物大得多（自身 2.6 表值 × 1.15 ≈ 人物的 3 倍）。
            float mul = unit is Monster mon && mon.IsBossUnit
                ? GridArena.BossScaleMul
                : GridArena.UnitScaleMul;
            t.localScale = t.localScale * mul;
        }
    }

    /// <summary>HUD 精简（幂等）：隐藏抽卡区与装备页入口/装备槽，技能底栏下移腾画面。</summary>
    void SlimBattleHud()
    {
        // 抽卡面板：只留「开始战斗」，抽卡区与装备页入口隐藏（主人：这模式不要抽奖和装备界面）
        _draftScanTimer -= Time.unscaledDeltaTime;
        if (_draftScanTimer <= 0f)
        {
            _draftScanTimer = DraftScanInterval;
            var draft = Object.FindObjectOfType<BattleEntryDraftPanel>(false);
            if (draft != null && draft.gameObject.activeInHierarchy)
            {
                HideChild(draft.transform, "DraftRoot");
                HideChild(draft.transform, "BtnBackpack");
            }
        }

        var ui = BattleUI.Instance;
        if (ui == null) return;
        if (ui.equipSlotRoot != null && ui.equipSlotRoot.gameObject.activeSelf)
        {
            _hiddenUi.Add(new KeyValuePair<GameObject, bool>(ui.equipSlotRoot.gameObject, true));
            ui.equipSlotRoot.gameObject.SetActive(false);
        }
        var sb = ui.skillSlotRoot as RectTransform;
        if (sb != null && !_skillBarMoved)
        {
            _skillBar = sb;
            _skillBarPosBefore = sb.anchoredPosition;
            sb.anchoredPosition = _skillBarPosBefore + new Vector2(0f, -HudShiftDown);
            _skillBarMoved = true;
        }
    }

    void HideChild(Transform root, string name)
    {
        if (root == null) return;
        var t = root.Find(name);
        if (t != null && t.gameObject.activeSelf)
        {
            _hiddenUi.Add(new KeyValuePair<GameObject, bool>(t.gameObject, true));
            t.gameObject.SetActive(false);
        }
    }

    /// <summary>还原全部表现适配；幂等，OnDestroy 兜底（战斗场景卸载必经）。</summary>
    public void Restore()
    {
        if (_restored) return;
        _restored = true;
        if (_active == this) _active = null;
        GridArena.Active = false;
        GridArenaCommand.ResetAll();
        ArenaOrthoSize = float.NaN;
        BattleLaneBounds.SetArenaOverride(false, 0f, 0f);
        GridArena.MinForward = 0f;
        GridArena.MaxForward = 0f;
        GridArena.LaneHalf = 0f;

        if (_spawnBeforeValid && _bm != null && _bm.spawnPoint != null)
            _bm.spawnPoint.position = _spawnBefore;
        if (_endBeforeValid && _bm != null && _bm.endPoint != null)
            _bm.endPoint.position = _endBefore;

        // 单位缩放还原（怪物回池复用，必须除回去，否则下一场再乘会越缩越小）
        foreach (var kv in _scaledUnits)
            if (kv.Key != null) kv.Key.localScale = kv.Value;
        _scaledUnits.Clear();

        for (int i = 0; i < _hiddenUi.Count; i++)
            if (_hiddenUi[i].Key != null) _hiddenUi[i].Key.SetActive(_hiddenUi[i].Value);
        _hiddenUi.Clear();
        if (_skillBarMoved && _skillBar != null)
            _skillBar.anchoredPosition = _skillBarPosBefore;
        _skillBarMoved = false;

        if (_bgGo != null) Object.Destroy(_bgGo);
        if (_cmdGo != null) Object.Destroy(_cmdGo);

        if (_cam != null)
        {
            _cam.transform.position = _camPosBefore;
            if (_cam.orthographic) _cam.orthographicSize = BattleViewportFit.ResolveOrthoSize();
            if (_follow != null && _followBefore) _follow.ResumeFollowX();
        }
        if (_parallax != null) _parallax.enabled = _parallaxEnabledBefore;
        Debug.Log("[TopDownArena] 俯视竞技场已还原");
    }

    void OnDestroy() { Restore(); }
}
