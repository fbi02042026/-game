using UnityEngine;

/// <summary>
/// 挂机抽奖（2026-12-09 任务4）：局外抽奖币消费 + 装备发放 + 两档保底。
/// <para>扣费唯一出口 = ResourceWallet.TrySpend(SlotCoin)；发装唯一出口 = ItemGrantSystem.GrantEquipInstance。</para>
/// <para>保底计数存 SaveData.idleDrawGoodPity / idleDrawBetterPity，不碰局内 SlotMachineSystem._equipWhiteStreak。</para>
/// <para>品质按当前章封顶，随机词条走现有 RiftEquipGenerator / GenerateFromTemplate + EquipRollCeiling。</para>
/// </summary>
public static class IdleDrawSystem
{
    public struct DrawResult
    {
        public bool success;
        public string message;
        public EquipInstance equip;
        public bool good;
        public bool better;
    }

    /// <summary>单抽价格沿用局内首抽价常量（2026-12-09 任务4，不另造数值）。</summary>
    public static long DrawCost => SlotMachineDefs.BASE_PRICE;

    /// <summary>再抽几次必出「好」（0 表示下一抽就是保底抽）。</summary>
    public static int GoodRemaining
    {
        get
        {
            var d = SaveSystem.Instance?.Data;
            int pity = d == null ? 0 : Mathf.Clamp(d.idleDrawGoodPity, 0, SlotMachineDefs.IDLE_DRAW_GOOD_PITY_MAX - 1);
            return Mathf.Max(0, SlotMachineDefs.IDLE_DRAW_GOOD_PITY_MAX - pity);
        }
    }

    /// <summary>再抽几次必出「更好」。</summary>
    public static int BetterRemaining
    {
        get
        {
            var d = SaveSystem.Instance?.Data;
            int pity = d == null ? 0 : Mathf.Clamp(d.idleDrawBetterPity, 0, SlotMachineDefs.IDLE_DRAW_BETTER_PITY_MAX - 1);
            return Mathf.Max(0, SlotMachineDefs.IDLE_DRAW_BETTER_PITY_MAX - pity);
        }
    }

    /// <summary>「好」判定：第一章稀有及以上、第二章起星图展示星 >= 1（蓝档及以上，主人 12-09 星图口径）。</summary>
    public static bool IsGood(EquipInstance inst, int chapter)
    {
        if (inst == null) return false;
        return chapter <= 1
            ? inst.rarity >= SlotMachineDefs.IDLE_DRAW_GOOD_RARITY_FIRST_CHAPTER
            : SlotMachineDefs.IdleDrawStarOf(inst.rarity) >= SlotMachineDefs.IDLE_DRAW_GOOD_STAR_LATER;
    }

    /// <summary>「更好」判定：第一章稀有且星级 >= 蓝档封顶；第二章起星图展示星 >= 3（橙档，主人 12-09 星图口径）。</summary>
    public static bool IsBetter(EquipInstance inst, int chapter)
    {
        if (inst == null) return false;
        return chapter <= 1
            ? (inst.rarity >= SlotMachineDefs.IDLE_DRAW_GOOD_RARITY_FIRST_CHAPTER
               && inst.star >= SlotMachineDefs.IDLE_STAR_CAP_BLUE)
            : SlotMachineDefs.IdleDrawStarOf(inst.rarity) >= SlotMachineDefs.IDLE_DRAW_BETTER_STAR_LATER;
    }

    /// <summary>抽一次：先生成装备，再扣费发装，最后按结果重置/推进保底。</summary>
    public static DrawResult Draw()
    {
        var result = new DrawResult();
        var saveSys = SaveSystem.Instance;
        var data = saveSys?.Data;
        if (data == null)
        {
            Debug.LogError("[IdleDrawSystem] SaveData 为空，挂机抽奖中止（不兜底）");
            result.message = "存档未就绪，抽奖中止";
            return result;
        }

        int chapter = Mathf.Max(1, MainQuestSystem.CurrentChapter());
        int goodPity = Mathf.Clamp(data.idleDrawGoodPity + 1, 0, SlotMachineDefs.IDLE_DRAW_GOOD_PITY_MAX);
        int betterPity = Mathf.Clamp(data.idleDrawBetterPity + 1, 0, SlotMachineDefs.IDLE_DRAW_BETTER_PITY_MAX);
        bool forcedGood = goodPity >= SlotMachineDefs.IDLE_DRAW_GOOD_PITY_MAX;
        bool forcedBetter = betterPity >= SlotMachineDefs.IDLE_DRAW_BETTER_PITY_MAX;

        // 掷点唯一出口：基础 10% 好（其中 1% 更好）；两档保底到点强制覆盖。
        float roll = Random.value;
        bool better = forcedBetter || (!forcedGood && roll < SlotMachineDefs.IDLE_DRAW_BETTER_CHANCE);
        bool good = forcedGood || better || (!forcedBetter && roll < SlotMachineDefs.IDLE_DRAW_GOOD_CHANCE);

        Rarity target = TargetRarity(chapter, good, better);
        EquipInstance inst = GenerateAtRarity(chapter, target, better);
        if (inst == null)
        {
            result.message = "装备生成失败，本次未扣费";
            return result;
        }

        if (!ResourceWallet.TrySpend(ResourceWallet.ResourceType.SlotCoin, DrawCost, save: true, notify: false))
        {
            result.message = "抽奖币不足（需要 " + DrawCost + "）";
            return result;
        }

        if (!ItemGrantSystem.GrantEquipInstance(inst))
        {
            Debug.LogError("[IdleDrawSystem] 装备入仓库失败：" + (inst.templateId ?? "?"));
            // 发装失败：原路退回抽奖币（仍走 ResourceWallet 唯一发放口），不推进保底
            ResourceWallet.Add(ResourceWallet.ResourceType.SlotCoin, DrawCost, save: true, notify: false);
            result.message = "发装失败，已退回抽奖币";
            return result;
        }

        // 保底流转：抽到「好」清好计数；抽到「更好」两档都清（12-09 任务4）。
        bool realGood = IsGood(inst, chapter);
        bool realBetter = IsBetter(inst, chapter);
        data.idleDrawGoodPity = realBetter ? 0 : (realGood ? 0 : goodPity);
        data.idleDrawBetterPity = realBetter ? 0 : betterPity;
        saveSys.Save();

        result.success = true;
        result.equip = inst;
        result.good = realGood;
        result.better = realBetter;
        result.message = "挂机抽奖获得【" + (inst.equipName ?? "装备") + "】"
                       + (realBetter ? "（更好！）" : realGood ? "（好）" : "");
        return result;
    }

    /// <summary>目标品质：不超当前章封顶；普通抽走表默认档。</summary>
    static Rarity TargetRarity(int chapter, bool good, bool better)
    {
        Rarity cap = chapter <= 1
            ? SlotMachineDefs.IDLE_DRAW_MAX_RARITY_FIRST_CHAPTER
            : SlotMachineDefs.IDLE_DRAW_MAX_RARITY_LATER;
        if (!good) return Rarity.Common;
        Rarity wanted = better
            ? (chapter <= 1 ? SlotMachineDefs.IDLE_DRAW_BETTER_RARITY_FIRST_CHAPTER : Rarity.Legendary)
            : (chapter <= 1 ? SlotMachineDefs.IDLE_DRAW_GOOD_RARITY_FIRST_CHAPTER : Rarity.Rare);   // 12-09 星图口径：好 = 蓝档（项目无紫装，Epic 分支作废）
        return (Rarity)System.Math.Min((int)wanted, (int)cap);
    }

    /// <summary>按目标品质生成装备：走现有掉落链；表没滚到目标档时用同模板重掷（词条重随、EquipRollCeiling 钳）。</summary>
    static EquipInstance GenerateAtRarity(int chapter, Rarity target, bool forceBetterStar = false)
    {
        var cfg = ConfigManager.Instance;
        if (cfg == null)
        {
            Debug.LogError("[IdleDrawSystem] ConfigManager 为空，装备不生成（不兜底）");
            return null;
        }
        var list = cfg.GetRandomEquipInstances(1, 1, 0, StageType.Normal, GameConfig.RIFT_DROP_ATTR_BONUS,
            chapter: chapter, forceAtLeastRare: target >= Rarity.Rare, capToMilestone: true);
        if (list == null || list.Count == 0 || list[0] == null)
        {
            Debug.LogError("[IdleDrawSystem] GetRandomEquipInstances 返回空，装备不生成（不兜底）");
            return null;
        }
        EquipInstance inst = list[0];
        // 【2026-12-09 任务4 概率公示一致】非「好」那 90% 必须真的低于好档，
        // 否则章节表自然滚出蓝/紫会让实际好率高于公示；超档时同模板重掷压回白档。
        // 星图口径（12-09）：好 = 展示星 >= 1（蓝档及以上），故非好档只能是白/绿（展示星 0）。
        if (target == Rarity.Common)
        {
            Rarity normalCap = chapter <= 1
                ? (Rarity)Mathf.Max(1, (int)SlotMachineDefs.IDLE_DRAW_GOOD_RARITY_FIRST_CHAPTER - 1)
                : Rarity.Common;   // 生成器 star = 品质 -1，白 star=0 < 好阈值 1
            if (inst.rarity <= normalCap)
            {
                // 星图口径（12-09）：白/绿一律展示 0 星（生成器 star=品质-1 会给出绿 1 星，这里归零）
                inst.star = SlotMachineDefs.IDLE_STAR_CAP_WHITE_GREEN;
                return inst;
            }
            if (inst.template == null)
            {
                Debug.LogError("[IdleDrawSystem] 非好档降档失败：模板为空，不静默超档");
                return null;
            }
            inst = EquipInstance.GenerateFromTemplate(inst.template, 0, 1, true, normalCap);
            if (inst == null)
            {
                Debug.LogError("[IdleDrawSystem] 非好档降档失败：重掷返回空，不静默超档");
                return null;
            }
            EquipRollCeiling.ClampInstanceBaseAttrs(inst);
            inst.star = SlotMachineDefs.IDLE_STAR_CAP_WHITE_GREEN;
            return inst;
        }
        // 【2026-12-09 星级与属性严格同源（主人拍板）】蓝/橙档：首调结果即使 rarity 达标也一律带
        // bonusStar 重生成；展示星 = 属性星 —— 生成后若随机 star 超出展示星，按比例回缩属性。
        if (inst.template == null)
        {
            Debug.LogError("[IdleDrawSystem] 目标品质 " + target + " 生成失败且模板为空，不静默降档");
            return null;
        }
        // 蓝档：掷 D（IDLE_DRAW_BLUE_STAR_TWO_CHANCE 出 2 星、否则 1 星）作 bonusStar 进生成器，
        // D 本身即展示星；生成器内部 star = Random(0, min(3, 品质)) + bonusStar 后 clamp 到 [0, 品质]
        // （品质=3），实际 star ∈ {1,2,3}，可能滚出 3 星超出展示。
        // 橙档：bonusStar = IDLE_STAR_CAP_ORANGE = 3 → star ∈ {3,4,5}，展示固定 3。
        // 保底强制「更好」时蓝档直接取蓝封顶，跳过掷点；否则 100 抽保底会 70% 掷出 1 星而失真。
        int bonusStar = forceBetterStar && target == Rarity.Rare
            ? SlotMachineDefs.IDLE_STAR_CAP_BLUE
            : target == Rarity.Rare
                ? (Random.value < SlotMachineDefs.IDLE_DRAW_BLUE_STAR_TWO_CHANCE
                    ? SlotMachineDefs.IDLE_STAR_CAP_BLUE
                    : SlotMachineDefs.IDLE_BLUE_STAR_MIN)
                : SlotMachineDefs.IDLE_STAR_CAP_ORANGE;
        inst = EquipInstance.GenerateFromTemplate(inst.template, bonusStar, inst.requireLevel, true, target);
        if (inst == null)
        {
            Debug.LogError("[IdleDrawSystem] 目标品质 " + target + " 同源重生成失败，不静默降档");
            return null;
        }
        // 【2026-12-09 严格同源】展示星 = 属性星：蓝档展示 D（1 或 2，70/30），橙档展示 3
        // （IDLE_STAR_CAP_ORANGE）；白绿档不走进此分支，维持 0 不动。生成后 star 仍随机，
        // 需按展示星回缩：ratio 把按真实 star 放大的属性拉回展示星档。
        // 被 starMultiplier 放大的属性 = attrBonus 前 baseAttrCount 条：基础属性 + 武器攻击词条
        // （ApplyTableDrivenWeaponAttack 把攻击写进 attrBonus，覆盖基础词条或插到 0 位并计入
        // baseAttrCount，两类都吃星级）；其后追加的随机词条/防具前缀/披风属性不吃星级，不回缩。
        int displayStar = target == Rarity.Rare ? bonusStar : SlotMachineDefs.IDLE_STAR_CAP_ORANGE;
        if (inst.star != displayStar)
        {
            float ratio = (1f + displayStar * 0.1f) / (1f + inst.star * 0.1f);
            int n = Mathf.Min(inst.baseAttrCount, inst.attrBonus.Count);
            for (int i = 0; i < n; i++)
            {
                var b = inst.attrBonus[i];
                if (b != null) b.value *= ratio;
            }
            inst.star = displayStar;
        }
        EquipRollCeiling.ClampInstanceBaseAttrs(inst);
        return inst;
    }
}
