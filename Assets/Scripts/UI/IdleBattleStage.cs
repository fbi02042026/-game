using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 挂机页真单位战斗演出（2026-12-10 主人「像真战斗一样：我方和怪都动，怪死几秒后下一波循环」）。
///
/// 设计（照 TownHeroCostumePreview 的离屏 RT 范式）：
/// · 独立正交相机渲染到 RenderTexture，挂机页一张 RawImage 显示；
///   相机 depth=-80、位置隔离到 (4800,4800)、渲染到专属 RenderTexture；cullingMask = ~0（全部层），
///   与主/战斗相机隔离靠离屏坐标 + depth=-80 + 独立 RT，不靠层掩码；杜绝双相机黑屏。
/// · 玩家 / 队列1 的 3 个佣兵：实例化真战斗同款 unit prefab，只禁 UnitBase/Rigidbody2D 战斗逻辑，
///   UnitAnimation 保留并驱动移动/攻击演出；我方永不死亡、无血条、无飘字。
/// · 怪物：实例化真 Monster prefab，禁逻辑，走 AdventureUI.LoadMonsterSprite 换图；
///   从右侧走到我方，双方交替挥砍，被打若干次后 PlayDeath → 销毁 → 空档几秒按当前章/层重建下一波。
/// · 数值与伤害完全不进本类：只按 IdleBattleSimulator 的章/层取怪池，不写任何数值真源。
///
/// 单一职责：只做挂机页的真单位视觉舞台；不碰战斗系统、不碰挂机数值。
/// </summary>
public partial class IdleBattleStage : MonoBehaviour
{
    // 【2026-12-10 按真战斗真源重写】相机 1:1 复刻：orthoSize=CAMERA_ORTHO_SIZE(5.4)、aspect=0.5625。
    const int RtW = 720;
    const int RtH = 1280;
    const float StageOrthoSize = GameConfig.CAMERA_ORTHO_SIZE;   // 5.4，战斗同款
    const float StageAspect = (float)RtW / RtH;                  // 0.5625
    const float AllyStagger = 0.12f;
    const float MonsterStagger = 0.15f;

    // 🔴 站立线真源：UnitBase.GROUND_Y=-3.5（相对相机中心）；walk 框投影高≈1.335 → 车道偏移 ±0.55 内。
    // 旧代码把 y 写成 -3.2~-2.2 绝对值、跨度 1.0 超出 walk 带 → 主人说「人物没按 walk 范围」。
    const float GroundY = -3.5f;                                // 对齐 UnitBase.GROUND_Y（真战斗站立线）
    const float StageHalfW = StageOrthoSize * StageAspect;       // 3.0375，相机水平半宽
    // 我方 hero 在前(靠右)、佣兵在身后(靠左)，跟战斗 PlacePartyAt 一致；车道错落但都在 walk 带内。
    static readonly float[] AllyX     = { -1.1f, -1.7f, -2.2f, -2.6f };
    static readonly float[] AllyLane  = { -0.30f,  0.35f, -0.50f,  0.15f };
    static readonly float[] MonsterLane = { -0.40f, 0.30f, -0.10f };

    const string HeroPrefab = "Units/wanjia";
    // 🔴 2026-12-11：怪必须用真战斗同款 Monstersmoban（自带 ani 下 idle/run/attack/dead 四个片段）。
    // 旧值 Monster 是无 Animator 的单图 prefab → 死亡只能程序化倒地，跑动/攻击也都是假动作，
    // 主人报「怪是突然出现的、死亡没有击退动画」的根因之一。
    const string MonsterPrefab = "Prefabs/Monster/Monstersmoban";
    const string MonsterFallbackPrefab = "Prefabs/Monster/Monster";   // 控制器不可用时的程序化兜底
    const float IsolateX = 4800f;
    const float IsolateY = 4800f;

    // ===== 演出节奏（2026-12-10 T2：全部集中于此，不散落魔数）=====
    const float AllyAttackGap = 0.8f;          // 【2026-12-11 v5 作废·无人读取】旧串行挥砍间隔（改并行后按人 role.interval）
    const float MonsterAttackGap = 1.2f;       // 【2026-12-11 v5 作废·无人读取】旧怪挥砍间隔（改每只怪独立 CD）
    // 【2026-12-11 v5】出手改成并行（四人各打各的）后，原 4 刀会被 0.7 秒内砍完 → 一波看不清。
    // 提到 7 刀，一波≈4~5 秒，与旧串行节奏接近；纯演出常量，不碰任何数值真源。
    const int HitsPerMonster = 7;              // 单只怪挨打次数（含最后一击致死）
    const float MonsterApproachSeconds = 0.9f; // 【2026-12-11 v5 作废·无人读取】v4 固定 0.9 秒插值入场（现按 MonsterWalkSpeed 走）
    const float MonsterSpawnX = 4.4f;          // 怪生成 X：StageHalfW(3.04)+战斗进场边距1.35=右屏外，走进来
    const float MonsterSpawnStep = 0.25f;      // 【作废·保留追溯】出生 rel 现按身宽计算，无人读取
    const float MonsterEnterGap = 1.15f;       // 屏外排队间距（一只一个身位，防叠在一起）
    const float MonsterQueueMinRel = 4.10f;    // 出生 rel 下限（右屏缘 3.04 + 半个身位）
    const float MonsterApproachX = 1.9f;       // 【作废·保留追溯】v3 不设到位点，怪走到交战范围即打
    const float MonsterApproachStep = 0.5f;    // 【作废·保留追溯】v3 交战判定不再按站位排，无人读取
    const float SkirmishStep = 0.28f;          // 【2026-12-11 作废·保留追溯】原地跑改造后不再前压回位，无人读取
    const float SkirmishSeconds = 0.22f;       // 【2026-12-11 作废·保留追溯】旧走位时长，v2 行军/交战不再读取
    const float DeathAnimSeconds = 0.8f;       // 【2026-12-11 v5 作废·无人读取】改取 dead 片段真实时长（Fight.MonsterDeadClipSeconds）
    const float WaveGapSeconds = 1.5f;         // 全波死亡后到下一波的空档

    // ===== 2026-12-10 补强：我方前压 / 舞台内刀光 / 暴击表现（全部集中于此）=====
    const float AllyApproachDelta = 0.4f;      // 【2026-12-11 作废·保留追溯】原地跑改造后我方不物理前压，无人读取
    const float AllyCritChance = 0.2f;         // 【2026-12-11 v5 作废·无人读取】旧串行暴击演出概率
    const float CritSlashScaleMul = 1.3f;      // 【2026-12-11 v5 作废·无人读取】旧串行暴击刀光放大
    const float AllySlashBaseMul = 1.3f;       // 对齐真战斗「Ally 刀光 +30%」(BattleVFXSystem.cs:209)
    const float SlashLifeSeconds = 0.5f;       // 刀光播完销毁，避免无限堆积
    const float SlashZ = -0.2f;                // 刀光本地 z（_stageRoot 下，略靠前盖住单位）
    const string AllySlashPath = "VFX/Shared/Ally/MeleeSlash/刀光1";
    const string EnemySlashPath = "VFX/Shared/Enemy/MeleeSlash/vfx_enemy_melee_hit";

    readonly List<GameObject> _spawned = new List<GameObject>();
    readonly List<UnitAnimation> _allyAnims = new List<UnitAnimation>();
    readonly List<UnitAnimation> _monsterAnims = new List<UnitAnimation>();
    Coroutine _showCo;
    // 【2026-12-11 战斗同款】地面用挂机页 map 自带的 1/2/3 视差层（ParallaxBackground），
    // 由舞台推进量驱动；不再自造任何地面素材。
    IdleStageScenery _scenery;

    Camera _cam;
    RenderTexture _rt;
    RawImage _view;
    Transform _stageRoot;
    GameObject _allySlashPrefab;   // 缓存 Resources 加载结果，避免每次挥砍都 Load
    GameObject _enemySlashPrefab;
    bool _built;
    bool _diagStarted;   // 像素诊断只在页面 active 后跑一次（预加载 inactive 时协程不推进）

    /// <summary>由 IdleDriver 在创建 RawImage 后显式调用：绑定显示目标并一次性构建舞台。</summary>
    public void EnsureStage(RawImage view)
    {
        _view = view;
        BuildIfNeeded();
        if (_cam != null) _cam.enabled = true;
        TryStartShow();
    }

    void OnEnable()
    {
        // 【2026-12-09 修「没看到玩家佣兵和敌人」】PreloadOnce 末尾 SetActive(false) 会走 OnDisable 关相机，
        // 之后 ShowPage 再 SetActive(true) 必须有 OnEnable 把相机开回来，否则 RT 一直是空的、舞台看不见。
        // 【2026-12-10 加固】整页 Canvas 在 PreloadOnce 被 strip/rebuild，RawImage.texture 与相机
        // targetTexture 可能在层级重建中丢失；每次页面 active 都幂等重绑，排除显示链路断链。
        if (_cam != null)
        {
            if (_rt != null && _cam.targetTexture != _rt) _cam.targetTexture = _rt;
            _cam.enabled = true;
        }
        if (_view != null && _rt != null && _view.texture != _rt) _view.texture = _rt;
        TryStartShow();
    }

    void OnDisable()
    {
        StopShow();
        _diagStarted = false;   // 页面隐藏→再显示时重新诊断（预加载那次协程被 SetActive(false) 打断）
        if (_cam != null) _cam.enabled = false;
    }

    void OnDestroy()
    {
        StopShow();
        if (_rt != null)
        {
            if (_cam != null) _cam.targetTexture = null;
            _rt.Release();
            Destroy(_rt);
            _rt = null;
        }
        for (int i = 0; i < _spawned.Count; i++)
            if (_spawned[i] != null) Destroy(_spawned[i]);
        _spawned.Clear();
        _scenery = null;   // 视差组件挂在 map 上，随页面销毁，不额外处理
        _allyAnims.Clear();
        _monsterAnims.Clear();
        if (_cam != null) Destroy(_cam.gameObject);
        if (_stageRoot != null) Destroy(_stageRoot.gameObject);
    }

    /// <summary>每帧推进：队伍前进 + 相机跟随 + 地面视差后退（波间不中断）。</summary>
    void Update()
    {
        if (!isActiveAndEnabled) return;
        TickAdvance(Time.deltaTime);
    }

    void BuildIfNeeded()
    {
        if (_built) return;
        _built = true;

        _rt = new RenderTexture(RtW, RtH, 16, RenderTextureFormat.ARGB32);
        _rt.Create();
        if (_view != null) _view.texture = _rt;

        // 【2026-12-10 修「看不到人和怪」根因】相机绝不挂 UI Canvas 子树：
        // 本组件挂在挂机页 prefab 根（Canvas 子节点）下，若相机 SetParent(transform)，
        // CanvasScaler 会按屏幕缩放/位移整个 UI 子树 → 相机 world 坐标与 z 深度被污染 → RT 渲染空。
        // 工程里能正常显示的 3 个离屏 RT（TownHeroCostumePreview / GridMapPlayer / PetArt）全部用独立根；
        // 这里同样用场景根（不 SetParent），位置取绝对世界坐标 (4800,4800)，OnDestroy 显式销毁。
        var camGo = new GameObject("IdleStageCam");
        camGo.transform.position = new Vector3(IsolateX, IsolateY, -10f);
        _cam = camGo.AddComponent<Camera>();
        _cam.orthographic = true;
        _cam.orthographicSize = StageOrthoSize;
        _cam.aspect = StageAspect;   // 🔴 必设：离屏 RT 的宽高比不会自动落到相机，漏设=画面横向拉伸+怪出屏
        _cam.clearFlags = CameraClearFlags.SolidColor;
        _cam.backgroundColor = new Color(0f, 0f, 0f, 0f);
        _cam.allowHDR = false;
        _cam.allowMSAA = false;
        _cam.cullingMask = ~0;
        _cam.targetTexture = _rt;
        _cam.nearClipPlane = 0.1f;
        _cam.farClipPlane = 50f;
        _cam.depth = -80;

        // 世界单位根节点：跟随相机隔离坐标，只用普通 Transform，不进战斗 unitRoot。
        // 单位根同样必须独立：相机与单位都在 (4800,4800) 隔离世界坐标，靠绝对坐标对齐，
        // 不能靠 UI 父节点相对定位（CanvasScaler 污染见上）。
        var rootGo = new GameObject("IdleStageUnits");
        rootGo.transform.position = new Vector3(IsolateX, IsolateY, 0f);
        _stageRoot = rootGo.transform;

        // 【2026-12-11 战斗同款】地面 = 挂机页 map 下现成的 1/2/3 视差层，
        // 与真战斗 AutoGameInitializer.EnsureParallaxOnMaproot 同一套组件与公式。
        _scenery = new IdleStageScenery();
        _scenery.Build(transform);
        SpawnPlayer();
        SpawnSquad();
        SpawnMonsters();
        // 【2026-12-10 诊断】主人看不见战斗演出：日志已证单位创建成功、协程在跑（2_Attack 在播），
        // 断点在「RT 渲染」或「RawImage 显示」哪一环。这条日志一次运行即可分辨。
        Debug.Log("[IdleBattleStage] 舞台构建完成 RT=" + _rt.width + "x" + _rt.height +
            " 相机enabled=" + (_cam != null && _cam.enabled) +
            " 相机pos=" + (_cam != null ? _cam.transform.position.ToString() : "null") +
            " 单位数=" + _spawned.Count +
            " 我方Anim=" + _allyAnims.Count +
            " 怪物Anim=" + _monsterAnims.Count);
    }

    /// <summary>等几帧后读 RT 中心像素，判断 RT 是否有渲染内容。</summary>
    System.Collections.IEnumerator DiagnoseRtContent()
    {
        yield return new WaitForSeconds(0.5f);
        if (_rt == null || !_rt.IsCreated()) { Debug.Log("[IdleBattleStage] RT 未创建"); yield break; }
        // RenderTexture 没有 SetPixel/GetPixel（那是 Texture2D 的），用 active + ReadPixels 读。
        var prevActive = RenderTexture.active;
        RenderTexture.active = _rt;
        var tex = new Texture2D(RtW, RtH, TextureFormat.RGBA32, false);
        tex.ReadPixels(new Rect(0, 0, RtW, RtH), 0, 0);
        tex.Apply();
        RenderTexture.active = prevActive;

        Color px = tex.GetPixel(RtW / 2, RtH / 2);
        Debug.Log("[IdleBattleStage] RT像素诊断: 中心像素=(" + px.r + "," + px.g + "," + px.b + "," + px.a + ") " +
            "RT有内容=" + (px.a > 0.01f));
        if (_spawned.Count > 0)
        {
            var hero = _spawned[0];
            if (hero != null)
            {
                Vector3 wp = hero.transform.position;
                float pxX = (wp.x - IsolateX) / (StageOrthoSize * StageAspect * 2f) * RtW + RtW * 0.5f;
                float pxY = (wp.y - IsolateY) / (StageOrthoSize * 2f) * RtH + RtH * 0.5f;
                if (pxX >= 0 && pxX < RtW && pxY >= 0 && pxY < RtH)
                {
                    Color heroPx = tex.GetPixel((int)pxX, (int)pxY);
                    Debug.Log("[IdleBattleStage] 英雄像素(" + (int)pxX + "," + (int)pxY + ") = (" +
                        heroPx.r + "," + heroPx.g + "," + heroPx.b + "," + heroPx.a + ")");
                }
            }
        }
        Object.Destroy(tex);
    }

    /// <summary>玩家：真 wanjia prefab，禁用逻辑只留站姿，站队伍最左。</summary>
    void SpawnPlayer()
    {
        var prefab = Resources.Load<GameObject>(HeroPrefab);
        if (prefab == null)
        {
            Debug.LogError("[IdleBattleStage] 缺玩家 prefab: Resources/" + HeroPrefab);
            return;
        }
        var go = Instantiate(prefab, _stageRoot);
        go.name = "IdleStageHero";
        go.transform.localPosition = new Vector3(AllyX[0], GroundY + AllyLane[0], 0f);
        go.transform.localRotation = Quaternion.identity;
        EnsureStageAnim(go);
        // 【2026-12-10 对齐战斗朝向】wanjia spriteDefaultFacesRight=false，战斗 facingDir=1(朝右) → scale.x=-absX。
        go.transform.localScale = new Vector3(-1f, 1f, 1f);
        DisableUnitLogic(go);
        _spawned.Add(go);
        CacheAnim(go, HeroPrefab, _allyAnims);
        RegisterHeroRole();   // 近战贴身（与真战斗玩家普攻一致）
    }

    /// <summary>队列1（真源 SquadPresetSystem.QueueOf(data,0)）的佣兵，跟战斗同款 prefab，站玩家右侧。</summary>
    void SpawnSquad()
    {
        var data = SaveSystem.Instance != null ? SaveSystem.Instance.Data : null;
        var queue = SquadPresetSystem.QueueOf(data, 0);
        if (queue == null || queue.Count == 0) return;

        var mm = MercenaryManager.Instance;
        int shown = 0;
        for (int i = 0; i < queue.Count && shown < SquadPresetSystem.Size; i++)
        {
            string hireId = queue[i];
            if (string.IsNullOrEmpty(hireId)) continue;

            // 【2026-12-09 修】队列存的是 hireId（H001/H005/H011），GetPrefabName 认的是 assetId
            // （dunbing101/gongshou101/naima101）。真战斗进本同样先过 ResolveAssetId 再取 prefab；
            // 直接把 H001 传进去会原样返回 → Units/H001 三层兜底全失败（WavePlanner.Execute.cs:622 踩过同一个坑）。
            string assetId = MercRosterDefs.ResolveAssetId(hireId);
            if (string.IsNullOrEmpty(assetId))
            {
                Debug.LogError("[IdleBattleStage] hireId 解析 assetId 失败：" + hireId);
                continue;
            }
            string prefabName = mm != null ? mm.GetPrefabName(assetId) : assetId;
            // 走 MercenaryManager 唯一加载出口（含三级回退），不在展示层重写第二份 Resources.Load。
            var prefab = MercenaryManager.TryLoadUnitPrefab(prefabName, assetId);
            if (prefab == null)
            {
                Debug.LogError("[IdleBattleStage] 缺佣兵 prefab: Units/" + prefabName + " (hire=" + hireId + ", asset=" + assetId + ")");
                continue;
            }
            var go = Instantiate(prefab, _stageRoot);
            go.name = "IdleStageMerc_" + hireId;
            go.transform.localPosition = new Vector3(
                AllyX[Mathf.Min(shown + 1, AllyX.Length - 1)],
                GroundY + AllyLane[Mathf.Min(shown + 1, AllyLane.Length - 1)], 0f);
            go.transform.localRotation = Quaternion.identity;
            EnsureStageAnim(go);
            // 与战斗同款：merc spriteDefaultFacesRight=false，朝右 → scale.x=-1。
            go.transform.localScale = new Vector3(-1f, 1f, 1f);
            DisableUnitLogic(go);
            _spawned.Add(go);
            CacheAnim(go, "Units/" + prefabName, _allyAnims);
            RegisterMercRole(assetId);   // 近战/弓/法按 MercRosterDefs.JobKindOf 唯一判档
            shown++;
        }
    }

    /// <summary>怪物：真 Monster prefab 从右侧入场，走现有怪池与换图出口；每波重建时按当前章/层重取池子（T3）。</summary>
    void SpawnMonsters()
    {
        var monsterPrefab = Resources.Load<GameObject>(MonsterPrefab);
        if (monsterPrefab == null) monsterPrefab = Resources.Load<GameObject>(MonsterFallbackPrefab);
        if (monsterPrefab == null)
        {
            Debug.LogError("[IdleBattleStage] 缺怪物 prefab: Resources/" + MonsterPrefab + " / " + MonsterFallbackPrefab);
            return;
        }

        int chapter = MainQuestSystem.CurrentChapter();
        int layer = IdleLayerDefs.LayerOf(IdleBattleSimulator.TotalKills);
        var cfg = ConfigManager.Instance;
        if (cfg == null) return;
        var pool = cfg.GetWaveMonsterPool(chapter, layer % GameConfig.STAGES_PER_CHAPTER); // 层数循环映射回章内关号 0..9，池子恒非空
        if (pool == null || pool.Count == 0)
        {
            // 【2026-12-11 主人「要不看不到怪」】池子取不到时旧版直接 return = 一只怪都没有（=屏幕空），
            // 改成报错可见 + 起一只纯展示怪（不碰数值真源），保证画面里一定有敌人。
            Debug.LogError("[IdleBattleStage] 怪池为空 chapter=" + chapter + " layer=" + layer
                + "（GetWaveMonsterPool 返回空，起展示怪兜底）");
            SpawnFallbackMonster();
            return;
        }

        int shown = 0;
        for (int i = 0; i < pool.Count && shown < 3; i++)
        {
            var m = pool[i];
            if (m == null || m.isBoss || m.spriteIndex >= GameConfig.BOSS_SPRITE_START) continue;
            var go = Instantiate(monsterPrefab, _stageRoot);
            go.name = "IdleStageMonster_" + m.id;
            go.transform.localRotation = Quaternion.identity;
            // 🔴 怪大小真源：真战斗 Monster.Init 用 GameConfig.RollMonsterRootScale（普通怪含×1.2）。
            float monsterScale = GameConfig.GetUnitScale();
            go.transform.localScale = new Vector3(monsterScale, monsterScale, monsterScale);
            DisableUnitLogic(go);
            // 【2026-12-11】Monstersmoban 不挂 UnitAnimation：必须补。它自带 Animator + "Monster" 控制器，
            // UnitAnimation.Awake 会识别 → clip 模式（idle/run/attack/dead 四段真动画，死亡播主人自己做的倒地）。
            EnsureStageAnim(go);
            // 血条/火环/受击附肢在真战斗里由 Monster 脚本按需开关；舞台不挂 Monster → 自己关掉
            PrepareMonsterVisual(go);

            // 【2026-12-11 与真战斗同一换图链】Monster.Init.LoadSprite 的顺序：
            // 有 spriteIndex 就按序号取，没有就同章随机；再退回舞台侧旧出口。
            int monChapter = GameConfig.GetMonsterChapter(chapter);
            Sprite sp = null;
            var loader = MonsterSpriteLoader.Instance;
            if (loader != null)
            {
                sp = m.spriteIndex > 0
                    ? loader.LoadMonsterSprite(monChapter, m.spriteIndex - 1)
                    : loader.GetRandomMonsterSprite(monChapter);
            }
            if (sp == null) sp = AdventureUI.LoadMonsterSprite(m);
            var bodySr = FindMonsterBody(go);
            if (sp == null)
                Debug.LogError("[IdleBattleStage] 怪物图缺失：" + (m.id ?? "?") + " spriteIndex=" + m.spriteIndex
                    + " chapter=" + monChapter + "（该只无图，检查 MonsterSpriteRegistry）");
            else if (bodySr != null)
            {
                // 只认 "Monsters" 子节点（真战斗 Monster.Init.cs:698-702 同序），
                // 不能 GetComponentsInChildren 全量替换，否则影子/特效子节点的图会被主体图覆盖。
                bodySr.sprite = sp;
                bodySr.enabled = true;
                var c = bodySr.color;
                c.a = 1f;
                bodySr.color = c;
            }
            else
                Debug.LogError("[IdleBattleStage] 怪物 prefab 无主体 SpriteRenderer：" + (m.id ?? "?"));

            // 🔴 clip/proc 两条链都要重采基准，否则会被每帧改回 1；朝向与真战斗 Init 一致（flipX=false）
            var monsterAnim = go.GetComponent<UnitAnimation>();
            if (monsterAnim != null)
            {
                monsterAnim.SetFlipXFacing(false);
                monsterAnim.RecacheBaseScale();
            }

            // 🔴 出生点：按身体实际世界半宽算，保证整只都在右屏外。
            // 旧值写死 rel=4.4：怪 scale≈3.2 时半个身子早就伸进屏幕（屏右缘 3.04）= 主人报「突然出现」。
            float birthRel = Mathf.Max(MonsterQueueMinRel, StageHalfW + BodyHalfWidth(go) + 0.30f)
                             + shown * MonsterEnterGap;
            go.transform.localPosition = new Vector3(birthRel,
                GroundY + MonsterLane[Mathf.Min(shown, MonsterLane.Length - 1)], 0f);

            _spawned.Add(go);
            CacheAnim(go, MonsterPrefab + "/" + (m.id ?? "?"), _monsterAnims);
            SetMonsterEnterRel(monsterAnim, birthRel);   // 入场起点交给演出侧（Fight.cs 的 _monsterRel）
            shown++;
        }
    }

    /// <summary>
    /// 【2026-12-10 挂机展示阉割装配】纯 SPUM prefab 不带 UnitAnimation，战斗侧靠 AddComponent&lt;Hero/Mercenary&gt;() 的 Awake 补出；
    /// 挂机展示不挂战斗脚本（避开 Hero 单例、不入 _activeMercs、不写数值），直接补 UnitAnimation 即可——
    /// 它的 Awake 只抓 SPUM/Animator/SpriteRenderer，与 Hero/Mercenary 无关（UnitAnimation.cs:119-163）。
    /// 注意：dunbing101 根节点 m_IsActive=0，必须先激活，Awake 才会跑。
    /// </summary>
    static void EnsureStageAnim(GameObject go)
    {
        if (!go.activeSelf) go.SetActive(true);
        if (go.GetComponent<UnitAnimation>() == null) go.AddComponent<UnitAnimation>();
    }

    /// <summary>缓存演出用 UnitAnimation；prefab 没挂就 LogError 报名字（不兜底、不静默）。</summary>
    static void CacheAnim(GameObject go, string prefabLabel, List<UnitAnimation> bucket)
    {
        var anim = go.GetComponent<UnitAnimation>();
        if (anim == null)
        {
            Debug.LogError("[IdleBattleStage] prefab 缺 UnitAnimation：" + prefabLabel + "（该单位不参与演出动画，不兜底）");
            return;
        }
        // 【2026-12-11 v2】回归真战斗同值（GameConfig.MOVE_ANIM_SPEED_SCALE），
        // 不再人为改每人的播放速度 —— 速度不一致会让跑步帧乱跳，看着像「每个动作都播了一遍」。
        // 错峰交给出手相位（AllyRole.phase）与攻击间隔。
        anim.moveAnimSpeedScale = GameConfig.MOVE_ANIM_SPEED_SCALE;
        bucket.Add(anim);
    }

    /// <summary>禁用战斗逻辑组件；UnitAnimation 保持启用（自有 Update/LateUpdate 驱动演出，不碰它）。</summary>
    static void DisableUnitLogic(GameObject go)
    {
        foreach (var ub in go.GetComponentsInChildren<UnitBase>(true)) ub.enabled = false;
        foreach (var rb in go.GetComponentsInChildren<Rigidbody2D>(true))
        {
            rb.simulated = false;
            rb.velocity = Vector2.zero;
        }
        // 故意不碰 UnitAnimation：SetMove/PlayAttack/PlayDamaged/PlayDeath 由下面的演出协程驱动。
    }

    /// <summary>
    /// 【2026-12-11】Monstersmoban 的附肢处理：血条 / 火环 / 受击特效 / 标记全部关掉，
    /// 只留 "Monsters" 主体 + "shadow" 脚下阴影，视觉与旧单图怪一致。
    /// 真战斗里这些节点由 Monster 脚本按需开关，舞台不挂 Monster，必须自己关（否则挂机页会飘一条空血条）。
    /// 排序也对齐旧怪（Default 层 / 主体 order 5 / 阴影 4），避免换 prefab 后被背景挡住。
    /// </summary>
    static void PrepareMonsterVisual(GameObject go)
    {
        string[] hide = { "HPBar", "fire", "beattack", "JY" };
        for (int i = 0; i < hide.Length; i++)
        {
            var t = go.transform.Find(hide[i]);
            if (t != null) t.gameObject.SetActive(false);
        }
        // 影子：prefab 里 shadow 的 z=-16000，正交相机远裁 1000 → 永远不渲染（真战斗 Monster.Init 同样归零）。
        // 只改深度，不动主人摆的 x / y / 缩放 / 贴图。
        var shadow = go.transform.Find("shadow");
        if (shadow != null)
        {
            var lp = shadow.localPosition;
            if (Mathf.Abs(lp.z) > 0.0001f) shadow.localPosition = new Vector3(lp.x, lp.y, 0f);
        }
        var srs = go.GetComponentsInChildren<SpriteRenderer>(true);
        for (int i = 0; i < srs.Length; i++)
        {
            var sr = srs[i];
            if (sr == null || sr.transform == go.transform) continue;
            sr.sortingOrder = sr.transform.name == "shadow" ? 4 : 5;
        }
    }

    /// <summary>怪物主体 SpriteRenderer（只认 "Monsters" 子节点，与真战斗同一出口）。</summary>
    static SpriteRenderer FindMonsterBody(GameObject go)
    {
        var body = go.transform.Find("Monsters");
        var sr = body != null ? body.GetComponent<SpriteRenderer>() : null;
        if (sr == null) sr = go.GetComponentInChildren<SpriteRenderer>(true);
        return sr;
    }

    /// <summary>怪物主体世界半宽（含 root 缩放），用来把出生点推到右屏外。</summary>
    static float BodyHalfWidth(GameObject go)
    {
        var sr = FindMonsterBody(go);
        if (sr == null || sr.sprite == null) return 1.2f;
        return Mathf.Abs(sr.bounds.size.x) * 0.5f;
    }

    // ===== T2：演出状态机（纯视觉，不读写 IdleBattleSimulator 数值）=====
    void TryStartShow()
    {
        if (_showCo != null || !_built || !isActiveAndEnabled) return;
        _showCo = StartCoroutine(CoBattleShow());
    }

    void StopShow()
    {
        if (_showCo == null) return;
        StopCoroutine(_showCo);
        _showCo = null;
    }

    /// <summary>
    /// T2：舞台内独立刀光。不能走 BattleVFXSystem.PlaySlash —— 它会把特效 z 改成 BattleManager.unitRoot.z
    /// 且 SetParent 到主世界 VFX 根（BattleVFXSystem.cs:263-267），离屏 RT 舞台在 (4800,4800) 会完全看不到。
    /// 这里直接实例化到 _stageRoot 下，全程 localPosition/localRotation；缺 prefab 只 LogError 不兜底。
    /// </summary>
    void SpawnStageSlash(bool allyFaction, Vector3 localPos, int facingDir, float scaleMul = 1f)
    {
        string path = allyFaction ? AllySlashPath : EnemySlashPath;
        var prefab = allyFaction ? _allySlashPrefab : _enemySlashPrefab;
        if (prefab == null)
        {
            prefab = Resources.Load<GameObject>(path);
            if (prefab == null)
            {
                Debug.LogError("[IdleBattleStage] 缺刀光 prefab: Resources/" + path + "（舞台内不生成刀光，不兜底）");
                return;
            }
            if (allyFaction) _allySlashPrefab = prefab;
            else _enemySlashPrefab = prefab;
        }

        var go = Instantiate(prefab, _stageRoot);
        go.transform.localPosition = localPos;
        // 朝左用绕 Y 轴 180°，绝不用负 scale.x（粒子包围盒/UV 算反会整条看不见，BattleVFXSystem.cs:210-233 踩过）
        go.transform.localRotation = facingDir < 0
            ? Quaternion.Euler(0f, 180f, 0f) * prefab.transform.localRotation
            : prefab.transform.localRotation;
        float mul = (allyFaction ? AllySlashBaseMul : 1f) * Mathf.Max(0.01f, scaleMul);
        Vector3 bs = prefab.transform.localScale;
        go.transform.localScale = new Vector3(Mathf.Abs(bs.x) * mul, bs.y * mul, bs.z * mul);

        // 与真战斗一致：粒子本地模拟 + 层级缩放，绕 Y 镜像后补 flip.x 翻 UV，排序压在单位之上
        var psrs = go.GetComponentsInChildren<ParticleSystemRenderer>(true);
        for (int i = 0; i < psrs.Length; i++)
        {
            var r = psrs[i];
            if (r == null) continue;
            if (r.maxParticleSize < 2f) r.maxParticleSize = 100f;
            r.sortingLayerName = GameConfig.BATTLE_SORTING_LAYER;
            r.sortingOrder = GameConfig.SORT_VFX + 5;
            r.enabled = true;
            r.flip = facingDir < 0 ? new Vector3(1f, 0f, 0f) : Vector3.zero;
        }
        var srs = go.GetComponentsInChildren<SpriteRenderer>(true);
        for (int i = 0; i < srs.Length; i++)
        {
            if (srs[i] == null) continue;
            srs[i].sortingLayerName = GameConfig.BATTLE_SORTING_LAYER;
            srs[i].sortingOrder = GameConfig.SORT_VFX + 5;
        }
        var pss = go.GetComponentsInChildren<ParticleSystem>(true);
        for (int i = 0; i < pss.Length; i++)
        {
            if (pss[i] == null) continue;
            var main = pss[i].main;
            main.simulationSpace = ParticleSystemSimulationSpace.Local;
            main.scalingMode = ParticleSystemScalingMode.Hierarchy;
            pss[i].Clear(true);
            pss[i].Play(true);
        }
        Destroy(go, SlashLifeSeconds);
    }

    /// <summary>PlayDeath 不可逆：死亡怪必须销毁重建，不能复用。</summary>
    void DestroyMonster(int index)
    {
        if (index < 0 || index >= _monsterAnims.Count) return;
        var anim = _monsterAnims[index];
        _monsterAnims.RemoveAt(index);
        if (anim == null) return;
        var go = anim.gameObject;
        _spawned.Remove(go);
        if (go != null) Destroy(go);
    }
}
