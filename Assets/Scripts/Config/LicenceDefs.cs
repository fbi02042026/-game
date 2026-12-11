using UnityEngine;

/// <summary>
/// 冒险执照表（2026-12-11 主人拍板：**执照不再由等级自动给，改为挑战考官考出来**）。
/// <para>7 档 F/E/D/C/B/A/S，每档一场考核。执照与等级彻底解耦：等级只给属性成长，
/// 执照只认考核结果；报名只要求「持有上一档」，不设任何等级门槛
/// （一旦设等级门槛就回到「用等级定等级」的老口径，正是主人要推翻的那套）。</para>
/// <para>本表是**唯一数据真源**：改档位数、改名、换考官、换难度锚，全部只改下面 Exam 数组，
/// 逻辑零改动。档位数量由 Count 自动得出，不写死 7。</para>
/// </summary>
public static class LicenceDefs
{
    /// <summary>考官种类。</summary>
    public const int KindMerc = 0;   // 人形考官：复用佣兵立绘与招式
    public const int KindBoss = 1;   // 怪物考官：复用章节 Boss 单位与技能

    /// <summary>一档执照 + 它的考官。</summary>
    public struct Exam
    {
        public string Id;             // 执照代号 "F".."S"（存档只存下标，此字段仅供日志/图鉴）
        public string Name;           // 名牌短名，越短越好（格子地图名牌很窄）
        public string Full;           // 角色页全称，给足仪式感
        public string Desc;           // 人设一句话 = 通过弹窗第二行
        public string Examiner;       // 考官名
        public int Kind;              // KindMerc / KindBoss
        public string AvatarHireId;   // 人形考官复用哪套佣兵立绘（H001~H024）；Boss 留空
        public int Chapter;           // 难度锚：以第几章的怪/Boss 强度为准（战斗层读它取数值）
        public string Point;          // 考点，给玩家一个「该练什么」的心理提示
    }

    /// <summary>
    /// 7 档真源（顺序即档位高低，下标 0 最低）。
    /// 人形 / 怪物交替出现：F 佣兵 → E 佣兵 → D Boss → C 佣兵 → B Boss → A 佣兵 → S Boss。
    /// 名字已避开现有 24 名佣兵（艾琳＝H019、凯恩近塞恩、莉娜近琳，均已改名），
    /// 也避开现有怪名（裂谷守卫 → 裂谷领主，与「洞穴守卫」区分）。
    /// </summary>
    static readonly Exam[] Table =
    {
        new Exam { Id="F", Name="F级", Full="F 级冒险者", Desc="刚在公会登记，只能接别人不要的委托",
                   Examiner="见习考官 · 霍克", Kind=KindMerc, AvatarHireId="H018", Chapter=1, Point="基础剑术，教学局" },
        new Exam { Id="E", Name="E级", Full="E 级冒险者", Desc="能独立接活，公会开始记得你的名字",
                   Examiner="老兵 · 格罗姆", Kind=KindMerc, AvatarHireId="H002", Chapter=2, Point="会格挡，考别硬顶" },
        new Exam { Id="D", Name="D级", Full="D 级冒险者", Desc="有队伍愿意跟你走",
                   Examiner="荒原巨兽", Kind=KindBoss, AvatarHireId="", Chapter=3, Point="血厚，考输出够不够" },
        new Exam { Id="C", Name="C级", Full="C 级冒险者", Desc="现在是委托挑你，不是你挑委托",
                   Examiner="双刀 · 薇拉", Kind=KindMerc, AvatarHireId="H015", Chapter=4, Point="攻速高，考能不能站住" },
        new Exam { Id="B", Name="B级", Full="B 级冒险者", Desc="周边村子出事，第一个想到的是你",
                   Examiner="裂谷领主", Kind=KindBoss, AvatarHireId="", Chapter=5, Point="范围技，考减伤与站位" },
        new Exam { Id="A", Name="A级", Full="A 级冒险者", Desc="王城发来的委托，指名要你",
                   Examiner="公会首席 · 奥兰", Kind=KindMerc, AvatarHireId="H010", Chapter=7, Point="高闪避＋反击，考配装" },
        new Exam { Id="S", Name="S级", Full="S 级冒险者", Desc="公会评级上限，全大陆不超过十人",
                   Examiner="裂隙之刃 · 无面", Kind=KindBoss, AvatarHireId="", Chapter=8, Point="终局考核，多阶段" },
    };

    /// <summary>档位数（= 考核场数）。改 Table 行数即自动生效。</summary>
    public static int Count => Table.Length;

    /// <summary>取第 idx 档的考官配置（越界钳制，不抛异常）。</summary>
    public static Exam Of(int idx) => Table[Mathf.Clamp(idx, 0, Table.Length - 1)];

    /// <summary>名牌短名，如「F级」。</summary>
    public static string NameOf(int idx) => Of(idx).Name;

    /// <summary>角色页全称，如「F 级冒险者」。</summary>
    public static string FullOf(int idx) => Of(idx).Full;

    /// <summary>该档说明（通过弹窗/图鉴）。</summary>
    public static string DescOf(int idx) => Of(idx).Desc;

    /// <summary>该档考核的完整标题，如「E级考核 · 老兵 · 格罗姆」。</summary>
    public static string ExamTitleOf(int idx)
    {
        var e = Of(idx);
        return $"{e.Name}考核 · {e.Examiner}";
    }

    /// <summary>每档通过奖励（纯成就口径，2026-12-11 主人拍板）：额外波次 + 抽奖币。</summary>
    public const int ExtraWavesPerPass = 2;
    /// <summary>每档通过给 1 抽的币（= 单抽价）。</summary>
    public static int BonusCoinsPerPass => SlotMachineDefs.BASE_PRICE;
}
