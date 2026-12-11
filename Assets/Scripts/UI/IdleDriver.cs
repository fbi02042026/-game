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

    // 【2026-12-10】4 图标片 IdleMonsterView 已去掉；怪物演出改由 IdleBattleStage 离屏舞台承担。
    // 【2026-12-09 任务3】运行时挂载击杀飘字（不改 prefab）
    IdleFloatText _floatText;
    // 【2026-12-09 主人「不要那个概率浮层面板，抽奖按钮接挂机抽奖」】常驻抽奖浮层 IdleDrawUI 已撤，
    // 抽奖改由右下角「抽奖」按钮走 IdleDrawSystem.Draw()（见 IdlePageButtonBinder）。
    // 【2026-12-09 主人「挂机战斗要像真战斗」】真单位站桩舞台（离屏 RT，不碰战斗系统）
    IdleBattleStage _stage;
    // 【2026-12-11】抽装备掉落演出载体（纯代码 Canvas，不落 prefab）；由抽装备成功分支调 IdleEquipDropShow.Play
    IdleEquipDropShow _dropShow;
    // 【2026-12-11】抽装备替换判定 + 对比弹窗排队载体（纯代码 Canvas，不落 prefab）
    IdleEquipReplaceQueue _replaceQueue;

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

        // 【2026-12-11 打一波抽一次】波时钟开局：清掉上一局残留波序，立刻开第一波。
        IdleWaveClock.ResetAll();
        IdleWaveClock.BeginWave();

        _floatText = gameObject.GetComponent<IdleFloatText>();
        if (_floatText == null) _floatText = gameObject.AddComponent<IdleFloatText>();

        // 【2026-12-11】掉落演出组件挂到挂机页根节点（Awake 建独立 Canvas，不落 prefab）
        _dropShow = gameObject.GetComponent<IdleEquipDropShow>();
        if (_dropShow == null) _dropShow = gameObject.AddComponent<IdleEquipDropShow>();
        _replaceQueue = gameObject.GetComponent<IdleEquipReplaceQueue>();
        if (_replaceQueue == null) _replaceQueue = gameObject.AddComponent<IdleEquipReplaceQueue>();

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
        // 【2026-12-10 主人「别拍成一排，把战斗玩法复制过来」】舞台窗口从 720×300 扁条改为
        // 全屏 stretch，与真战斗一样：离屏相机 orthoSize=5.4 / aspect=0.5625 铺满整块地图，
        // 单位按可行走带分车道散开、怪从右侧压过来，才不会再挤在中间一条线上。
        // RT 背景全透明，只有单位/刀光显示，map 底图透过空处显示（与战斗 Parallax 背景同观感）。
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;

        var view = go.GetComponent<RawImage>();
        view.raycastTarget = false;
        view.color = Color.white;

        _stage = gameObject.GetComponent<IdleBattleStage>();
        if (_stage == null) _stage = gameObject.AddComponent<IdleBattleStage>();
        _stage.EnsureStage(view);
        // 【2026-12-10 诊断】RawImage 屏幕矩形与层级：确认显示窗口在屏幕内、没被 map 盖住。
        Debug.Log("[IdleDriver] IdleStageView rect=" + rt.rect.ToString() +
            " sibling=" + go.transform.GetSiblingIndex() +
            " mapSibling=" + (mapTf != null ? mapTf.GetSiblingIndex() : -1));
    }

    void Update()
    {
        // 【2026-12-11 打一波抽一次】波时钟是「发币 + 舞台表演」的唯一节拍源，必须先推它。
        // 一波走完 → 结算一抽的币 → 立刻续下一波。
        // 增量 2 会把这里换成「等玩家点出战后才 BeginWave」，当前先自动续波保证发币不断流。
        if (IdleWaveClock.Advance(Time.deltaTime))
        {
            IdleBattleSimulator.OnWaveCleared();
            IdleWaveClock.BeginWave();
        }

        _tickAccum += Time.deltaTime;
        if (_tickAccum < IdleConfig.TickInterval) return;
        _tickAccum -= IdleConfig.TickInterval;

        IdleBattleSimulator.Tick();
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
        // 【2026-12-10】概率项待领随挂机保存一起落盘（内部自带 Save）
        IdleChestSystem.SavePending();
    }
}
