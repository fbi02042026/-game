using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 挂机驱动器（2026-12-08 建，2026-12-09 适配经验池与真实在线时长）。
/// 挂在 AdventureBattleUI.prefab 根节点上，替代被摘掉的 BattleUI 组件。
/// 职责：每秒驱动 IdleBattleSimulator.Tick()，是唯一 Update 入口。
/// 不碰 BattleManager，不进战斗场景。
/// </summary>
public class IdleDriver : MonoBehaviour
{
    static float _tickAccum;

    // 【2026-12-09 任务2】运行时挂载挂机怪物视图（不改 prefab / 不加场景节点）
    IdleMonsterView _monsterView;
    // 【2026-12-09 任务3】运行时挂载击杀飘字（不改 prefab）
    IdleFloatText _floatText;
    // 【2026-12-09 主人「不要那个概率浮层面板，抽奖按钮接挂机抽奖」】常驻抽奖浮层 IdleDrawUI 已撤，
    // 抽奖改由右下角「抽奖」按钮走 IdleDrawSystem.Draw()（见 IdlePageButtonBinder）。
    // 【2026-12-09 主人「挂机战斗要像真战斗」】真单位站桩舞台（离屏 RT，不碰战斗系统）
    IdleBattleStage _stage;

    void Awake()
    {
        var data = SaveSystem.Instance?.Data;
        if (data != null)
        {
            IdleBattleSimulator.Init(
                data.idleOnlineTime,
                data.idleChestExp,
                data.idleChestProgress,
                data.idleLastTickUtc,
                data.idleChestStage,
                data.idleLayer   // 【2026-12-09 任务5】挂机层数轴恢复基数
            );
        }
        else
        {
            IdleBattleSimulator.Init(0, 0, 0f, 0, 0, 0);
        }

        _monsterView = gameObject.GetComponent<IdleMonsterView>();
        if (_monsterView == null) _monsterView = gameObject.AddComponent<IdleMonsterView>();

        _floatText = gameObject.GetComponent<IdleFloatText>();
        if (_floatText == null) _floatText = gameObject.AddComponent<IdleFloatText>();

        SetupBattleStage();
    }

    /// <summary>
    /// 【2026-12-09 主人「挂机战斗要像真战斗一样，玩家和队列佣兵真跟战斗用的一样」】
    /// 代码生成一张 RawImage 承载真单位舞台的 RenderTexture，插到 map 之后、TopBar/BtnContinue 之前：
    /// map 是 669×957 的不透明地图底图，插在它前面真单位会被整块盖住；
    /// 插在它后面才能盖住地图底图，同时仍在顶栏/按钮/文字之下，不挡点击。舞台单位由 IdleBattleStage 离屏渲染。
    /// </summary>
    void SetupBattleStage()
    {
        var go = new GameObject("IdleStageView", typeof(RectTransform), typeof(RawImage));
        go.transform.SetParent(transform, false);
        // 根层级：0 Background / 1 map / 2 TopBar / ... / 8 BtnContinue。
        // 用 map 的相对位置 +1，不写死 index，避免 prefab 增删节点后错位。
        var mapTf = transform.Find("map");
        int insertAt = mapTf != null ? mapTf.GetSiblingIndex() + 1 : 1;
        go.transform.SetSiblingIndex(insertAt);
        var rt = go.GetComponent<RectTransform>();
        rt.anchorMin = new Vector2(0f, 0.5f);
        rt.anchorMax = new Vector2(1f, 0.5f);
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.anchoredPosition = new Vector2(0f, -210f);
        rt.sizeDelta = new Vector2(0f, 300f);

        var view = go.GetComponent<RawImage>();
        view.raycastTarget = false;
        view.color = Color.white;

        _stage = gameObject.GetComponent<IdleBattleStage>();
        if (_stage == null) _stage = gameObject.AddComponent<IdleBattleStage>();
        _stage.EnsureStage(view);
    }

    void Update()
    {
        _tickAccum += Time.deltaTime;
        if (_tickAccum < IdleConfig.TickInterval) return;
        _tickAccum -= IdleConfig.TickInterval;

        IdleBattleSimulator.Tick();

        // 【2026-12-09 任务2】章节进度变化才刷新怪物图（避免每秒重建 UI）
        if (_monsterView != null) _monsterView.TickRefresh();
    }

    void OnApplicationPause(bool pause)
    {
        if (pause)
            SaveIdleState();
        else
            IdleBattleSimulator.Tick();
    }

    void OnApplicationQuit()
    {
        SaveIdleState();
    }

    void SaveIdleState()
    {
        var data = SaveSystem.Instance?.Data;
        if (data == null) return;
        IdleBattleSimulator.SaveToSave(
            out long onlineTime,
            out int pendingExp,
            out float chestProgress,
            out long lastTick,
            out int chestStage
        );
        data.idleOnlineTime = onlineTime;
        data.idleChestExp = pendingExp;
        data.idleChestProgress = chestProgress;
        data.idleLastTickUtc = lastTick;
        data.idleChestStage = chestStage;
        SaveSystem.Instance.Save();
    }
}
