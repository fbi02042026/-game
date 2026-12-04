using UnityEngine;

/// <summary>
/// 一波刷怪参数。正式关由 <see cref="WavePlanner"/> 按表铺波；
/// 引导步进也走同一结构（锚点 / 左右进场 / stagger），不再另开刷怪轨。
/// </summary>
[System.Serializable]
public class WaveData
{
    public float triggerX;           // 无刷怪点时的兜底触发 X
    public Transform spawnAnchor;    // 场景 MonsterSpawn_*（世界坐标，不跟 Ground 逻辑）
    public int monsterCount;
    public bool isBossWave;
    public bool spawned;
    public int aliveCount;
    // ===== T2 敌对乱入（按剧情节点打标；不增波数、不改 monsterCount）=====
    /// <summary>本波替换为敌对乱入机器人的槽位数（0 = 无）；命中槽位 i &lt; 本值时改走机器人生成。</summary>
    public int intruderSlotCount;
    /// <summary>本波触发的乱入事件 id（null/空 = 无；给 T3 剧情挂点与日志用）。</summary>
    public string intruderEventId;
    /// <summary>IntruderEventDirector 抽好的机器人 AssetId（顺序对应槽位 0..N-1，供 Execute 生成用）。</summary>
    public string[] intruderAssetIds;
    /// <summary>有效时（&gt; -900）作为交战/夹击锚点 X。</summary>
    public float engageAnchorX = -999f;
    /// <summary>左右交替进场（宝箱/佣兵埋伏）。普通波保持右侧。</summary>
    public bool bilateralEnter;
    /// <summary>围着锚点散开（佣兵围殴）。</summary>
    public bool aroundAnchor;
    public UnitBase forcedTarget;
    /// <summary>&lt;0 用规则包默认间隔；0=同一帧出齐（埋伏）。</summary>
    public float staggerOverride = -1f;
    /// <summary>
    /// V3.0：在原型自带精英额度之外追加的精英只数。
    /// 【2026-10-14 主人拍板】精英关每波总精英数 = 随机 2~4（原型 elite + 本字段，不叠加超盘），
    /// 且每波至少留 1 只普通怪；占本波最后 N 个名额，不是额外追加。
    /// </summary>
    public int eliteBonus;
    /// <summary>
    /// 【2026-10-23 主人拍板】波内 Boss 只数：占本波**最后** N 个名额（在精英窗口之后），
    /// Boss 槽不吃精英额度（精英窗口整体前移）。仅活动副本（金币/徽记）高级难度使用；
    /// isBossWave 保持 false（Boss 只是波内一个单位，不改变普通波的清关/抽奖链路）。
    /// </summary>
    public int bossCountInWave;
    /// <summary>
    /// 波次原型 id（wave_archetype.csv）。空 = 不接管，走旧的「奇偶近远 + 均分人数」逻辑。
    /// 由 <see cref="StageModeTable"/> 抽到的模式铺进正式关；引导步进不填。
    /// </summary>
    public string archetypeId = "";
    /// <summary>
    /// 关卡事件层 V1.0：本波挂载的事件 id（空 = 无事件）。
    /// 仅在 WavePlanner.PlanStageEvents 按章概率命中时填写；关闭事件层时恒为空。
    /// </summary>
    public string stageEventId = "";
    /// <summary>事件预告文案（出波前随波次播报一同显示）。</summary>
    public string stageEventTelegraph = "";
    /// <summary>事件预效果是否已结算（防止 SpawnNextPendingWave 重入时重复触发）。</summary>
    public bool stageEventApplied;
    /// <summary>SUPPLY 事件：出兵前全队回血比例（0 = 无）。</summary>
    public float stageEventHealPct;
    /// <summary>HAZARD 事件：英雄移速惩罚比例 0~1（0 = 无）。</summary>
    public float stageEventMovePenalty;
    /// <summary>
    /// Boss 关变体 V1.0：Boss 波挂载的变体 id（空 = 无变体 / 未接入）。
    /// 仅在 WavePlanner.SetupBossWave 抽中时填写；关掉变体表时恒为空。
    /// </summary>
    public string bossVariantId = "";
    /// <summary>变体预告文案（进 Boss 波时随波次播报一同显示）。</summary>
    public string bossVariantTelegraph = "";
    /// <summary>GUARD：Boss 波额外带的精英亲卫只数，占本波最前 N 个名额（Boss 最后出场）。</summary>
    public int bossGuardCount;
    /// <summary>TIMED：开打到第一次涌怪的秒数（≤0 = 不触发）。</summary>
    public float bossPressureDelay;
    /// <summary>TIMED：两次涌怪的间隔秒数。</summary>
    public float bossPressureInterval;
    /// <summary>TIMED：涌怪总数上限。</summary>
    public int bossPressureCap;
    /// <summary>
    /// 【2026-10-20 主人拍板】本波近远编成（铺波时摇定）：
    /// 0=未摇走旧奇偶回退（引导波 / Boss 本体波 / 精英原型波），1=全近战，2=混合（每槽独立掷），3=全远程。
    /// 只对正式轨普通小怪波生效；原型接管编成（箭雨全远程等）优先级更高。
    /// </summary>
    public int compositionStyle;
    /// <summary>
    /// 【2026-10-22 主人拍板 v4.2】本波是否为所属回合的最后一波（正式关回合制用）：
    /// 铺波时由 WavePlanner 标记，每回合的末波置 true；波清链（BattleManager.Waves）据此判定
    /// 「回合末 → 弹抽奖窗 + 掷石像」。Boss 波本身不算回合末（走通关链，恒 false）；
    /// 引导局/金币本/裂隙不走标记路径，保持默认 false。
    /// </summary>
    public bool isRoundEnd;
    /// <summary>
    /// 【2026-12-03 主人拍板「可以再用一个表来单独给这类战斗 怪物先用该章的精英BOSS」】
    /// 精英竞技场单波 Boss 模板（arena_elite_boss 表取到的 MonsterConfig）。
    /// 非 null 时 CoSpawnWaveMonsters 直接用它当本波模板，绕开 GetWaveMonsterPool 的
    /// 「非 Boss 关排除 isBoss 行」过滤（常规池在单场 Elite 关永远刷不出 Boss）。
    /// 其余模式恒 null，行为一字不变。
    /// </summary>
    public MonsterConfig arenaBossTemplate;
    /// <summary>
    /// 【2026-12-04 主人澄清「有两种形态的BOSS，有的是这种 有的是那种，精英也是这种」】
    /// 精英竞技场单波 Boss 的种类形态：true=施法型（站桩技能为主）/ false=冲锋型（来回冲锋撞人）。
    /// 形态是怪种类自带的（arena_elite_boss 表 form 列），不是同一只每局随机切换。
    /// 消费点 = CoSpawnWaveMonsters 生成后写进 Monster.arenaIsCaster；其余模式恒 true（不读）。
    /// </summary>
    public bool arenaFormIsCaster = true;
    /// <summary>
    /// 【2026-10-26 前期优化】本波「签名怪」精灵：&gt;0 时本波最后一个名额强制该精灵并做成迷你精英带词缀。
    /// 仅前期正式关双段爆发段使用；0 = 无签名怪。精灵锁 1~8（实际数组上限，不碰 10~12 Boss 段）。
    /// </summary>
    public int signatureSpriteIndex;
    /// <summary>签名怪词缀偏好（| 分隔的 MonsterAffixId 名，如 "Bulwark"、"Bulwark|Thorns"）。</summary>
    public string signatureAffixBias = "";
    /// <summary>
    /// 【2026-11-05 主人拍板】本波词条怪名额：铺波时按「本关配额按各波怪数加权摊」预分配，
    /// 刷怪时在波内安全槽位（避开精英/签名怪/波内 Boss/亲卫尾巴）强制插入表定词条怪。
    /// 0 = 本波不插；仅正式主线关非 Boss 本体波大于 0。消费点唯一 = CoSpawnWaveMonsters。
    /// </summary>
    public int affixQuotaInWave;
    public bool HasEngageAnchor => engageAnchorX > -900f;

    /// <summary>本波原型；未接管时为 null。</summary>
    public WaveArchetypeTable.Archetype Archetype =>
        string.IsNullOrEmpty(archetypeId) ? null : WaveArchetypeTable.Get(archetypeId);
}
