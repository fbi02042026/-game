/// <summary>
/// 【2026-12-02 · B5】主线遭遇战 1–2 波结构的**数值真源**（方案 §2.4）。
/// <para>结构：第 1 波 3 只杂兵热身蓄能（约 10s）→ 第 2 波 1–2 只强力怪检验战力（约 20s），
/// 单场约 30 秒、少而强不走割草。所有数值集中在此，待主人拍板，改一处即可。</para>
/// <para>职责边界：只给判据与数值，**不铺波、不碰 WaveData/场景对象**；铺波在
/// <see cref="WavePlanner.Encounter"/> 里执行。旧铺波链路一字未删，靠 <see cref="Enabled"/> 分叉。</para>
/// </summary>
public static class EncounterWavePlan
{
    /// <summary>总开关。false = 正式关完全回到旧的 3/4/5 波铺法（回退出口）。</summary>
    public const bool Enabled = true;

    /// <summary>第 1 波杂兵数（方案 §2.4「3 只杂兵热身蓄能」）。</summary>
    public const int WarmupMonsters = 3;

    /// <summary>第 2 波强力怪数量下限 / 上限（方案 §2.4「1–2 只强力怪」）。第一版按章取值，见 <see cref="PowerCount"/>。</summary>
    public const int PowerMin = 1;
    public const int PowerMax = 2;

    /// <summary>
    /// 第 2 波强力怪数量：第 1–3 章 1 只（温和、先建「我能推」的体感，方案 §2.4 章节节奏），
    /// 第 4 章起 2 只（开始需要配置）。数值待主人拍板。
    /// </summary>
    public static int PowerCount(int chapter) => chapter <= 3 ? PowerMin : PowerMax;

    /// <summary>
    /// 是否启用新结构。当前口径：**只作用于普通正式关**，且要满足三条排除：
    /// ① 精英关不走（末波精英编成是既有分镜，B5 只改普通关，避免叠加）；
    /// ② 强盗调味关不走（IntruderEventDirector 的关 3/关 7 末波整体替换为强盗三人组）；
    /// ③ 狗营救分镜关不走（PetRescueStoryBeats 关 1-1-3 的三段戏靠多波分镜）。
    /// Boss 波走 SetupBossWave 单独入口，本判据不覆盖。
    /// </summary>
    public static bool ShouldUse(int chapter, int stageIdx, bool elite)
    {
        if (!Enabled) return false;
        if (elite) return false;
        if (IntruderEventDirector.IsBanditFlavorStage(stageIdx)) return false;
        if (PetRescueStoryBeats.IsDogRescueStageSlot()) return false;
        return true;
    }
}
