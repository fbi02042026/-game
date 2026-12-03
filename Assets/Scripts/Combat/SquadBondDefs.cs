using System.Collections.Generic;
// 【2026-12-02】职位枚举是 MercRosterDefs 的嵌套类型（项目统一写全名），这里起个别名只为行内可读
using MercJobKind = MercRosterDefs.MercJobKind;

/// <summary>
/// 小队羁绊三套配方（2026-12-02，对应方案 §2.3.1）。
/// <para>🔴 口径：配方**只认职位组合**（<see cref="MercRosterDefs.MercJobKind"/> 五档），不认稀有度、不认具体佣兵；
/// 同职位在配方里等值，白卡填位和传奇填位给到的加成完全一样。</para>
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
    Bulwark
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
/// 三套配方表 + 职位匹配。纯静态、零状态，任何地方都能调。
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
        IncomingMul = 0.92f
    };

    static readonly SquadBondDef Blades = new SquadBondDef
    {
        Id = SquadBondId.Blades,
        Name = "菜刀队",
        Recipe = "Berserker x2 + Polearm",
        PassiveText = "全队攻击 +15%、破甲 +20%",
        ActiveText = "三人突进，各打 300% 一次",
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
        DefenseMul = 1.20f,
        ThornsRatio = 0.25f
    };

    /// <summary>全部配方（图鉴 / 羁绊页按这个顺序展示）。</summary>
    public static readonly SquadBondDef[] All = { AllRounder, Blades, Bulwark };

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

        if (melee == 1 && bow == 1 && magic == 1) return SquadBondId.AllRounder;
        if (berserker == 2 && polearm == 1) return SquadBondId.Blades;
        if (melee == 2 && magic == 1) return SquadBondId.Bulwark;
        return SquadBondId.None;
    }
}
