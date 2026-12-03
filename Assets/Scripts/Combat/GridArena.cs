using UnityEngine;

/// <summary>
/// 格子地图精英格「俯视竞技场」轴适配唯一真源（2026-12-03）。
///
/// <para>主人拍板：镜头/UI/背景一律不动（"原来镜头什么样现在就是什么样"），战斗规则也不改。
/// 唯一可行做法 = 把横版一维逻辑的"前进轴"从世界 X 映射到世界 Y（屏幕纵向）、
/// "车道轴"从世界 Y 映射到世界 X（屏幕横向）。于是 Boss（逻辑最大 X）自然出现在屏幕上方、
/// 玩家队伍在下方，开战后沿世界 Y 向上推进；数值/AI/波次/结算一行不改。</para>
///
/// <para>横版模式（Active=false）所有方法恒等返回，存量行为一字不变。
/// 开关由 <see cref="TopDownArenaPresenter"/> 进本置 true、还原置 false。</para>
/// </summary>
public static class GridArena
{
    /// <summary>精英竞技场模式开关。</summary>
    public static bool Active;

    /// <summary>
    /// Boss 两种形式（主人拍板）：true=施法型（很少移动，站桩以技能为主，够不着目标也不追）；
    /// false=游走型（来回冲锋：冲过玩家线再冲回 Boss 线，撞人按普攻管线结算）。进本时由 presenter 随机定，退出清 false。
    /// </summary>
    public static bool BossCasterMode;

    /// <summary>场上人物缩放（主人 12-03：比例不协调可以放大人物；0.8→1.0 恢复原尺寸，仍≈7-8 个人物宽）。</summary>
    public const float UnitScaleMul = 1.0f;

    /// <summary>Boss 额外放大档（在自身 2.6 表值基础上再乘）：≈人物 3 倍（主人：Boss 要比人物大得多）。</summary>
    public const float BossScaleMul = 1.15f;

    // —— 游走型 Boss 来回冲锋参数（主人拍板两种 Boss 形式之二）——
    /// <summary>冲锋速度（人物移速≈0.77-1.15，冲锋约 5 倍，一眼看出是冲）。</summary>
    public const float BossChargeSpeed = 5.5f;
    /// <summary>冲完歇脚到下一趟起冲的间隔（留给玩家输出窗口）。</summary>
    public const float BossChargeInterval = 3.0f;
    /// <summary>单趟冲锋超时兜底（防卡在目标点外）。</summary>
    public const float BossChargeMaxTime = 2.6f;
    /// <summary>冲锋撞人判定半径（Boss 本体≈3 个人宽）。</summary>
    public const float BossChargeHitRadius = 1.8f;

    /// <summary>车道轴原点：场地中心世界 X（进本时由 presenter 设为镜头 X，队伍围绕镜头中线散布）。</summary>
    public static float CenterX;

    // —— 前进轴世界范围（进本时由 presenter 设，游走型冲锋目标点取用；Restore 清零）——
    /// <summary>前进轴下界：玩家出生线（世界 Y）。</summary>
    public static float MinForward;
    /// <summary>前进轴上界：Boss 线（世界 Y）。</summary>
    public static float MaxForward;
    /// <summary>车道半宽（世界 X），冲锋横向随机走廊取用。</summary>
    public static float LaneHalf;

    /// <summary>
    /// 前进速度写入：横版前进速度走 velocity.x；精英走 velocity.y（lane 归位由 ApplyLaneY 清另一轴）。
    /// 所有「rb.velocity = new Vector2(前进速度, rb.velocity.y)」一律改经此出口。
    /// </summary>
    public static Vector2 Vel(float forwardSpeed, Vector2 current) => Active
        ? new Vector2(current.x, forwardSpeed)
        : new Vector2(forwardSpeed, current.y);

    /// <summary>
    /// 出生/摆位：逻辑(前进值, 车道偏移, z) → 世界位置。
    /// 横版 = (forwardX, GROUND_Y + lane)；精英 = (CenterX + lane, forwardX)。
    /// </summary>
    public static Vector3 Place(float forwardX, float lane, float z) => Active
        ? new Vector3(CenterX + lane, forwardX, z)
        : new Vector3(forwardX, UnitBase.GROUND_Y + lane, z);

    /// <summary>击退/顶推等"沿前进轴"的位移方向向量：横版沿世界 X，精英沿世界 Y。</summary>
    public static Vector3 ForwardVec(float amount) => Active
        ? new Vector3(0f, amount, 0f)
        : new Vector3(amount, 0f, 0f);

    /// <summary>rb.position 的击退位移同步：把 <paramref name="moved"/> 的前进分量搬进刚体。</summary>
    public static Vector2 SyncRbForward(Vector2 rbPos, Vector3 movedPos) => Active
        ? new Vector2(rbPos.x, movedPos.y)
        : new Vector2(movedPos.x, rbPos.y);
}
