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
    static bool _battleWorldReady;

    /// <summary>战斗世界实例（首次进战斗时实例化，常驻不销毁）。</summary>
    static GameObject _battleWorldInstance;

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

    void OnBattleStarted()
    {
        // 【就地起局装配】Town 场景没有 Battle 场景的 AutoGameInitializer.Awake，
        // BattleManager 是战斗绑定单例拒绝 getter 自动 new——起局前先幂等补齐全套系统。
        AutoGameInitializer.EnsureBattleSystemsForInPlace();
        EnsureBattleWorld();
        BindSceneRefs();
        EnsureHero();
        StartBattle();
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
        _battleWorldInstance.name = "AdventureBattleWorld";
        Debug.Log("[AdventureBattleStarter] 战斗世界已实例化");
        _battleWorldReady = true;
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

        // WorldRoot
        Transform worldRoot = _battleWorldInstance.transform.Find("WorldRoot");
        if (worldRoot == null)
        {
            Debug.LogError("[AdventureBattleStarter] 找不到 WorldRoot");
            return;
        }

        // Ground → Monster / SpawnPoint / EndPoint / unit
        Transform ground = worldRoot.Find("Ground");
        if (ground == null)
        {
            Debug.LogError("[AdventureBattleStarter] 找不到 Ground");
            return;
        }

        Transform monster = ground.Find("Monster");
        Transform spawnPoint = ground.Find("SpawnPoint");
        Transform endPoint = ground.Find("EndPoint");
        Transform unit = ground.Find("unit");

        if (spawnPoint == null || endPoint == null || unit == null)
        {
            Debug.LogError("[AdventureBattleStarter] 找不到 SpawnPoint/EndPoint/unit");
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
    public static void ResetForReturn()
    {
        // 战斗世界常驻不销毁；只清标记，下次进战斗重新绑定
        _battleWorldReady = false;
    }
}
