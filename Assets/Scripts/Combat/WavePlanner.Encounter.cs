using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 【2026-12-02 · B5】主线遭遇战 1–2 波铺波（方案 §2.4）。
/// <para>由 <see cref="WavePlanner.Plan.BuildCombatWaves"/> 在 formalMain 判定后早退调用；
/// 判据与数值全在 <see cref="EncounterWavePlan"/>。旧铺波链路一字未删，判据不命中就照旧走。</para>
/// <para>第 1 波 3 杂兵（isRoundEnd=true → 第 2 波播「下一波来袭」）；
/// 第 2 波 1–2 只强力怪（精英体型占位，B6 三型字段落地后替换）。单场 2 波约 30 秒。</para>
/// </summary>
public sealed partial class WavePlanner
{
    /// <summary>
    /// 铺出 1–2 波遭遇战。返回 true = 已铺、调用方早退；false = 不该接管（调用方照旧铺波）。
    /// 不 clear _waves —— 清场真源在 BattleManager.LoadStage:110，此处只 Add，与既有铺波同口径。
    /// </summary>
    internal bool BuildEncounterWaves(int stageIdx, bool elite, float startX, List<Transform> usable)
    {
        if (!EncounterWavePlan.ShouldUse(CurrentChapter, stageIdx, elite))
            return false;

        int powerCount = Mathf.Clamp(EncounterWavePlan.PowerCount(CurrentChapter),
            EncounterWavePlan.PowerMin, EncounterWavePlan.PowerMax);

        // 第 1 波：3 只杂兵热身蓄能；标记回合末 → 第 2 波出场走「下一波来袭」播报（isRoundEnd 唯一消费点）
        AddEncounterWave(0, EncounterWavePlan.WarmupMonsters, eliteBonus: 0, isRoundEnd: true, startX, usable);
        // 第 2 波：1–2 只强力怪检验战力；精英体型占位（eliteBonus 占波尾名额，走既有 ELITE_SCALE + 词缀槽）
        AddEncounterWave(1, powerCount, eliteBonus: powerCount, isRoundEnd: false, startX, usable);

        _totalWaves = _waves.Count;
        _stageModeName = "遭遇战";
        _stageModeTelegraph = "";
        GamePerf.Log($"[EncounterWave] ch{CurrentChapter} 遭遇战 2 波：杂兵 {EncounterWavePlan.WarmupMonsters} → 强力怪 {powerCount}（约 30s）");
        return true;
    }

    /// <summary>铺一波：刷怪点/触发 X 与既有正式关铺波同一口径（虚拟 X 兜底，波数与刷怪点数解耦）。</summary>
    void AddEncounterWave(int waveIndex, int monsterCount, int eliteBonus, bool isRoundEnd, float startX, List<Transform> usable)
    {
        Transform anchor = usable != null && usable.Count > 0
            ? usable[Mathf.Min(waveIndex, usable.Count - 1)]
            : null;
        float triggerX = anchor != null
            ? anchor.position.x
            : startX + 3.5f + waveIndex * GameConfig.VIRTUAL_WAVE_SPACING;

        var wave = new WaveData
        {
            triggerX = triggerX,
            spawnAnchor = anchor,
            monsterCount = monsterCount,
            isBossWave = false,
            isRoundEnd = isRoundEnd,
            eliteBonus = eliteBonus,
            compositionStyle = RollWaveComposition(),
            spawned = false,
            aliveCount = 0
        };
        _waves.Add(wave);

        string an = anchor != null ? anchor.name : "virtual";
        GamePerf.Log($"[EncounterWave]   第{waveIndex + 1}波 anchor={an} count={monsterCount} elite={eliteBonus} roundEnd={isRoundEnd}");
    }
}
