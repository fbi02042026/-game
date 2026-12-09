using UnityEngine;

/// <summary>
/// 挂机驱动器（2026-12-08 建，2026-12-09 适配经验池与真实在线时长）。
/// 挂在 AdventureBattleUI.prefab 根节点上，替代被摘掉的 BattleUI 组件。
/// 职责：每秒驱动 IdleBattleSimulator.Tick()，是唯一 Update 入口。
/// 不碰 BattleManager，不进战斗场景。
/// </summary>
public class IdleDriver : MonoBehaviour
{
    static float _tickAccum;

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
                data.idleChestStage
            );
        }
        else
        {
            IdleBattleSimulator.Init(0, 0, 0f, 0, 0);
        }
    }

    void Update()
    {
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
        SaveSystem.Instance.Save();
    }
}
