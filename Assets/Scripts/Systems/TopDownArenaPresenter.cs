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
/// 4) 背景：俯视专用地图「精英战法阵森林」（2026-12-30 主人拍板：只要俯视战斗都换俯视地图资源，不用横版章背景）；
/// 5) 场上人物缩放 <see cref="GridArena.UnitScaleMul"/>、Boss 再乘 <see cref="GridArena.BossScaleMul"/>（Boss 要比人物大得多）；
/// 6) HUD 精简（主人拍板：这模式不要抽奖/装备界面，只留技能+头像，底栏往下移腾画面）。
/// </summary>
public sealed class TopDownArenaPresenter : MonoBehaviour
{
    const float ArenaOrtho = 12f;           // 镜头正交半高：视野 24 世界高、13.5 世界宽（拉远镜头看得更广）
    const float MapWorldHeight = 84f;       // 地图世界高度（世界单位）：约 3.5 屏高、2.9 屏宽，等比不拉伸
    const float WalkLaneHalf = 14f;         // 可行走横向半宽（相对场地中心）：左右共 28 格
    const float WalkMinForwardOffset = -30f;// 可行走下界（相对场地中心世界 Y）
    const float WalkMaxForwardOffset = 32f; // 可行走上界（相对场地中心世界 Y）
    const float PlayerLineOffset = -15.4f;  // 己方出生线：按原比例对齐放大后石阵内圈中心（-8.8/48*84）
    const float BossLineOffset = 17.5f;     // Boss 线：上方林道空地（按原比例 10/48*84）
    const float CamPanMargin = 2.2f;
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
    RectTransform _bgRt;
    RectTransform _hostRt;
    Vector2 _mapWorldSize = new Vector2(38.8f, 84f);   // 地图世界宽高（用于镜头钳制与背景同步）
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
        GridArena.ContactPending = false;
        GridArena.CenterX = cx;
        GridArena.CenterY = cy;
        // 可行走世界范围：上下左右都能走，镜头跟随但永不越出地图边缘
        GridArena.MinForward = cy + WalkMinForwardOffset;
        GridArena.MaxForward = cy + WalkMaxForwardOffset;
        GridArena.LaneHalf = WalkLaneHalf;
        // 【2026-12-04 主人澄清】Boss 两种形态 = 两种怪种类（施法型/冲锋型），由 arena_elite_boss
        // 表 form 列按怪种类定死，写进 Monster.arenaIsCaster——不再本局随机切换。

        // —— 2) 出生点：玩家队伍屏幕下方、Boss 线上方 ——
        float z = _bm != null && _bm.unitRoot != null ? _bm.unitRoot.position.z : 0f;
        if (_bm != null && _bm.spawnPoint != null)
        {
            _spawnBefore = _bm.spawnPoint.position;
            _spawnBeforeValid = true;
            _bm.spawnPoint.position = new Vector3(cx, cy + PlayerLineOffset, z);
        }
        if (_bm != null && _bm.endPoint != null)
        {
            _endBefore = _bm.endPoint.position;
            _endBeforeValid = true;
            _bm.endPoint.position = new Vector3(cx, cy + BossLineOffset, z);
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
        GridArenaCommand.CamMin = new Vector2(cx - WalkLaneHalf, GridArena.MinForward);
        GridArenaCommand.CamMax = new Vector2(cx + WalkLaneHalf, GridArena.MaxForward);
        _cmdGo = new GameObject("GridArenaCommand");
        _cmdGo.AddComponent<GridArenaCommand>();

        BattleLaneBounds.SetArenaOverride(true, -WalkLaneHalf, WalkLaneHalf);

        // —— 横版视差停用（全屏背景替代）——
        _parallax = Object.FindObjectOfType<ParallaxBackground>(true);
        if (_parallax != null)
        {
            _parallaxEnabledBefore = _parallax.enabled;
            _parallax.enabled = false;
        }

        // —— 4) 背景 ——
        CreateArenaBackground();

        Debug.Log($"[TopDownArena] 已启用：场地中心=({cx:F1},{cy:F1}) ortho={ArenaOrtho} 横向可走±{WalkLaneHalf} " +
                  $"纵向可走[{GridArena.MinForward - cy:F1},{GridArena.MaxForward - cy:F1}]；大地图跟随镜头、点地上下左右走位");
    }

    const string ArenaMapPath = "UI/Art/background/新战斗背景/精英战法阵森林";

    /// <summary>
    /// 【2026-12-30 主人拍板「只要是俯视的都要换地图资源」「图要大点，玩家能上下左右移动，不要露空隙」「地图边界再大点、镜头太近」】
    /// 专用俯视地图「精英战法阵森林」按世界高度 84 格等比放大，镜头正交半高 12（拉远视野），挂战斗 Canvas 最底层；
    /// 每帧按镜头位置换算成画布锚点同步滚动（世界地图随镜头走），镜头钳在地图内保证不露边、不露空隙。
    /// 不拉伸、不叠模糊材质；缺图 LogError，不回落横版章背景。
    /// </summary>
    void CreateArenaBackground()
    {
        var sprite = Resources.Load<Sprite>(ArenaMapPath);
        if (sprite == null)
        {
            Debug.LogError("[TopDownArena] 俯视专用地图缺失: Resources/" + ArenaMapPath + "，背景未铺");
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
        _hostRt = host.GetComponent<RectTransform>();
        _bgRt = _bgGo.GetComponent<RectTransform>();
        _bgRt.anchorMin = _bgRt.anchorMax = new Vector2(0.5f, 0.5f);
        _bgRt.pivot = new Vector2(0.5f, 0.5f);

        // 地图世界尺寸：竖图按世界高度 48 等比放大；若当前屏幕特别宽，保证地图宽度也比一屏宽出足够余量
        float aspect = _cam != null && _cam.aspect > 0.05f ? _cam.aspect : (float)GameConfig.DESIGN_WIDTH / GameConfig.DESIGN_HEIGHT;
        float spriteAspect = sprite.rect.width / Mathf.Max(1f, sprite.rect.height);
        float mapH = MapWorldHeight;
        float mapW = mapH * spriteAspect;
        float minW = ArenaOrtho * 2f * aspect + 6f;
        if (mapW < minW) { mapW = minW; mapH = mapW / spriteAspect; }
        _mapWorldSize = new Vector2(mapW, mapH);
        // 初始摆到场地中心对应屏幕位置，尺寸换算成画布单位（LateUpdate 每帧按镜头同步）
        SyncBackgroundTransform();
        var img = _bgGo.GetComponent<Image>();
        img.sprite = sprite;
        img.type = Image.Type.Simple;
        img.raycastTarget = false;    // 不挡拖拽镜头/点地走位
        // 俯视专用地图直出清晰地面，不挂模糊材质、不压暗（法阵与路面要看得清）
    }

    void LateUpdate()
    {
        // 入场过场等处可能恢复跟随：每帧按住横版跟随，镜头由本类跟随主角并钳在地图内
        if (_follow != null && _follow.FollowXEnabled) _follow.PauseFollowX();
        FollowHeroAndSyncMap();
        TickContactEngagement();
        ScaleNewUnits();
        ClampUnitsToArena();
        SlimBattleHud();
    }

    /// <summary>接触检测：己方任一活成员与当前待命怪群任一活怪距离 ≤ 触发半径，即解除待命正式开打。</summary>
    void TickContactEngagement()
    {
        if (!GridArena.Active || !GridArena.ContactPending) return;
        if (_bm == null) return;
        var mons = _bm.monsters;
        if (mons == null || mons.Count == 0 || _bm.unitRoot == null) return;

        float bestD = float.MaxValue;
        var root = _bm.unitRoot;
        for (int i = 0; i < root.childCount; i++)
        {
            var t = root.GetChild(i);
            if (t == null || !t.gameObject.activeInHierarchy) continue;
            var ally = t.GetComponent<UnitBase>();
            if (ally == null || !ally.isAlly || ally.isDead) continue;
            for (int j = 0; j < mons.Count; j++)
            {
                var m = mons[j];
                if (m == null || m.isDead || !m.gameObject.activeInHierarchy) continue;
                float d = UnitBase.GetCombatDist(ally, m);
                if (d < bestD) bestD = d;
            }
        }
        if (bestD <= GridArena.ContactTriggerRange)
        {
            GridArena.ContactPending = false;
            GridArenaCommand.MoveTarget = null;   // 开打即交还战斗 AI，避免主角继续埋头走到怪堆里
            Debug.Log($"[TopDownArena] 玩家接近怪群（最近距离 {bestD:F1} 格 ≤ {GridArena.ContactTriggerRange:F1}），正式开打");
        }
    }

    /// <summary>镜头跟随主角上下左右移动，严格钳在地图内（留 0.05 余量防边缘细缝），再同步地图滚动。</summary>
    void FollowHeroAndSyncMap()
    {
        if (_cam == null) return;
        float halfH = _cam.orthographicSize > 0.1f ? _cam.orthographicSize : ArenaOrtho;
        float halfW = halfH * (_cam.aspect > 0.05f ? _cam.aspect : 0.5625f);
        float maxOffX = Mathf.Max(0f, _mapWorldSize.x * 0.5f - halfW - 0.05f);
        float maxOffY = Mathf.Max(0f, _mapWorldSize.y * 0.5f - halfH - 0.05f);

        Vector3 cp = _cam.transform.position;
        float focusX = cp.x, focusY = cp.y;
        var hero = Hero.Instance;
        if (hero != null && hero.gameObject.activeInHierarchy)
        {
            Vector3 hp = hero.transform.position;
            focusX = hp.x;
            focusY = hp.y + 1.2f;   // 略往上看一点，给上方来怪留视野
        }
        float camX = Mathf.Clamp(focusX, GridArena.CenterX - maxOffX, GridArena.CenterX + maxOffX);
        float camY = Mathf.Clamp(focusY, GridArena.CenterY - maxOffY, GridArena.CenterY + maxOffY);
        _cam.transform.position = new Vector3(camX, camY, cp.z);
        SyncBackgroundTransform();
    }

    /// <summary>把世界坐标的地图中心/宽高投影到战斗 Canvas 局部坐标，保证地图始终贴着世界位置走。</summary>
    void SyncBackgroundTransform()
    {
        if (_bgRt == null || _hostRt == null || _cam == null) return;
        float zDist = Mathf.Abs(_cam.transform.position.z - _bgRt.position.z);
        var hostCanvas = _hostRt.GetComponentInParent<Canvas>();
        var uiCam = hostCanvas != null && hostCanvas.renderMode == RenderMode.ScreenSpaceCamera
            ? hostCanvas.worldCamera : null;
        Vector3 cWorld = new Vector3(GridArena.CenterX, GridArena.CenterY, _cam.transform.position.z + zDist);
        Vector3 blWorld = cWorld + new Vector3(-_mapWorldSize.x * 0.5f, -_mapWorldSize.y * 0.5f, 0f);
        Vector3 trWorld = cWorld + new Vector3(_mapWorldSize.x * 0.5f, _mapWorldSize.y * 0.5f, 0f);

        Vector2 cScreen = RectTransformUtility.WorldToScreenPoint(_cam, cWorld);
        Vector2 blScreen = RectTransformUtility.WorldToScreenPoint(_cam, blWorld);
        Vector2 trScreen = RectTransformUtility.WorldToScreenPoint(_cam, trWorld);
        Vector2 cLocal, blLocal, trLocal;
        RectTransformUtility.ScreenPointToLocalPointInRectangle(_hostRt, cScreen, uiCam, out cLocal);
        RectTransformUtility.ScreenPointToLocalPointInRectangle(_hostRt, blScreen, uiCam, out blLocal);
        RectTransformUtility.ScreenPointToLocalPointInRectangle(_hostRt, trScreen, uiCam, out trLocal);

        _bgRt.sizeDelta = new Vector2(Mathf.Abs(trLocal.x - blLocal.x), Mathf.Abs(trLocal.y - blLocal.y));
        _bgRt.localPosition = new Vector3(cLocal.x, cLocal.y, 0f);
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

    /// <summary>场地可行走矩形钳制（俯视：X=车道、Y=前进）：所有单位每帧收在场地内，不跑出屏幕或压进底栏。</summary>
    void ClampUnitsToArena()
    {
        var root = _bm != null ? _bm.unitRoot : null;
        if (root == null) return;
        float minX = GridArena.CenterX - WalkLaneHalf, maxX = GridArena.CenterX + WalkLaneHalf;
        float minY = GridArena.MinForward, maxY = GridArena.MaxForward;
        for (int i = 0; i < root.childCount; i++)
        {
            var t = root.GetChild(i);
            if (t == null || t.GetComponent<UnitBase>() == null) continue;
            Vector3 pos = t.position;
            float nx = Mathf.Clamp(pos.x, minX, maxX);
            float ny = Mathf.Clamp(pos.y, minY, maxY);
            if (Mathf.Abs(nx - pos.x) > 0.001f || Mathf.Abs(ny - pos.y) > 0.001f)
            {
                var rb2 = t.GetComponent<Rigidbody2D>();
                if (rb2 != null) rb2.position = new Vector2(nx, ny);
                t.position = new Vector3(nx, ny, pos.z);
            }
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
        GridArena.ContactPending = false;
        GridArenaCommand.ResetAll();
        ArenaOrthoSize = float.NaN;
        BattleLaneBounds.SetArenaOverride(false, 0f, 0f);
        GridArena.MinForward = 0f;
        GridArena.MaxForward = 0f;
        GridArena.LaneHalf = 0f;
        GridArena.CenterX = 0f;
        GridArena.CenterY = 0f;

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
