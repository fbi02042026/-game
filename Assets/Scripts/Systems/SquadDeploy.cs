using UnityEngine;

/// <summary>
/// 新版战斗 · 战前上阵名单（2026-12-02 新增模块，第一批 B1）。
/// <para>职责只有一件事：进本时把「佣兵队列」（<see cref="SaveData.mercDrawPool"/>）里排好的佣兵
/// 一次性写进 <see cref="RunLoadout"/> 的局内账本，让战斗直接以「队列 3 人」开打，
/// 不再靠战斗内抽佣兵入队（新设计：队列 = 上阵名单）。</para>
/// <para>🔴 总开关 <see cref="Enabled"/>：置 false 即回到旧行为（进本 0 人、佣兵全靠抽）。
/// 本模块只写账本、不参与任何战斗计算；回退 = 删本文件 + 删 RunDraftDirector.OnRunStart 里那一行调用。</para>
/// <para>不做的事：不选队 / 不判定羁绊 / 不碰技能 / 不碰存档字段。引导局、竞技场、羁绊本各有指定入队脚本，不读队列。</para>
/// </summary>
public static class SquadDeploy
{
    /// <summary>新旧路径总开关（整体回退用，别改成运行时可变）。</summary>
    public const bool Enabled = true;

    /// <summary>
    /// 【2026-12-13 主人拍板】每日上阵人数上限：D1 只上 1 个 → D2 上 2 个 → D3 起 3 个。
    /// <para>主人原话「d1 可以先上 1 个 然后慢慢获得 3 个后」——队列照旧排 3 人，
    /// 但进本按登录天数只取队列前 N 个。</para>
    /// <para>物理上限仍是 <see cref="RunLoadout.MaxRunMercs"/>（战斗 UI 只有 3 张佣兵卡）。</para>
    /// </summary>
    static int MaxDeployMercsToday()
    {
        int days = DailyLoginSystem.LoginDays;
        if (days <= 1) return 1;
        if (days == 2) return 2;
        return RunLoadout.MaxRunMercs;
    }

    /// <summary>
    /// 把队列里的佣兵按队列顺序写成本局上阵名单（上限 <see cref="RunLoadout.MaxRunMercs"/>）。
    /// 返回本次真正写进账本的人数。
    /// </summary>
    /// <param name="resumed">true = 裂隙记录点续局，队伍已在快照里，不覆盖。</param>
    public static int SeedRunFromQueue(bool resumed)
    {
        if (!Enabled) return 0;
        if (resumed) return 0;
        if (RunLoadout.Data == null) return 0;
        // 内存模式 = 引导局 / 竞技场（见 RunDraftDirector.OnRunStart）：队伍由脚本指定，不读队列
        if (RunLoadout.MemoryMode) return 0;

        var bm = BattleManager.Instance;
        if (bm == null) return 0;
        if (bm.IsTutorialRun || bm.IsBondDungeon) return 0;

        var data = SaveSystem.Instance?.Data;
        if (data?.mercDrawPool == null || data.mercDrawPool.Count == 0) return 0;

        int deployLimit = MaxDeployMercsToday();
        int before = RunLoadout.Mercs().Count;
        int added = 0;
        for (int i = 0; i < data.mercDrawPool.Count; i++)
        {
            if (RunLoadout.Mercs().Count >= deployLimit) break;
            string hireId = data.mercDrawPool[i];
            if (string.IsNullOrEmpty(hireId)) continue;
            if (RunLoadout.HasMerc(hireId)) continue;
            if (!MercRosterDefs.TryGetByHireId(hireId, out var def))
            {
                // 队列里有花名册查不到的 id：报位置不兜底，跳过并留日志
                Debug.LogWarning("[SquadDeploy] 队列 id 在花名册里查不到，跳过：" + hireId);
                continue;
            }
            var entry = BuildEntry(def, hireId);
            if (entry == null) continue;
            if (!RunLoadout.TryAddMerc(entry))
            {
                Debug.LogWarning("[SquadDeploy] 上阵名单写入失败：" + hireId);
                continue;
            }
            added++;
            // 参战计数沿用旧「抽到入队」的同一出口（否则上阵改动会让参战类成就停止累计）
            AdventureLogAchievements.OnMercBattled(entry.hireId);
        }

        Debug.Log($"[SquadDeploy] 队列上阵：{before} → {RunLoadout.Mercs().Count}/{deployLimit}（今日上限，物理上限 {RunLoadout.MaxRunMercs}），本次写入 {added} 人");
        return added;
    }

    /// <summary>
    /// 队列 id → 局内账本条目。等级/星级一律取存档真源，不在这里造第二套数值。
    /// </summary>
    static RunMercEntry BuildEntry(MercRosterDefs.Def def, string hireId)
    {
        if (string.IsNullOrEmpty(def.AssetId))
        {
            Debug.LogWarning("[SquadDeploy] 花名册缺 AssetId：" + hireId);
            return null;
        }
        int star = MercStarSystem.InRunStarOf(hireId);
        return new RunMercEntry
        {
            hireId = hireId,
            mercId = def.AssetId,
            displayName = string.IsNullOrEmpty(def.Name) ? hireId : def.Name,
            nickname = def.Nickname,
            level = Mathf.Max(1, MercLevelSystem.LevelOf(hireId)),
            star = Mathf.Clamp(star < 1 ? 1 : star, 1, 5),
            trainLevel = Mathf.Max(1, MercGrowSystem.LevelOf(hireId)),
            skillId = def.ActiveSkillId,
            passiveSkillId = def.PassiveSkillId
        };
    }
}
