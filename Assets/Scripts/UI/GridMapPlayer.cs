using System.Collections;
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
    /// 🔴 注意放大后底边仍对齐格心（pivot 0.5,0），只是头往上长；不要改 pivot。
    /// 【2026-12-05】FootOffsetY 已由主人拍板改为顶面菱心偏移（见常量处注释），别再当 0 改回去。
    /// </summary>
    public const float Height = 256f;
    /// <summary>
    /// 【2026-12-05 主人拍板「中心位置不要把厚度算进去」】
    /// 落脚点上移到「顶面菱形中心」：GridMapTile.DiamondCenterY=133 是含厚度侧面（200 高顶面+
    /// 厚度）的口径，素材实测顶面菱形 242×200 的真实菱心在 y=127.5（Map.cs 真源）。
    /// 133−127.5=5.5px —— 玩家脚停在顶面中心而不是陷进厚度里（主人原话「站在中心偏上点的位置」）。
    /// </summary>
    const float FootOffsetY = GridMapTile.DiamondCenterY - 127.5f;
    /// <summary>RT 扫描判定"有像素"的 alpha 阈值（SPUM 边缘有抗锯齿，8/255 足够稳）。</summary>
    const int VisibleAlpha = 8;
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
    /// <summary>【2026-12-05 主人反馈「始终冲着左边」】朝向：+1 朝右 / -1 朝左（wanjia 原画朝左，默认 -1）。
    /// 水平移动方向变化时翻转英雄根节点 localScale.x，RT 随之镜像。</summary>
    float _faceDir = -1f;
    float _lastFaceDir = -2f;   // 与 _faceDir 不同的哨兵，保证首次也写一次
    /// <summary>英雄根节点基础缩放（BuildIfNeeded 里定稿 1.2，翻转只翻 x）。</summary>
    const float HeroScale = 1.2f;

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
        _heroGo.transform.localScale = new Vector3(_faceDir * HeroScale, HeroScale, HeroScale);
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
        // 【2026-12-05 主人反馈「玩家没有播放走的动画」根因】SPUM_Prefabs.StateAnimationPairs 是
        // Dictionary —— Unity 不序列化字典，运行时永远是空的；预制体里序列化的只有
        // IDLE_List / MOVE_List 等列表。不补 OverrideControllerInit，PlayAnimation 第一行
        // StateAnimationPairs["MOVE"] 就抛 KeyNotFoundException，被 SetWalkAnim 的 try/catch
        // 吞成 LogWarning → 棋子永远 IDLE（主人看到的「始终站着不动」）。
        // 照 UnitAnimation.Awake 同口径补齐：_anim 缺失先补，再建 OverrideController（它内部
        // 会把序列化好的 IDLE_List/MVE_List 等填进 StateAnimationPairs）。
        if (_spum != null)
        {
            if (_spum._anim == null) _spum._anim = _heroGo.GetComponentInChildren<Animator>(true);
            if (_spum.OverrideController == null && _spum._anim != null) _spum.OverrideControllerInit();
        }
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

        // 【2026-12-05 主人反馈「始终冲着左边」】水平移动方向变化时翻转英雄根节点 localScale.x，
        // 离屏 RT 随之镜像（wanjia 原画朝左，默认 -1；朝右 = +1）。
        if (_moving)
        {
            float dx = _target.x - _visualPos.x;
            if (Mathf.Abs(dx) > 0.01f)
            {
                float dir = dx > 0f ? 1f : -1f;
                if (dir != _faceDir)
                {
                    _faceDir = dir;
                    _heroGo.transform.localScale = new Vector3(_faceDir * HeroScale, HeroScale, HeroScale);
                }
            }
        }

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

    /// <summary>
    /// 【2026-12-05 主人拍板「图片按有像素的算，透明空白不算」】
    /// 离屏 RT 里 SPUM 人形上下留白，脚并不在 RT 底边 → 脚浮在格心上方（看着像站在图最上面）。
    /// 渲染完扫一次 RT 的 alpha，把上下透明带裁掉（uvRect），让可见像素底边正好落在 RawImage 底边 = 格心。
    /// 协程等一帧：相机刚 enabled 当帧还没渲染，先 yield null 再读盘。
    /// </summary>
    Coroutine _trimCo;
    bool _trimmed;

    IEnumerator CoTrimUvToVisible()
    {
        yield return null;   // 等本帧渲染落盘
        if (_renderTex == null || _img == null) yield break;

        RenderTexture prev = RenderTexture.active;
        Texture2D probe = new Texture2D(RtW, RtH, TextureFormat.RGBA32, false);
        RenderTexture.active = _renderTex;
        probe.ReadPixels(new Rect(0, 0, RtW, RtH), 0, 0);
        probe.Apply();
        RenderTexture.active = prev;

        int topPad = 0, bottomPad = 0;
        var px = probe.GetPixels32();   // bottom-up：每像素 1 个 Color32，.a = alpha 字节
        for (int y = 0; y < RtH; y++)
        {
            bool rowHasPixel = false;
            int baseIdx = y * RtW;
            for (int x = 0; x < RtW; x++)
            {
                if (px[baseIdx + x].a > VisibleAlpha) { rowHasPixel = true; break; }
            }
            if (rowHasPixel) { topPad = y; break; }
        }
        for (int y = RtH - 1; y >= 0; y--)
        {
            bool rowHasPixel = false;
            int baseIdx = y * RtW;
            for (int x = 0; x < RtW; x++)
            {
                if (px[baseIdx + x].a > VisibleAlpha) { rowHasPixel = true; break; }
            }
            if (rowHasPixel) { bottomPad = RtH - 1 - y; break; }
        }
        Destroy(probe);

        if (topPad <= 0 && bottomPad <= 0)
        {
            // 【2026-12-05 修复「看不到玩家」】RT 全透明（读盘异常/相机没渲染）时，
            // 必须重置 uvRect 为全幅，否则上一轮裁剪残留的非全幅 uvRect 会让 RawImage 显示空白。
            _img.uvRect = new Rect(0f, 0f, 1f, 1f);
            _trimmed = true;
            Debug.LogWarning("[GridMapPlayer] uv 裁剪：RT 无可见像素，已重置为全幅（检查相机/RT 是否正常渲染）");
            yield break;
        }
        // 【2026-12-05 修复 uvRect 裁剪轴写反】topPad 实为底部留白、bottomPad 实为顶部留白
        // （变量名与真实含义相反，扫描方向决定）。uvRect 的 y 偏移应跳过顶部留白 = bottomPad/RtH，
        // x 偏移应为 0（不裁横向）。旧代码把 topPad（底部留白）写进 x、0 写进 y → 横向裁切+纵向不裁。
        float yOff = bottomPad / (float)RtH;   // 跳过顶部透明带
        float h = (RtH - topPad - bottomPad) / (float)RtH;
        if (h < 0.5f) { _img.uvRect = new Rect(0f, 0f, 1f, 1f); _trimmed = true; yield break; }   // 裁完剩不到一半 = 读盘异常，保持原样
        _img.uvRect = new Rect(0f, yOff, 1f, h);
        _trimmed = true;
        Debug.Log("[GridMapPlayer] uv 裁剪: 底部留白=" + topPad + " 顶部留白=" + bottomPad + " uv=" + _img.uvRect);
    }

    public void Show()
    {
        BuildIfNeeded();
        gameObject.SetActive(true);
        if (_cam != null) _cam.enabled = true;
        if (_costume != null) _costume.RefreshCostume();   // 每次进图重取当前装备
        // 【2026-12-05】换装会改变可见范围，每次进图重扫一次（协程等渲染完成）
        _trimmed = false;
        if (_trimCo != null) StopCoroutine(_trimCo);
        _trimCo = StartCoroutine(CoTrimUvToVisible());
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
