/// <summary>
/// 挂机独立层数轴（2026-12-09 任务5）：层数只驱动两件事 —— 怪物池取参与「第 N 层」展示。
/// <para>独立轴：不喂主线进度，不碰 ActProgressionDefs / quest 表 / 波表 / 章节解锁。</para>
/// <para>层数 = 总击杀 / 每层击杀数（0 起）；击杀真源 = IdleBattleSimulator.TotalKills，存档字段 SaveData.idleLayer。</para>
/// </summary>
public static class IdleLayerDefs
{
    /// <summary>每层击杀数。【待原型验证】—— 层推进节奏先按 50 落，主人试玩后只改这一个数。</summary>
    public const long KillsPerLayer = 50;

    /// <summary>层数（0 起）：总击杀 ÷ 每层击杀数，向下取整；负数按 0 处理。</summary>
    public static int LayerOf(long totalKills)
    {
        if (totalKills < 0) totalKills = 0;
        return (int)(totalKills / KillsPerLayer);
    }
}
