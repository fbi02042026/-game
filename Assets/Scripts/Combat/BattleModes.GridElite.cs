/// <summary>
/// 格子地图精英格战斗模式（2026-12-03）。
/// 只定义「身份」：掉落、抽奖、结算全继承主线默认，保证战斗规则与横版逐字一致。
/// 俯视表现由 TopDownArenaPresenter 在战斗场景里独立接管，本类不碰表现、不碰预制体。
/// </summary>
public sealed class GridEliteArenaBattleMode : BattleMode
{
    public override BattleModeId Id => BattleModeId.GridEliteArena;
    public override string DisplayName => "精英讨伐";
}
