using System.Collections.Generic;
// 【2026-12-02】职位枚举是 MercRosterDefs 的嵌套类型（项目统一写全名），这里起个别名只为行内可读
using MercJobKind = MercRosterDefs.MercJobKind;

/// <summary>
/// 小队羁绊八套配方（2026-12-02 三套 → 2026-12-06 主人「不要有重复的羁绊领域」扩到八套）。
/// <para>🔴 口径：配方**只认职位组合**（<see cref="MercRosterDefs.MercJobKind"/> 五档），不认稀有度、不认具体佣兵；
/// 同职位在配方里等值，白卡填位和传奇填位给到的加成完全一样。</para>
/// <para>🔴 八套 = 原三套 + 五套新组合，与 <see cref="MercSquadDefs.All"/> 的八支小队一一对应、职位组合互不相同；
/// 被动只用现有 5 个字段配比，主动复用治疗波/三人突进/铁壁阵三招，不新造系统字段。</para>
/// <para>本文件只有数据与匹配，不做任何结算；结算在 <see cref="SquadBondRuntime"/>。
/// 数值全部是常量，改平衡只动这里的字段，不要散到战斗代码里。</para>
/// </summary>
public enum SquadBondId
{
    /// <summary>野队：凑不成配方，纯属性、无羁绊技。不是废队，也不保过。</summary>
    None = 0,
    /// <summary>万金油：Melee + Bow + Magic，前期过渡，能扛能打能奶。</summary>
    AllRounder,
    /// <summary>菜刀：Berserker x2 + Polearm，高攻低防，速杀换生存。</summary>
    Blades,
    /// <summary>防反：Melee x2 + Magic，高防反伤，耗死对面。</summary>
    Bulwark,
    /// <summary>【2026-12-06】野路缠斗：Melee + Berserker + Magic，杂牌军，弱减伤。</summary>
    WildBrawl,
    /// <summary>【2026-12-06】远袭：Bow + Magic x2，打酱油，弱增伤。</summary>
    LongRange,
    /// <summary>【2026-12-06】破阵：Berserker + Bow + Polearm，三叉戟，破甲+伤害。</summary>
    Breach,
    /// <summary>【2026-12-06】重锋：Melee x2 + Berserker，断头台，防御+伤害。</summary>
    HeavyCharge,
    /// <summary>【2026-12-06】双法：Melee + Magic x2，铁蔷薇，减伤+防御。</summary>
    TwinArts
}

/// <summary>一套羁绊配方的定义（只读数据）。</summary>
public sealed class SquadBondDef
{
    public SquadBondId Id;
    /// <summary>队名（≤5 汉字，UI 直接用）。</summary>
    public string Name;
    /// <summary>配方明牌文案（图鉴 / 羁绊页展示用）。</summary>
    public string Recipe;
    /// <summary>被动的短文案（HUD / 提示用）。</summary>
    public string PassiveText;
    /// <summary>主动的短文案（蓄能满释放；第二批 B2b 接线）。</summary>
    public string ActiveText;
    /// <summary>主动技能图标（Resources 路径；复用佣兵技能图标库，语义匹配：治疗波=群体治愈、突进=疾风斩、铁壁阵=圣光庇护）。</summary>
    public string ActiveIcon;
    /// <summary>被动技能图标（Resources 路径；语义匹配：减伤=格挡、攻击破甲=狂怒、反弹防御=坚守）。</summary>
    public string PassiveIcon;

    /// <summary>全队造成的伤害乘区（1 = 无加成）。</summary>
    public float DamageDealtMul = 1f;
    /// <summary>全队受到伤害的乘区（0.92 = 受伤 -8%）。</summary>
    public float IncomingMul = 1f;
    /// <summary>全队防御乘区（1.2 = 防御 +20%）。</summary>
    public float DefenseMul = 1f;
    /// <summary>受击反弹比例（按实际扣血量，0.25 = 反弹 25%）。</summary>
    public float ThornsRatio;
    /// <summary>破甲比例（0.2 = 目标防御按 80% 结算）。</summary>
    public float ArmorPenetration;

    /// <summary>是否成型的配方（野队返回 false）。</summary>
    public bool IsReal => Id != SquadBondId.None;
}

/// <summary>
/// 八套配方表 + 职位匹配。纯静态、零状态，任何地方都能调。
/// </summary>
public static class SquadBondDefs
{
    /// <summary>匹配用的职位数（与 RunLoadout.MaxRunMercs 对齐；多出来的人不参与配方判定）。</summary>
    public const int RecipeSize = 3;

    static readonly SquadBondDef AllRounder = new SquadBondDef
    {
        Id = SquadBondId.AllRounder,
        Name = "万金油队",
        Recipe = "Melee + Bow + Magic",
        PassiveText = "全队受伤 -8%",
        ActiveText = "治疗波：全队回 20% 血",
        ActiveIcon = "UI/Icons/MercSkill/SK015",   // 群体治愈（治疗波）
        PassiveIcon = "UI/Icons/MercSkill/SK006",  // 格挡（受伤 -8%）
        IncomingMul = 0.92f
    };

    static readonly SquadBondDef Blades = new SquadBondDef
    {
        Id = SquadBondId.Blades,
        Name = "菜刀队",
        Recipe = "Berserker x2 + Polearm",
        PassiveText = "全队攻击 +15%、破甲 +20%",
        ActiveText = "三人突进，各打 300% 一次",
        ActiveIcon = "UI/Icons/MercSkill/SK001",   // 疾风斩（突进斩击）
        PassiveIcon = "UI/Icons/MercSkill/SK012",  // 狂怒（攻击提升）
        DamageDealtMul = 1.15f,
        ArmorPenetration = 0.20f
    };

    static readonly SquadBondDef Bulwark = new SquadBondDef
    {
        Id = SquadBondId.Bulwark,
        Name = "防反队",
        Recipe = "Melee x2 + Magic",
        PassiveText = "受击反弹 25%、防御 +20%",
        ActiveText = "铁壁阵：5 秒受伤 -50%、反弹翻倍",
        ActiveIcon = "UI/Icons/MercSkill/SK008",   // 圣光庇护（护盾铁壁）
        PassiveIcon = "UI/Icons/MercSkill/SK007",  // 坚守（防御坚守）
        DefenseMul = 1.20f,
        ThornsRatio = 0.25f
    };

    // —— 【2026-12-06】五套新配方：被动只用现有 5 字段，主动复用现有三招；图标随主动/被动语义复用技能图标库 ——

    static readonly SquadBondDef WildBrawl = new SquadBondDef
    {
        Id = SquadBondId.WildBrawl,
        Name = "野路缠斗",
        Recipe = "Melee + Berserker + Magic",
        PassiveText = "全队受伤 -4%",
        ActiveText = "治疗波：全队回 20% 血",
        ActiveIcon = "UI/Icons/MercSkill/SK015",   // 群体治愈（治疗波）
        PassiveIcon = "UI/Icons/MercSkill/SK006",  // 格挡（受伤 -4%）
        IncomingMul = 0.96f
    };

    static readonly SquadBondDef LongRange = new SquadBondDef
    {
        Id = SquadBondId.LongRange,
        Name = "远袭队",
        Recipe = "Bow + Magic x2",
        PassiveText = "全队攻击 +12%",
        ActiveText = "三人突进，各打 300% 一次",
        ActiveIcon = "UI/Icons/MercSkill/SK001",   // 疾风斩（突进斩击）
        PassiveIcon = "UI/Icons/MercSkill/SK012",  // 狂怒（攻击提升）
        DamageDealtMul = 1.12f
    };

    static readonly SquadBondDef Breach = new SquadBondDef
    {
        Id = SquadBondId.Breach,
        Name = "破阵队",
        Recipe = "Berserker + Bow + Polearm",
        PassiveText = "全队破甲 30%、攻击 +8%",
        ActiveText = "三人突进，各打 300% 一次",
        ActiveIcon = "UI/Icons/MercSkill/SK001",   // 疾风斩（突进斩击）
        PassiveIcon = "UI/Icons/MercSkill/SK002",  // 割裂（破甲撕裂）
        ArmorPenetration = 0.30f,
        DamageDealtMul = 1.08f
    };

    static readonly SquadBondDef HeavyCharge = new SquadBondDef
    {
        Id = SquadBondId.HeavyCharge,
        Name = "重锋队",
        Recipe = "Melee x2 + Berserker",
        PassiveText = "全队防御 +12%、攻击 +10%",
        ActiveText = "铁壁阵：5 秒受伤 -50%、反弹翻倍",
        ActiveIcon = "UI/Icons/MercSkill/SK008",   // 圣光庇护（护盾铁壁）
        PassiveIcon = "UI/Icons/MercSkill/SK007",  // 坚守（防御坚守）
        DefenseMul = 1.12f,
        DamageDealtMul = 1.10f
    };

    static readonly SquadBondDef TwinArts = new SquadBondDef
    {
        Id = SquadBondId.TwinArts,
        Name = "双法队",
        Recipe = "Melee + Magic x2",
        PassiveText = "全队受伤 -12%、防御 +15%",
        ActiveText = "治疗波：全队回 20% 血",
        ActiveIcon = "UI/Icons/MercSkill/SK015",   // 群体治愈（治疗波）
        PassiveIcon = "UI/Icons/MercSkill/SK006",  // 格挡（受伤 -12%）
        IncomingMul = 0.88f,
        DefenseMul = 1.15f
    };

    /// <summary>全部配方（图鉴 / 羁绊页按这个顺序展示）。</summary>
    public static readonly SquadBondDef[] All =
    {
        AllRounder, Blades, Bulwark, WildBrawl, LongRange, Breach, HeavyCharge, TwinArts
    };

    public static SquadBondDef Get(SquadBondId id)
    {
        for (int i = 0; i < All.Length; i++)
            if (All[i].Id == id) return All[i];
        return null;
    }

    /// <summary>
    /// 按职位组合判配方。只取前 <see cref="RecipeSize"/> 个职位；凑不成就返回 <see cref="SquadBondId.None"/>。
    /// </summary>
    public static SquadBondId Resolve(IList<MercJobKind> jobs)
    {
        if (jobs == null || jobs.Count < RecipeSize) return SquadBondId.None;

        int melee = 0, berserker = 0, polearm = 0, bow = 0, magic = 0;
        for (int i = 0; i < RecipeSize; i++)
        {
            switch (jobs[i])
            {
                case MercJobKind.Melee: melee++; break;
                case MercJobKind.Berserker: berserker++; break;
                case MercJobKind.Polearm: polearm++; break;
                case MercJobKind.Bow: bow++; break;
                case MercJobKind.Magic: magic++; break;
            }
        }

        // 【2026-12-06】八套职位组合互斥，精确匹配（3 人、只取前 RecipeSize 个职位）
        if (melee == 1 && bow == 1 && magic == 1) return SquadBondId.AllRounder;
        if (berserker == 2 && polearm == 1) return SquadBondId.Blades;
        if (melee == 2 && magic == 1) return SquadBondId.Bulwark;
        if (melee == 1 && berserker == 1 && magic == 1) return SquadBondId.WildBrawl;
        if (bow == 1 && magic == 2) return SquadBondId.LongRange;
        if (berserker == 1 && bow == 1 && polearm == 1) return SquadBondId.Breach;
        if (melee == 2 && berserker == 1) return SquadBondId.HeavyCharge;
        if (melee == 1 && magic == 2) return SquadBondId.TwinArts;
        return SquadBondId.None;
    }
}
