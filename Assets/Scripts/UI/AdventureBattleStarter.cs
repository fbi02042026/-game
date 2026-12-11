using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// T2: 冒险界面就地起局入口。
/// 监听 AdventureBattleStateDriver.OnBattleStarted →
/// 实例化 AdventureBattleWorld.prefab（WorldRoot 整树 + 主摄像机）→
/// 设 BattleManager 场景引用 → 加载 Hero → StartNewRun。
/// 副本玩法（裂隙/活动/竞技场）仍走 LoadBattleScene 切场景，不经本脚本。
/// </summary>
public class AdventureBattleStarter : MonoBehaviour
{
    bool _battleWorldReady;

    /// <summary>战斗世界实例（首次进战斗时实例化，本页生命周期内常驻）。</summary>
    GameObject _battleWorldInstance;

    void OnEnable()
    {
        var driver = GetComponent<AdventureBattleStateDriver>();
        if (driver != null)
            driver.OnBattleStarted += OnBattleStarted;
        BattleManager.OnInPlaceBattleFinished += OnInPlaceBattleFinished;
    }

    void OnDisable()
    {
        var driver = GetComponent<AdventureBattleStateDriver>();
        if (driver != null)
            driver.OnBattleStarted -= OnBattleStarted;
        BattleManager.OnInPlaceBattleFinished -= OnInPlaceBattleFinished;
    }

    void OnDestroy()
    {
        // 【2026-12-10 生命周期修复】static 标记跨场景残留会导致回城后战斗世界不绑定；
        // 改为实例字段 + 场景卸载时清标记/销毁实例，避免留下孤儿战斗世界。
        BattleManager.IsInPlaceBattle = false;
        _battleWorldReady = false;
        if (_battleWorldInstance != null)
        {
            Destroy(_battleWorldInstance);
            _battleWorldInstance = null;
        }
    }

    void OnBattleStarted()
    {
        // 【就地起局装配】Town 场景没有 Battle 场景的 AutoGameInitializer.Awake，
        // BattleManager 是战斗绑定单例拒绝 getter 自动 new——起局前先幂等补齐全套系统。
        AutoGameInitializer.EnsureBattleSystemsForInPlace();
        EnsureBattleWorld();
        BindSceneRefs();
        EnsureHero();
        StartBattle();
        // 【2026-12-11 配套】BattleUI.DelayedUpdateSlots 在开战前已因系统未装配提前退出，
        // 这里补齐一次全量重绑（与 AutoGameInitializer.cs:200 同口径：Fill/点击/进度条/槽位）。
        BattleUI.Instance?.RebindAfterSystemsReady();
    }

    /// <summary>实例化战斗世界 prefab（WorldRoot + Main Camera），只做一次。</summary>
    void EnsureBattleWorld()
    {
        if (_battleWorldReady) return;

        var prefab = Resources.Load<GameObject>("Prefabs/Battle/AdventureBattleWorld");
        if (prefab == null)
        {
            Debug.LogError("[AdventureBattleStarter] 找不到 AdventureBattleWorld.prefab（Resources/Prefabs/Battle/）");
            return;
        }

        _battleWorldInstance = Instantiate(prefab);
        // 【2026-12-10 修复】AdventureBattleWorld.prefab 是多根 prefab：Instantiate 返回的主根
        // 可能就是 WorldRoot 本人。此前改名成 AdventureBattleWorld，导致场景里再无 WorldRoot：
        // ① BindSceneRefs 找不到；② StageClearRewardDirector 退回全局找到 UI 的 box（无 shadow）。
        // 主根保持 prefab 原名，不改名。
        Debug.Log("[AdventureBattleStarter] 战斗世界已实例化");
        _battleWorldReady = true;
    }

    /// <summary>递归整棵子树按名字找节点（大小写不敏感）；找不到返回 null。</summary>
    static Transform FindDeepIgnoreCase(Transform root, string name)
    {
        if (root == null) return null;
        if (string.Equals(root.name, name, System.StringComparison.OrdinalIgnoreCase)) return root;
        for (int i = 0; i < root.childCount; i++)
        {
            var hit = FindDeepIgnoreCase(root.GetChild(i), name);
            if (hit != null) return hit;
        }
        return null;
    }

    /// <summary>诊断用：拼出节点及其子树名字（限深 4 层、限长防止刷屏）。</summary>
    static string DumpChildren(Transform t, int depth)
    {
        if (t == null || depth > 4) return "";
        string s = t.name;
        if (depth < 4)
            for (int i = 0; i < t.childCount; i++)
            {
                s += (i == 0 ? "/" : ",") + DumpChildren(t.GetChild(i), depth + 1);
                if (s.Length > 400) { s += "..."; break; }
            }
        return s;
    }

    /// <summary>从实例化的 prefab 里找到 WorldRoot 子树，设到 BattleManager。</summary>
    void BindSceneRefs()
    {
        var bm = BattleManager.Instance;
        if (bm == null)
        {
            Debug.LogError("[AdventureBattleStarter] BattleManager 不存在");
            return;
        }

        if (_battleWorldInstance == null) return;

        // 【2026-12-10 修·点开始战斗报「找不到 WorldRoot」】AdventureBattleWorld 是多根 prefab
        //（两个根：Main Camera + WorldRoot），实例化后团结把主根命名为 prefab 名(Clone)，
        // 旧代码只查「直接子 + 场景顶层」，层级对不上就漏 → unitRoot 没绑 → Hero 加载失败 →
        // StartNewRun 报「找不到 Hero」。现改为递归整棵实例树 + 场景根，不假设固定深度。
        Transform inst = _battleWorldInstance.transform;
        Transform worldRoot = FindDeepIgnoreCase(inst, "WorldRoot");
        if (worldRoot == null)
        {
            // 兜底1：多根 prefab 的 WorldRoot 可能是同场景的独立根（非 inst 子树）。
            var roots = inst.gameObject.scene.GetRootGameObjects();
            for (int i = 0; i < roots.Length && worldRoot == null; i++)
                worldRoot = FindDeepIgnoreCase(roots[i].transform, "WorldRoot");
        }
        if (worldRoot == null)
        {
            // 兜底2：初始化一次性代码，GameObject.Find 全场景按名找（不受层级假设限制）。
            var found = GameObject.Find("WorldRoot");
            if (found != null) worldRoot = found.transform;
        }
        if (worldRoot == null)
        {
            // 诊断：把实例子树 + 所有场景根名都打出来，一次运行即可定位（不猜、不静默）。
            string dump = DumpChildren(inst, 0);
            var rts = inst.gameObject.scene.GetRootGameObjects();
            string rootNames = "";
            for (int i = 0; i < rts.Length; i++)
                rootNames += (i > 0 ? ", " : "") + rts[i].name;
            Debug.LogError("[AdventureBattleStarter] 找不到 WorldRoot（实例主根=" + inst.name +
                "）子树=[" + dump + "] 场景根=[" + rootNames + "]");
            return;
        }

        // 【2026-12-10 修】真实层级（实测 prefab）：
        //   WorldRoot → Ground → { SpawnPoint, Monster }
        //   Monster → { unit, EndPoint, MonsterSpawn_* }
        // 旧代码把 unit/EndPoint 当成 Ground 直接子 → 永远 null → 报「找不到…」。
        // 现 spawn/monster 仍按直接子，unit/EndPoint 从 monster 子树递归，不限层级。
        Transform ground = FindDeepIgnoreCase(worldRoot, "Ground");
        if (ground == null)
        {
            Debug.LogError("[AdventureBattleStarter] 找不到 Ground");
            return;
        }

        Transform monster = FindDeepIgnoreCase(ground, "Monster");
        Transform spawnPoint = FindDeepIgnoreCase(ground, "SpawnPoint");
        Transform endPoint = monster != null ? FindDeepIgnoreCase(monster, "EndPoint") : null;
        Transform unit = monster != null ? FindDeepIgnoreCase(monster, "unit") : null;

        if (spawnPoint == null || endPoint == null || unit == null)
        {
            Debug.LogError("[AdventureBattleStarter] 找不到 SpawnPoint/EndPoint/unit" +
                "（ground=" + ground.name + " monster=" + (monster != null ? monster.name : "null") +
                " spawn=" + (spawnPoint != null ? spawnPoint.name : "null") +
                " end=" + (endPoint != null ? endPoint.name : "null") +
                " unit=" + (unit != null ? unit.name : "null") + "）");
            return;
        }

        // 收集 MonsterSpawn_* 节点
        var spawnPoints = new List<Transform>();
        if (monster != null)
        {
            for (int i = 0; i < monster.childCount; i++)
            {
                var child = monster.GetChild(i);
                if (child.name.StartsWith("MonsterSpawn"))
                    spawnPoints.Add(child);
            }
        }

        bm.spawnPoint = spawnPoint;
        bm.endPoint = endPoint;
        bm.monsterSpawnPoints = spawnPoints.ToArray();
        bm.unitRoot = unit;

        Debug.Log($"[AdventureBattleStarter] 场景引用已绑定 spawn={spawnPoint.name} end={endPoint.name} unit={unit.name} spawnPoints={spawnPoints.Count}");
    }

    /// <summary>加载 Hero（从 Resources），挂到 unit 下。</summary>
    void EnsureHero()
    {
        var bm = BattleManager.Instance;
        if (bm == null) return;

        // Hero 已存在则复用
        if (bm.hero != null) return;
        if (Hero.Instance != null)
        {
            bm.hero = Hero.Instance;
            return;
        }

        var heroPrefab = Resources.Load<GameObject>("Units/wanjia");
        if (heroPrefab == null)
        {
            Debug.LogError("[AdventureBattleStarter] wanjia.prefab 未找到（Resources/Units/）");
            return;
        }

        var unit = bm.unitRoot;
        if (unit == null) return;

        var heroGo = Instantiate(heroPrefab, unit, false);
        heroGo.name = "Hero";
        heroGo.tag = "Player";

        // 重置位置和缩放
        heroGo.transform.localPosition = Vector3.zero;
        heroGo.transform.localRotation = Quaternion.identity;
        heroGo.transform.localScale = Vector3.one * GameConfig.UNIT_SCALE;

        // 处理 SPUM 预制体根节点的 RectTransform
        var rootRT = heroGo.GetComponent<RectTransform>();
        if (rootRT != null)
        {
            rootRT.anchorMin = new Vector2(0.5f, 0.5f);
            rootRT.anchorMax = new Vector2(0.5f, 0.5f);
            rootRT.pivot = new Vector2(0.5f, 0.5f);
            rootRT.sizeDelta = new Vector2(100, 100);
        }

        // 添加 Hero 组件
        var hero = heroGo.AddComponent<Hero>();
        bm.hero = hero;

        Debug.Log("[AdventureBattleStarter] Hero 已加载");
    }

    /// <summary>调 BattleManager.StartNewRun() 跑真实关卡。</summary>
    void StartBattle()
    {
        var bm = BattleManager.Instance;
        if (bm == null) return;

        // 【T3】标记就地战斗：SettleNormalStageClear 据此走就地结算（不切场景）
        BattleManager.IsInPlaceBattle = true;

        Debug.Log("[AdventureBattleStarter] ===== StartNewRun 开始 =====");
        bm.StartNewRun();
    }

    /// <summary>
    /// 【T3】就地战斗结算完成回调：降回挂机态 + 重置战斗世界标记（下次进战斗重新绑定）。
    /// </summary>
    void OnInPlaceBattleFinished()
    {
        var driver = GetComponent<AdventureBattleStateDriver>();
        if (driver != null)
            driver.ReturnIdle();
        ResetForReturn();
        Debug.Log("[AdventureBattleStarter] 就地战斗结束，已降回挂机态");
    }

    /// <summary>战斗结束后清理（返回挂机态时调用）。</summary>
    public void ResetForReturn()
    {
        // 战斗世界常驻不销毁；只清标记，下次进战斗重新绑定
        _battleWorldReady = false;
    }
}
