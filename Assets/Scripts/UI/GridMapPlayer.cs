using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 格子地图上的玩家棋子：站在 Actor 层（地面/装饰/图标之上、迷雾之下），
/// 位置跟随 GridMapRun.CurCol/CurRow，尺寸 = 地块的一半（2026-12-02 主人要求）。
/// <para>· 【2026-12-03 主人拍板「战斗中什么样地图就什么样」】棋子不再用固定 player.png，
///   改为离屏相机 + RenderTexture 渲染 <b>Units/wanjia</b>（SPUM 2D 精灵）+ HeroCostumeManager
///   读玩家当前穿戴装备换装 → 真正带装备的战斗形象。配方对齐 TownHeroCostumePreview，
///   但独立实例（城镇预览相机常态关闭，不能直接拿来贴）。</para>
/// <para>· 只负责显示与平滑移动，不改任何领域数据、不处理点击（点击热区仍在 GridMapTile.Ground）。</para>
/// <para>· 🔴 缺 prefab / SPUM 组件 LogError 不兜底（项目铁律：出错要看见，不造假图）。</para>
/// </summary>
public class GridMapPlayer : MonoBehaviour
{
    /// <summary>
    /// 棋子高度。2026-12-04 主人拍板「形象太小，放大2倍」：128 → 256（= 地块源尺寸）。
    /// 🔴 注意放大后底边仍对齐格心（pivot 0.5,0），只是头往上长；不要改 pivot / FootOffsetY。
    /// </summary>
    public const float Height = 256f;
    /// <summary>脚下相对格心的抬升：素材是全身像，底边对齐格心即站进格子。</summary>
    const float FootOffsetY = 0f;
    /// <summary>
    /// 【2026-12-04 修正】走路速度：棋子视觉移动速度必须与逻辑每步间隔对齐——
    /// 逻辑 WalkStepInterval 秒走一格（格距约 135px），这里就用 135 / 间隔，走到正好等下一步，
    /// 不会"提前到位干等"也不会"没走到就被下一步拽走"。2026-12-03 的"快速移过去"是因为
    /// 逻辑步频快（0.32s）+ SPUM 没有走动动画只靠位移，看起来像瞬移。步频已在 Walk.cs 放慢。
    /// </summary>
    const float WalkSpeed = GridMapUI.WalkStepInterval > 0f ? 135f / GridMapUI.WalkStepInterval : 420f;
    const float WalkBobAmp = 3f;
    const float WalkBobFreq = 12f;
    /// <summary>
    /// 走动动画倍率：1.5s/格已很慢，动画别再压速（0.75 会像慢动作），恢复 1.0 正常步态。
    /// </summary>
    const float WalkAnimSpeed = 1f;

    // 战斗形象预制体（SPUM/Resources 下，Resources.Load 跨目录可命中）
    const string HeroPrefabPath = "Units/wanjia";
    // 离屏 RT 尺寸：3:4 人形比例，贴到 Height×Height 的 RawImage 上
    const int RtW = 192;
    const int RtH = 256;
    // 离屏锚点（远离主场景，避免撞上其它对象）
    const float OffscreenX = 5200f;
    const float OffscreenY = 5200f;

    RawImage _img;
    RectTransform _rt;
    Vector2 _target;
    Vector2 _visualPos;   // 匀速移动用的当前视觉位置（与逻辑格心分开）
    bool _snap;
    bool _moving;
    /// <summary>【2026-12-03 入图涟漪】跟着脚下地块一起沉/起的位移，Tick 里叠到落点上。</summary>
    float _rippleOffset;

    Camera _cam;
    RenderTexture _renderTex;
    GameObject _heroGo;
    HeroCostumeManager _costume;
    GridMapCostumeSnapshot _costumeOverride;
    bool _built;
    /// <summary>【2026-12-04】走动动画：直接驱动棋子自带 SPUM_Prefabs 播 MOVE/IDLE（不加 UnitAnimation 组件，
    /// 那会依赖被禁用的 Hero/UnitBase）。null = 棋子没 SPUM，只靠 bob 兜底。</summary>
    SPUM_Prefabs _spum;
    PlayerState _walkAnimState = PlayerState.IDLE;

    public static GridMapPlayer Create(Transform parent)
    {
        var go = new GameObject("PlayerPiece", typeof(RectTransform), typeof(RawImage));
        go.transform.SetParent(parent, false);
        var p = go.AddComponent<GridMapPlayer>();
        p._rt = go.GetComponent<RectTransform>();
        p._rt.anchorMin = p._rt.anchorMax = new Vector2(0.5f, 0.5f);
        p._rt.pivot = new Vector2(0.5f, 0f); // 底边中点 = 脚下落点，便于贴格心
        // 🔴 2026-12-03：RT 是 192×256（3:4 人形），旧代码塞进 128×128 正方框把人压扁了。
        // 高度仍按半格 128，宽度按 RT 比例反算 = 96，另外把 RawImage 的 uvRect 也对齐源图。
        p._rt.sizeDelta = new Vector2(Height * RtW / RtH, Height);
        p._img = go.GetComponent<RawImage>();
        p._img.raycastTarget = false;        // 不拦地面点击
        go.SetActive(false);
        return p;
    }

    /// <summary>建离屏相机 + RT + 带装备的 wanjia 形象（幂等）。Show 时调用。</summary>
    void BuildIfNeeded()
    {
        if (_built) return;
        _built = true;

        _renderTex = new RenderTexture(RtW, RtH, 16, RenderTextureFormat.ARGB32);
        _renderTex.Create();

        // 🔴 离屏相机/hero 必须独立于 content：棋子挂在 Actor 层(content 子节点)，
        // 地图拖拽 / 过场缩放会带着 content 动，若相机是它的子节点渲染位置全乱。
        // 照 TownHeroCostumePreview 用 DontDestroyOnLoad 独立根（world 坐标固定）。
        var camGo = new GameObject("GridMapPlayerCam");
        DontDestroyOnLoad(camGo);
        camGo.transform.position = new Vector3(OffscreenX, OffscreenY, -10f);
        _cam = camGo.AddComponent<Camera>();
        _cam.orthographic = true;
        _cam.orthographicSize = 1.15f;
        _cam.clearFlags = CameraClearFlags.SolidColor;
        _cam.backgroundColor = new Color(0f, 0f, 0f, 0f);
        _cam.allowHDR = false;
        _cam.allowMSAA = false;
        _cam.cullingMask = ~0;
        _cam.targetTexture = _renderTex;
        _cam.nearClipPlane = 0.1f;
        _cam.farClipPlane = 20f;
        _cam.depth = -80;
        _cam.enabled = false;   // Show() 时才开，省渲染

        var prefab = Resources.Load<GameObject>(HeroPrefabPath);
        if (prefab == null)
        {
            Debug.LogError("[GridMapPlayer] 缺图: Resources/" + HeroPrefabPath + "，玩家棋子将不可见");
            return;
        }
        // 🔴 2026-12-03 修正「只有人没有装备」：HeroCostumeManager.Awake 里
        // 「已有 Instance 就 Destroy(this)」。从战斗/城镇进图时全局 Instance 还在，
        // 新实例化的换装组件会被当场销毁 → 装备永远刷不上去。
        // 先摘掉单例再 Instantiate，让本棋子的换装组件活下来；后面再恢复回去。
        var previousCostume = HeroCostumeManager.Instance;
        HeroCostumeManager.Instance = null;
        _heroGo = Instantiate(prefab);
        _heroGo.name = "GridMapPlayerHero";
        DontDestroyOnLoad(_heroGo);
        _heroGo.transform.position = camGo.transform.position + new Vector3(0f, 0f, 8f);
        _heroGo.transform.localScale = Vector3.one * 1.2f;
        _heroGo.transform.rotation = Quaternion.identity;

        foreach (var rb in _heroGo.GetComponentsInChildren<Rigidbody2D>(true))
        {
            rb.simulated = false;
            rb.velocity = Vector2.zero;
        }
        var hero = _heroGo.GetComponent<Hero>();
        if (hero != null) hero.enabled = false;
        foreach (var ub in _heroGo.GetComponentsInChildren<UnitBase>(true))
            ub.enabled = false;

        _costume = _heroGo.GetComponent<HeroCostumeManager>();
        if (_costume == null) _costume = _heroGo.AddComponent<HeroCostumeManager>();
        if (_costume.spumPrefabs == null)
            _costume.spumPrefabs = _heroGo.GetComponentInChildren<SPUM_Prefabs>(true);
        if (_costume.spriteList == null)
            _costume.spriteList = _heroGo.GetComponentInChildren<SPUM_SpriteList>(true);
        if (_costume.spumPrefabs == null)
            Debug.LogError("[GridMapPlayer] wanjia 缺 SPUM_Prefabs，棋子无法渲染战斗形象");
        // 【2026-12-04 走动动画】缓存 SPUM 供 Tick 播 MOVE/IDLE（无需 UnitAnimation/Hero）
        _spum = _costume.spumPrefabs;
        // 不抢占全局换装单例：把 Instantiate 前摘下来的实例装回去（战斗/城镇各有自己的）。
        // 本棋子的 _costume 仍持有自己的引用，RefreshCostume 直接调它即可。
        if (HeroCostumeManager.Instance == _costume) HeroCostumeManager.Instance = previousCostume;

        int layer = LayerMask.NameToLayer("Default");
        SetLayerRecursive(_heroGo, layer);

        _img.texture = _renderTex;
        // 有上一场战斗的穿戴快照就优先用它；没有则 HeroCostumeManager 自己读 BattleBagSystem。
        _costume.SetMapEquipOverride(_costumeOverride);
        _costume.RefreshCostume();
    }

    /// <summary>回城恢复地图时挂上战斗穿戴快照；null = 读当前背包/持久装备真源。</summary>
    public void SetCostumeOverride(GridMapCostumeSnapshot snapshot)
    {
        _costumeOverride = snapshot;
        if (_costume != null) _costume.SetMapEquipOverride(snapshot);
    }

    static void SetLayerRecursive(GameObject go, int layer)
    {
        if (go == null) return;
        go.layer = layer;
        for (int i = 0; i < go.transform.childCount; i++)
            SetLayerRecursive(go.transform.GetChild(i).gameObject, layer);
    }

    /// <summary>
    /// 每帧调用：走路时按固定速度朝目标格心走（不是指数 lerp 那种"滑过去"），
    /// 再叠一点上下 bob 做脚步节奏；首帧 / 传送直接就位。
    /// </summary>
    public void Tick(Vector2 tileCenter, float dt, bool walking)
    {
        _target = tileCenter + new Vector2(0f, FootOffsetY);
        if (_snap)
        {
            _visualPos = _target;
            _rt.anchoredPosition = _target + new Vector2(0f, _rippleOffset);
            _snap = false;
            _moving = false;
            return;
        }

        // 【2026-12-04 走动动画】走路播 MOVE、站定播 IDLE（带倍率）；状态只在切换时切一次。
        SetWalkAnim(walking);

        _moving = walking;
        Vector2 delta = _target - _visualPos;
        float step = WalkSpeed * Mathf.Max(0f, dt);
        if (delta.magnitude <= step)
            _visualPos = _target;
        else
            _visualPos += delta.normalized * step;

        float bob = _moving ? Mathf.Abs(Mathf.Sin(Time.unscaledTime * WalkBobFreq)) * WalkBobAmp : 0f;
        // 涟漪位移必须叠在落点上：脚下地块下沉时人得跟着沉，不然会悬空半拍
        _rt.anchoredPosition = _visualPos + new Vector2(0f, bob + _rippleOffset);
    }

    /// <summary>【2026-12-04】走动动画：MOVE/IDLE 只在状态切换时播一次，倍率放慢配合步频。</summary>
    void SetWalkAnim(bool walking)
    {
        if (_spum == null) return;
        PlayerState want = walking ? PlayerState.MOVE : PlayerState.IDLE;
        if (want == _walkAnimState) return;
        _walkAnimState = want;
        try { _spum.PlayAnimation(want, 0); }
        catch (System.Exception e) { Debug.LogWarning("[GridMapPlayer] 走动动画切换失败：" + e.Message); }
        // SPUM 的 animator 倍率：走动放慢、站定回 1
        var anim = _spum._anim;
        if (anim != null) anim.speed = walking ? WalkAnimSpeed : 1f;
    }

    /// <summary>
    /// 【2026-12-03 入图涟漪】跟脚下地块同步下沉 / 回位（0 = 原位）。
    /// 只影响显示，不改逻辑格心；涟漪结束时由 GridMapUI.StopRipple 归零。
    /// 2026-12-04 涟漪改"出现"后本方法休眠不删（保留回退），新口径走 SetAppear。
    /// </summary>
    public void SetRippleOffset(float dy)
    {
        _rippleOffset = dy;
    }

    /// <summary>【2026-12-04 入图涟漪改为出现】棋子显现度 p∈[0,1]：随脚下格一起从 0 放大弹出。</summary>
    public void SetAppear(float p)
    {
        if (_rt == null) return;
        p = Mathf.Clamp01(p);
        Vector3 s = _rt.localScale;
        _rt.localScale = new Vector3(p, p, s.z);
    }

    public void Show()
    {
        BuildIfNeeded();
        gameObject.SetActive(true);
        if (_cam != null) _cam.enabled = true;
        if (_costume != null) _costume.RefreshCostume();   // 每次进图重取当前装备
    }

    public void Hide()
    {
        if (_cam != null) _cam.enabled = false;   // 停离屏渲染，省开销
        gameObject.SetActive(false);
    }

    /// <summary>换章 / 传送 / 首次进图：下一帧直接落位，不从旧坐标滑过来。</summary>
    public void SnapNextTick() { _snap = true; }

    void OnDestroy()
    {
        if (_cam != null) _cam.targetTexture = null;
        if (_renderTex != null) { _renderTex.Release(); Destroy(_renderTex); _renderTex = null; }
        if (_heroGo != null) { Destroy(_heroGo); _heroGo = null; }
        if (_cam != null) { Destroy(_cam.gameObject); _cam = null; }
    }
}
