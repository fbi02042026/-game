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
public class IdleBattleStage : MonoBehaviour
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
    const string MonsterPrefab = "Prefabs/Monster/Monster";
    const float IsolateX = 4800f;
    const float IsolateY = 4800f;

    // ===== 演出节奏（2026-12-10 T2：全部集中于此，不散落魔数）=====
    const float AllyAttackGap = 0.8f;          // 我方挥砍间隔（> UnitAnimation 内部攻击锁 ~0.5s）
    const float MonsterAttackGap = 1.2f;       // 怪挥砍间隔（与我方交替）
    const int HitsPerMonster = 4;              // 单只怪挨打次数（含最后一击致死）
    const float MonsterApproachSeconds = 0.9f; // 怪从右侧走到我方耗时
    const float MonsterSpawnX = 4.4f;          // 怪生成 X：StageHalfW(3.04)+战斗进场边距1.35=右屏外，走进来
    const float MonsterSpawnStep = 0.25f;      // 屏外横向间距
    const float MonsterApproachX = 1.9f;       // 到位 X（屏内右侧，3 只都在半宽 3.04 内）
    const float MonsterApproachStep = 0.5f;
    const float SkirmishStep = 0.28f;          // 走位：每次攻防单位前后位移（战斗追击/后退观感）
    const float SkirmishSeconds = 0.22f;       // 一段走位用时
    const float DeathAnimSeconds = 0.8f;       // 死亡动画等待（对齐 UnitAnimation.procDeathDuration）
    const float WaveGapSeconds = 1.5f;         // 全波死亡后到下一波的空档

    // ===== 2026-12-10 补强：我方前压 / 舞台内刀光 / 暴击表现（全部集中于此）=====
    const float AllyApproachDelta = 0.4f;      // 我方前压距离（在起始 x 上 +0.4，到位即停；受击不后退）
    const float AllyCritChance = 0.2f;         // 我方暴击演出概率（仅视觉，不读写数值真源）
    const float CritSlashScaleMul = 1.3f;      // 暴击刀光额外放大
    const float AllySlashBaseMul = 1.3f;       // 对齐真战斗「Ally 刀光 +30%」(BattleVFXSystem.cs:209)
    const float SlashLifeSeconds = 0.5f;       // 刀光播完销毁，避免无限堆积
    const float SlashZ = -0.2f;                // 刀光本地 z（_stageRoot 下，略靠前盖住单位）
    const string AllySlashPath = "VFX/Shared/Ally/MeleeSlash/刀光1";
    const string EnemySlashPath = "VFX/Shared/Enemy/MeleeSlash/vfx_enemy_melee_hit";

    readonly List<GameObject> _spawned = new List<GameObject>();
    readonly List<UnitAnimation> _allyAnims = new List<UnitAnimation>();
    readonly List<UnitAnimation> _monsterAnims = new List<UnitAnimation>();
    Coroutine _showCo;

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
        _allyAnims.Clear();
        _monsterAnims.Clear();
        if (_cam != null) Destroy(_cam.gameObject);
        if (_stageRoot != null) Destroy(_stageRoot.gameObject);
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
            shown++;
        }
    }

    /// <summary>怪物：真 Monster prefab 从右侧入场，走现有怪池与换图出口；每波重建时按当前章/层重取池子（T3）。</summary>
    void SpawnMonsters()
    {
        var monsterPrefab = Resources.Load<GameObject>(MonsterPrefab);
        if (monsterPrefab == null)
        {
            Debug.LogError("[IdleBattleStage] 缺怪物 prefab: Resources/" + MonsterPrefab);
            return;
        }

        int chapter = MainQuestSystem.CurrentChapter();
        int layer = IdleLayerDefs.LayerOf(IdleBattleSimulator.TotalKills);
        var cfg = ConfigManager.Instance;
        if (cfg == null) return;
        var pool = cfg.GetWaveMonsterPool(chapter, layer % GameConfig.STAGES_PER_CHAPTER); // 层数循环映射回章内关号 0..9，池子恒非空
        if (pool == null) return;

        int shown = 0;
        for (int i = 0; i < pool.Count && shown < 3; i++)
        {
            var m = pool[i];
            if (m == null || m.isBoss || m.spriteIndex >= GameConfig.BOSS_SPRITE_START) continue;
            var go = Instantiate(monsterPrefab, _stageRoot);
            go.name = "IdleStageMonster_" + m.id;
            go.transform.localPosition = new Vector3(MonsterSpawnX + shown * MonsterSpawnStep,
                GroundY + MonsterLane[Mathf.Min(shown, MonsterLane.Length - 1)], 0f);
            go.transform.localRotation = Quaternion.identity;
            // 🔴 怪大小真源：真战斗用 GameConfig.GetUnitScale()≈3.15~3.78（RollMonsterRootScale 含×0.7，普通怪再×1.2）。
            // 旧代码写死 Vector3.one=1 → 怪只有玩家 1/3 大 = 主人说「怪怎么小/比例不对」。
            // spriteDefaultFacesRight=false → 朝左(dir=-1) 取 scale.x=+absX，朝我方。
            float monsterScale = GameConfig.GetUnitScale();
            go.transform.localScale = new Vector3(monsterScale, monsterScale, monsterScale);
            DisableUnitLogic(go);

            // 换图走唯一出口，缺图隐藏该单位（不兜底）。
            var sp = AdventureUI.LoadMonsterSprite(m);
            if (sp == null)
            {
                Debug.LogError("[IdleBattleStage] 怪物图缺失：" + (m.id ?? "?") + "，隐藏该单位");
                go.SetActive(false);
            }
            else
            {
                // 【2026-12-09 修】跟真战斗 Monster.Init.LoadSprite（Monster.Init.cs:698-702）同一顺序：
                // 只认 "Monsters" 子节点的 SpriteRenderer，找不到才退到第一个子节点；
                // 不能 GetComponentsInChildren 全量替换，否则影子/特效子节点的图会被怪物主体图覆盖。
                var body = go.transform.Find("Monsters");
                var sr = body != null ? body.GetComponent<SpriteRenderer>() : null;
                if (sr == null) sr = go.GetComponentInChildren<SpriteRenderer>(true);
                if (sr != null)
                {
                    sr.sprite = sp;
                    sr.enabled = true;
                    var c = sr.color;
                    c.a = 1f;
                    sr.color = c;
                }
                else
                    Debug.LogError("[IdleBattleStage] 怪物 prefab 无主体 SpriteRenderer：" + (m.id ?? "?"));
            }
            // 🔴 必须重缓存：UnitAnimation proc 模式 Awake 时 baseScale 缓存为 1，不 recache 会每帧把放大后的 scale 改回 1。
            var monsterAnim = go.GetComponent<UnitAnimation>();
            if (monsterAnim != null) monsterAnim.RecacheBaseScale();
            _spawned.Add(go);
            CacheAnim(go, MonsterPrefab + "/" + (m.id ?? "?"), _monsterAnims);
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

    IEnumerator CoBattleShow()
    {
        yield return null;

        // 【2026-12-10 修「诊断从没输出」】演出协程已被日志证明在跑，把 RT 像素诊断挂这里必执行；
        // 旧版放 OnEnable 里，但首次 OnEnable 时 _built=false、之后页面不再切 active → 永远不启动。
        if (!_diagStarted)
        {
            _diagStarted = true;
            StartCoroutine(DiagnoseRtContent());
        }

        // OnDisable 可能打断死亡动画；重启时先清掉已判死的怪，避免残留占位。
        for (int i = _monsterAnims.Count - 1; i >= 0; i--)
            if (_monsterAnims[i] == null || _monsterAnims[i].IsDead) DestroyMonster(i);

        while (true)
        {
            if (!isActiveAndEnabled) yield break;

            // 空波：按当前章/层重建（T3，SpawnMonsters 内部重取池子）
            if (_monsterAnims.Count == 0)
            {
                yield return new WaitForSeconds(WaveGapSeconds);
                SpawnMonsters();
                if (_monsterAnims.Count == 0) continue;
            }

            // 怪从右侧走到我方；我方同步小幅前压（物理位移 + 起跑动画，见 CoApproach）
            yield return CoApproach();

            int target = 0;
            int hits = 0;
            while (target < _monsterAnims.Count && isActiveAndEnabled)
            {
                // 【2026-12-10 对齐战斗「不能站着打」】出手间隙双方持续小幅进退 + 走路动画，
                // 真战斗单位有追击/并道/后退 AI，旧版前压一次就站桩不动。这里纯视觉，不碰数值。
                yield return CoSkirmish();

                // 我方挥砍（偶尔暴击：仅演出放大 isCritAmp，不碰任何数值真源）
                yield return new WaitForSeconds(AllyAttackGap);
                bool isCrit = Random.value < AllyCritChance;
                // 【2026-12-10 对齐战斗】战斗里各单位攻击节奏不同，旧版同一帧齐刷刷太假。
                // 逐个错峰 AllyStagger 起手，暴击只给第一个（避免满屏暴击刀光）；总节奏仅多 ~0.36s。
                for (int i = 0; i < _allyAnims.Count; i++)
                {
                    if (_allyAnims[i] != null)
                        _allyAnims[i].PlayAttack(isCritAmp: isCrit && i == 0);
                    if (i < _allyAnims.Count - 1) yield return new WaitForSeconds(AllyStagger);
                }

                var victim = target < _monsterAnims.Count ? _monsterAnims[target] : null;
                if (victim == null)
                {
                    DestroyMonster(target);
                    hits = 0;
                    continue;
                }
                // 刀光落受击怪身前、朝右（我方攻击方向）；暴击额外放大
                var allySlashPos = victim.transform.localPosition;
                allySlashPos.x -= 0.3f;
                allySlashPos.z = SlashZ;
                SpawnStageSlash(true, allySlashPos, 1, isCrit ? CritSlashScaleMul : 1f);
                victim.PlayDamaged();
                hits++;

                if (hits >= HitsPerMonster)
                {
                    victim.PlayDeath(-1, isCrit); // -1 朝我方倒；暴击击杀带更远滑行（T5）
                    yield return new WaitForSeconds(DeathAnimSeconds);
                    DestroyMonster(target);
                    target = 0;
                    hits = 0;
                    continue;
                }

                // 怪挥砍（与我方交替）；我方只闪白，不加击退位移、永不 PlayDeath / 永不销毁
                yield return new WaitForSeconds(MonsterAttackGap);
                // 怪同样逐个错峰出手，我方受击闪白也随之错开，不再整排同步抽搐。
                for (int i = 0; i < _monsterAnims.Count; i++)
                {
                    if (_monsterAnims[i] != null && !_monsterAnims[i].IsDead)
                    {
                        _monsterAnims[i].PlayAttack();
                        if (_allyAnims.Count > 0)
                        {
                            int victimAlly = i % _allyAnims.Count;
                            if (_allyAnims[victimAlly] != null) _allyAnims[victimAlly].PlayDamaged(); // 自带闪白，无物理后退
                        }
                    }
                    if (i < _monsterAnims.Count - 1) yield return new WaitForSeconds(MonsterStagger);
                }

                // 敌方刀光落我方最前排（x 最大）位置、朝左(-1)
                Vector3 enemySlashPos = new Vector3(AllyX[0], GroundY + AllyLane[0], SlashZ);
                for (int i = 0; i < _allyAnims.Count; i++)
                    if (_allyAnims[i] != null && _allyAnims[i].transform.localPosition.x > enemySlashPos.x)
                        enemySlashPos = _allyAnims[i].transform.localPosition;
                enemySlashPos.x -= 0.3f;
                enemySlashPos.z = SlashZ;
                SpawnStageSlash(false, enemySlashPos, -1);
            }

            // 一波打完：回到循环顶部，由空波分支等 WaveGapSeconds 后重建下一波（不重复等待）
        }
    }

    /// <summary>
    /// 对齐战斗走位观感：一轮攻防里双方各前压/回退一小步并播走路动画，避免整场站桩。
    /// 纯视觉：只改 localPosition.x 与 SetMove，不读写任何数值真源；位移量小且回落，不累积漂移。
    /// </summary>
    IEnumerator CoSkirmish()
    {
        // 我方前压、怪小幅迎击（量级 0.28，远小于到位间距，不会穿模）
        int a = _allyAnims.Count, n = _monsterAnims.Count;
        var allyX0 = new float[a];
        for (int i = 0; i < a; i++)
        {
            var u = _allyAnims[i];
            allyX0[i] = u != null ? u.transform.localPosition.x : 0f;
            if (u != null) u.SetMove(true, 1);
        }
        var monX0 = new float[n];
        for (int i = 0; i < n; i++)
        {
            var m = _monsterAnims[i];
            monX0[i] = m != null ? m.transform.localPosition.x : 0f;
            if (m != null) m.SetMove(true, -1);
        }
        float t = 0f;
        while (t < SkirmishSeconds)
        {
            t += Time.deltaTime;
            float k = Mathf.Clamp01(t / SkirmishSeconds);
            // 前压到半程再回落：sin 半波，起止都在 0，位移不累积
            float push = Mathf.Sin(k * Mathf.PI) * SkirmishStep;
            for (int i = 0; i < a; i++)
            {
                var u = _allyAnims[i];
                if (u == null) continue;
                var pos = u.transform.localPosition;
                pos.x = allyX0[i] + push;
                u.transform.localPosition = pos;
            }
            for (int i = 0; i < n; i++)
            {
                var m = _monsterAnims[i];
                if (m == null) continue;
                var pos = m.transform.localPosition;
                pos.x = monX0[i] - push;
                m.transform.localPosition = pos;
            }
            yield return null;
        }
        // 精确回位，杜绝浮点漂移；切回站立动画
        for (int i = 0; i < a; i++)
        {
            var u = _allyAnims[i];
            if (u == null) continue;
            var pos = u.transform.localPosition; pos.x = allyX0[i]; u.transform.localPosition = pos;
            u.SetMove(false, 1);
        }
        for (int i = 0; i < n; i++)
        {
            var m = _monsterAnims[i];
            if (m == null) continue;
            var pos = m.transform.localPosition; pos.x = monX0[i]; m.transform.localPosition = pos;
            m.SetMove(false, -1);
        }
    }

    IEnumerator CoApproach()
    {
        int n = _monsterAnims.Count;
        var fromX = new float[n];
        for (int i = 0; i < n; i++)
        {
            var m = _monsterAnims[i];
            fromX[i] = m != null ? m.transform.localPosition.x : 0f;
            if (m != null) m.SetMove(true, -1);
        }
        // T1：我方除起跑动画外，也记录起始 x 做一小段物理前压（到位后停）
        int a = _allyAnims.Count;
        var allyFromX = new float[a];
        for (int i = 0; i < a; i++)
        {
            var ally = _allyAnims[i];
            allyFromX[i] = ally != null ? ally.transform.localPosition.x : 0f;
            if (ally != null) ally.SetMove(true, 1);
        }

        float t = 0f;
        while (t < MonsterApproachSeconds)
        {
            t += Time.deltaTime;
            float k = Mathf.Clamp01(t / MonsterApproachSeconds);
            for (int i = 0; i < n; i++)
            {
                var m = _monsterAnims[i];
                if (m == null) continue;
                var p = m.transform.localPosition;
                p.x = Mathf.Lerp(fromX[i], MonsterApproachX + i * MonsterApproachStep, k);
                m.transform.localPosition = p;
            }
            // 我方前压：所有单位同帧推进；不死亡、不销毁、无血条飘字，受击也不会后退
            for (int i = 0; i < a; i++)
            {
                var ally = _allyAnims[i];
                if (ally == null) continue;
                var p = ally.transform.localPosition;
                p.x = Mathf.Lerp(allyFromX[i], allyFromX[i] + AllyApproachDelta, k);
                ally.transform.localPosition = p;
            }
            yield return null;
        }

        for (int i = 0; i < _monsterAnims.Count; i++)
            if (_monsterAnims[i] != null) _monsterAnims[i].SetMove(false, -1);
        for (int i = 0; i < _allyAnims.Count; i++)
            if (_allyAnims[i] != null) _allyAnims[i].SetMove(false, 1);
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
