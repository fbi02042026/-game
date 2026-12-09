using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 挂机页真单位站桩演出（2026-12-09 主人「挂机战斗要像真战斗一样，玩家和队列佣兵跟战斗用的一样，
/// 只是不用走，一直等怪来打」）。
///
/// 设计（照 TownHeroCostumePreview 的离屏 RT 范式）：
/// · 独立正交相机渲染到 RenderTexture，挂机页一张 RawImage 显示；
///   相机 depth=-80、位置隔离到 (4800,4800)、cullingMask 只含 IdleStage 层，
///   与大厅主相机/战斗相机完全隔离 —— 不引入第二可见相机，杜绝双相机黑屏。
/// · 玩家 / 队列1 的 3 个佣兵：实例化真战斗同款 unit prefab，禁用战斗逻辑组件
///   （Hero/Mercenary/UnitBase 等），只留 SPUM 渲染站姿；位置固定，不前压、不走动。
/// · 怪物：实例化真 Monster prefab，禁逻辑，走 AdventureUI.LoadMonsterSprite 换图站右侧；
///   击杀由 IdleBattleSimulator.tick 驱动，本类只按 TotalKills 刷新怪物外观，不跑 BattleManager 波次。
/// · 数值与伤害完全不进本类 —— 主人拍板「只是等怪来打」是演出，真实产出仍走挂机 tick。
///
/// 单一职责：只做挂机页的真单位视觉舞台；不碰战斗系统、不碰挂机数值。
/// </summary>
public class IdleBattleStage : MonoBehaviour
{
    const int RtW = 720;
    const int RtH = 300;

    const string HeroPrefab = "Units/wanjia";
    const string MonsterPrefab = "Prefabs/Monster/Monster";
    const float IsolateX = 4800f;
    const float IsolateY = 4800f;

    readonly List<GameObject> _spawned = new List<GameObject>();

    Camera _cam;
    RenderTexture _rt;
    RawImage _view;
    Transform _stageRoot;
    bool _built;

    /// <summary>由 IdleDriver 在创建 RawImage 后显式调用：绑定显示目标并一次性构建舞台。</summary>
    public void EnsureStage(RawImage view)
    {
        _view = view;
        BuildIfNeeded();
        if (_cam != null) _cam.enabled = true;
    }

    void OnEnable()
    {
        // 【2026-12-09 修「没看到玩家佣兵和敌人」】PreloadOnce 末尾 SetActive(false) 会走 OnDisable 关相机，
        // 之后 ShowPage 再 SetActive(true) 必须有 OnEnable 把相机开回来，否则 RT 一直是空的、舞台看不见。
        if (_cam != null) _cam.enabled = true;
    }

    void OnDisable()
    {
        if (_cam != null) _cam.enabled = false;
    }

    void OnDestroy()
    {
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

        var camGo = new GameObject("IdleStageCam");
        camGo.transform.SetParent(transform, false);
        camGo.transform.position = new Vector3(IsolateX, IsolateY, -10f);
        _cam = camGo.AddComponent<Camera>();
        _cam.orthographic = true;
        _cam.orthographicSize = 1.6f;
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
        var rootGo = new GameObject("IdleStageUnits");
        rootGo.transform.SetParent(transform, false);
        rootGo.transform.position = new Vector3(IsolateX, IsolateY, 0f);
        _stageRoot = rootGo.transform;

        SpawnPlayer();
        SpawnSquad();
        SpawnMonsters();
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
        go.transform.localPosition = new Vector3(-2.4f, 0f, 0f);
        go.transform.localRotation = Quaternion.identity;
        go.transform.localScale = Vector3.one;
        DisableUnitLogic(go);
        _spawned.Add(go);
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
            go.transform.localPosition = new Vector3(-1.2f + shown * 1.1f, 0f, 0f);
            go.transform.localRotation = Quaternion.identity;
            go.transform.localScale = Vector3.one;
            DisableUnitLogic(go);
            _spawned.Add(go);
            shown++;
        }
    }

    /// <summary>怪物：真 Monster prefab 站右侧，走 IdleMonsterView 同款怪池与换图出口。</summary>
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
        var pool = cfg.GetWaveMonsterPool(chapter, layer);
        if (pool == null) return;

        int shown = 0;
        for (int i = 0; i < pool.Count && shown < 3; i++)
        {
            var m = pool[i];
            if (m == null || m.isBoss || m.spriteIndex >= GameConfig.BOSS_SPRITE_START) continue;
            var go = Instantiate(monsterPrefab, _stageRoot);
            go.name = "IdleStageMonster_" + m.id;
            go.transform.localPosition = new Vector3(1.2f + shown * 1.1f, 0f, 0f);
            go.transform.localRotation = Quaternion.identity;
            go.transform.localScale = Vector3.one;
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
            _spawned.Add(go);
            shown++;
        }
    }

    /// <summary>禁用战斗逻辑组件，只保留 SpriteRenderer/SPUM 的站姿渲染（照 TownHeroCostumePreview）。</summary>
    static void DisableUnitLogic(GameObject go)
    {
        foreach (var ub in go.GetComponentsInChildren<UnitBase>(true)) ub.enabled = false;
        foreach (var rb in go.GetComponentsInChildren<Rigidbody2D>(true))
        {
            rb.simulated = false;
            rb.velocity = Vector2.zero;
        }
    }
}
