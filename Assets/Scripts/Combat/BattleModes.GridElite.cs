using UnityEngine;

/// <summary>
/// 格子地图精英格战斗模式（2026-12-03）。
/// 只定义「身份」：掉落、抽奖、结算全继承主线默认，保证战斗规则与横版逐字一致。
/// 俯视表现由 TopDownArenaPresenter 在战斗场景里独立接管，本类不碰表现、不碰预制体。
/// 【2026-12-03 主人拍板「可以再用一个表来单独给这类战斗 怪物先用该章的精英BOSS」】
/// BuildChapter 重写为单场精英 Boss 关（怪物走 arena_elite_boss 表），
/// 修掉审计发现的「精英格战斗没有 Boss（继承基类建的是该章第 1 关普通怪波）」真问题。
/// </summary>
public sealed class GridEliteArenaBattleMode : BattleMode
{
    public override BattleModeId Id => BattleModeId.GridEliteArena;
    public override string DisplayName => "精英讨伐";

    public override void BuildChapter(ChapterManager cm, int chapter)
    {
        if (cm == null)
        {
            Debug.LogError("[BattleMode] 精英讨伐 BuildChapter 失败：ChapterManager 为空");
            return;
        }
        // 场景/怪池章 = 格子地图所在章（入参章号即 GridMapBattleSession 传入的 _chapterId），
        // arena_elite_boss 表按该章取 Boss。
        cm.StartGridEliteArena(chapter);
    }
}
