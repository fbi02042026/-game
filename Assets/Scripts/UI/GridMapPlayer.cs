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
    /// 棋子高度。唯一真源 = 地块源尺寸的一半（GridMapTile.SourceSize 256 ÷ 2 = 128），
    /// 2026-12-02 主人要求「按地块一半大小」；2026-12-04 曾被误按「形象太小放大2倍」改成 256
    ///（整块地块），12-06 主人纠正仍按半格，现回归 128。底边仍对齐格心（pivot 0.5,0），不要改 pivot。
    /// 【2026-12-05】FootOffsetY 已由主人拍板改为顶面菱心偏移（见常量处注释），别再当 0 改回去。
    /// </summary>
    public const float Height = GridMapTile.SourceSize * 0.5f;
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
    /// 【2026-12-06 主人拍板「走路的速率变正常点 跟战斗里一个观感」】
    /// 格子地图世界坐标下的匀速移速（px/s）。格距约 135px，30px/s ≈ 4.5s/格，
    /// 跟战斗里玩家移速观感一致（BASE_MOVE_SPEED=0.96 世界单位/s，角色 128px 高）。
    /// 【2026-12-06 主人反馈「还是快 减慢一倍」】60→30。
    /// 【2026-12-06 主人反馈「玩家走的太慢了 增加20%」】30×1.2=36。
    /// 【2026-12-06 主人再次要求「玩家移动速度加快20%」】36×1.2=43.2。
    /// 【2026-12-07 主人要求「玩家在地图上的移速+50%」】43.2×1.5=64.8。
    /// 【2026-12-08 主人要求「玩家在地图行走速度+20%」】64.8×1.2=77.76。
    /// 不再依赖 WalkStepInterval 步频——连续走不停顿，到格心立即走下一步。
    /// </summary>
    const float WalkSpeed = 77.76f;
    /// <summary>【2026-12-06 主人要求「走到下一个格子的时候下沉一下再恢复」】走路踩地脉冲幅度（px）。
    /// 正值=向下沉（Abs(Sin) 取负 → 脚往下踩再弹回），站定归零。比旧 3px 大让踩地感明显。</summary>
    const float WalkBobAmp = 5f;
    const float WalkBobFreq = 6f;   // 【2026-12-06】移速减半后同步减半（12→6），踩地节奏跟上脚步
    /// <summary>
    /// 走动动画倍率：1.0 正常步态。
    /// 【2026-12-06 主人反馈「动画播放太快」】移速 60→30 后动画没跟着慢，1.0→0.5 同步减半。
    /// </summary>
    const float WalkAnimSpeed = 0.5f;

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
        _cam.orthographicSize = 1.5f;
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
        // 🔴 2026-12-06 修正「倒着跑」：wanjia 原画面朝左，scale.x=+1 才是朝左。
        // _faceDir 的语义是「视觉朝向」(+1 朝右 / -1 朝左)，写进 localScale.x 必须取相反数。
        // 直接写 _faceDir 会让目标在右时(dir=+1)仍朝左，走路看着像倒着跑。
        _heroGo.transform.localScale = new Vector3(-_faceDir * HeroScale, HeroScale, HeroScale);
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
            // 【2026-12-06 修复「行走动画不播」】预制体序列化的动画列表可能为空（wanjia 拖入后未跑 PopulateAnimationLists），
            // 照 SPUM 示例 PlayerObj.cs：先检查 allListsHaveItemsExist，空则 PopulateAnimationLists 加载 clips，
            // 再 OverrideControllerInit（它把 IDLE_List/MOVE_List 等填进 StateAnimationPairs）。
            if (!_spum.allListsHaveItemsExist()) _spum.PopulateAnimationLists();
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
                    // 原画朝左：朝右(dir=+1)要镜像，故 localScale.x 取朝向的相反数（同 BuildIfNeeded）
                    _heroGo.transform.localScale = new Vector3(-_faceDir * HeroScale, HeroScale, HeroScale);
                }
            }
        }

        // 【2026-12-06 主人要求「走到下一个格子的时候下沉一下再恢复」】
        // 走路时向下踩地脉冲（取负 → 脚往下沉再弹回），站定归零；叠在落点上不悬空。
        float bob = _moving ? -Mathf.Abs(Mathf.Sin(Time.unscaledTime * WalkBobFreq)) * WalkBobAmp : 0f;
        _rt.anchoredPosition = _visualPos + new Vector2(0f, bob + _rippleOffset);
    }

    /// <summary>【2026-12-06】棋子是否已到达当前目标格心（供 Walk.cs 判断是否走下一步）。</summary>
    public bool HasReachedTarget()
    {
        return (_target - _visualPos).sqrMagnitude < 1f;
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

        // 🔴【2026-12-06 二次修「玩家被拉伸」】上一轮只裁 uv、没同步改物理框：
        // 可见人形约 192×111 被塞进 192×256 的 RawImage → 纵向硬拉 2.3 倍（截图里又细又长）。
        // 正解：扫出可见 bbox，uv 裁到 bbox 的同时把 RawImage 物理框按同一宽高比等比设置
        //（高度仍为 Height=半格 128 不动），像素 1:1 等比放大 —— 脚落格心 + 比例不变形。
        var px = probe.GetPixels32();   // bottom-up：每像素 1 个 Color32，.a = alpha 字节
        int xMin = RtW, xMax = -1, yMin = RtH, yMax = -1;
        for (int y = 0; y < RtH; y++)
        {
            int baseIdx = y * RtW;
            for (int x = 0; x < RtW; x++)
            {
                if (px[baseIdx + x].a <= VisibleAlpha) continue;
                if (x < xMin) xMin = x;
                if (x > xMax) xMax = x;
                if (y < yMin) yMin = y;
                if (y > yMax) yMax = y;
            }
        }
        Destroy(probe);

        int visW = xMax - xMin + 1, visH = yMax - yMin + 1;
        if (visW <= 0 || visH < RtH * 0.15f)
        {
            // RT 全透明 / 可见高度异常（读盘失败或相机没渲染）：回全幅 + 默认框，不硬算避免把框撑爆。
            _img.uvRect = new Rect(0f, 0f, 1f, 1f);
            if (_rt != null) _rt.sizeDelta = new Vector2(Height * RtW / RtH, Height);
            _trimmed = true;
            Debug.LogWarning("[GridMapPlayer] uv 裁剪：可见区异常 " + visW + "x" + visH
                             + "，保持全幅（检查相机/RT 是否正常渲染）");
            yield break;
        }

        // uv 原点在纹理左下角：裁到可见 bbox → 可见像素底边（脚）正好落在 RawImage 底边 = 格心。
        // 【2026-12-06 主人拍板修「待机正常、走路被裁」】固定 bbox 的 uvRect 会裁掉走路动画
        // 挥出的手臂/武器（待机帧边界 < 走路帧边界）→ 给 uvRect 左右各 20%、顶部 5% 余量；
        // 底部不加——脚必须贴 RawImage 底边 = 格心（12-05 拍板，不回退）。
        const float PadXRatio = 0.20f;
        const float PadTopRatio = 0.05f;
        float padX = visW * PadXRatio;
        float padTop = visH * PadTopRatio;
        // 【2026-12-06 主人实测】左边界不能减 padX：原 uX0=xMin-padX≈0.07（日志实测），
        // UV 窗口整体左移、角色在框里偏右被裁；主人手动填 X=0.16（≈xMin/RtW）才显示全。
        // 正解：padX 全加在右侧（容纳走路挥出的手臂/武器），左边界紧贴可见像素 xMin。
        // 总宽 uW=visW+2*padX 不变 → 框(sizeDelta)/W/H 全部不动，只把窗口右移 padX。
        float uX0 = xMin;
        float uX1 = Mathf.Min(RtW, xMax + 1f + padX * 2f);
        float uY0 = yMin;                       // 底边不动：脚贴 RawImage 底边 = 格心
        float uY1 = Mathf.Min(RtH, yMax + 1f + padTop);
        float uW = uX1 - uX0;
        float uH = uY1 - uY0;
        _img.uvRect = new Rect(uX0 / (float)RtW, uY0 / (float)RtH,
                               uW / (float)RtW, uH / (float)RtH);
        // 等比关键：框宽高比 = uvRect 宽高比（余量已含），高度固定 Height（12-04 拍板不动），宽度按比例反算，
        // 横纵同一放大倍数 → 不再出现纵向拉伸。
        if (_rt != null) _rt.sizeDelta = new Vector2(Height * uW / uH, Height);
        _trimmed = true;
        Debug.Log("[GridMapPlayer] uv 裁剪 bbox=(" + xMin + "," + yMin + ")-(" + xMax + "," + yMax + ")"
                  + " uv=" + _img.uvRect + " 框=" + _rt.sizeDelta);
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
