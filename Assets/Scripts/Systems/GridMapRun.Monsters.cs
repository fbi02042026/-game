using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// GridMapRun「地块小怪」分片（2026-12-07 主人要求 + 当日补充口径）：
/// <para>· 分布：**主线以看得见的怪为主**（沿主路/紧邻主路、每区 1 只），
///   **探索周边以遭遇战为主**（远离主路的探索格撒隐形伏击，踩上直接进战斗）；</para>
/// <para>· 等级强度：按「区域进度（起点 0 → Boss 4）」和「玩家等级」分 4 档，
///   越靠后/等级越高，外观取该档里最强的怪；最深一档就是当前这关最厉害的那只怪（含 Boss）；</para>
/// <para>· 可见小怪：玩家走到它周围一圈（八邻 ≤1）时先扑击一下，然后直接进战斗（不弹确认、不可绕开）；</para>
/// <para>· 状态真源在本局 run 里（进程内跨场景，不碰存档）；打赢后 gone，本局不再出现；打输保留，
///   之后靠近/再踩会再打（与游荡精英同口径）；</para>
/// <para>🔴 掷点全走 _rollRnd（seed 派生），同 seed 同图同位置，可复现可验收。</para>
/// </summary>
public partial class GridMapRun
{
    /// <summary>强度档数（0 最弱 → 3 最强；最强档含本章 Boss）。</summary>
    const int MonsterTierCount = 4;
    /// <summary>地图区域数（起点 → Boss 共 5 区）：可见怪每区 1 只。</summary>
    const int MonsterRegionCount = 5;
    const int HiddenMonsterCountMin = 3;    // 探索区隐形伏击数量下限
    const int HiddenMonsterCountMax = 5;    // 上限（含）
    const int MonsterSpacing = 4;           // 小怪互相最小曼哈顿距离（别扎堆）
    const int MonsterSpawnDistMin = 4;      // 离出生点最小距离（出生圈里别埋伏）
    /// <summary>玩家等级每多少级抬一档（1~12 档0 / 13~24 档1 / 25~36 档2 / 37+ 档3）。</summary>
    const int MonsterLevelPerTier = 12;

    /// <summary>一只地块小怪（可见 / 隐形共用一个结构）。</summary>
    public struct MonsterInst
    {
        /// <summary>所在格索引（可见怪的实体位置 / 隐形伏击的触发格）。</summary>
        public int cellIndex;
        /// <summary>monster_stats 的 id（按强度档选出来的那一只；战斗波表不读它）。</summary>
        public string monsterId;
        /// <summary>monster_stats 的 spriteIndex（UI 取本章怪物立绘用）。</summary>
        public int spriteIndex;
        /// <summary>true = 隐形伏击（踩上才触发，无实体）；false = 可见小怪（靠近扑击）。</summary>
        public bool hidden;
        public bool gone;
        public bool flipX;   // 图源统一朝左：true = 镜像朝右（生成时 50% 掷点）
    }

    List<MonsterInst> _monsters;
    bool _monstersInit;

    /// <summary>可见小怪扑击回调（UI 播一段扑向玩家的动画后再进战斗）；隐形伏击不发。</summary>
    public event Action<int> OnMonsterPounce;

    /// <summary>
    /// Generate 后调（必须在 InitWander / InitCritters 之后——游荡格、小生物格已定才好避开）。幂等。
    /// 表里本章没有怪数据 → 不撒（不造外观），只打一条 Warning。
    /// </summary>
    public void InitMonsters()
    {
        if (_monstersInit) return;
        _monstersInit = true;
        _monsters = new List<MonsterInst>();

        var pool = MonsterStatsTable.GetAllForChapter(_chapterId);
        if (pool == null || pool.Count == 0)
        {
            Debug.LogWarning("[GridMapRun] 第 " + _chapterId + " 章 monster_stats 没有可用怪物，本次不撒地块小怪");
            return;
        }
        // 按 baseHp 升序：分档时每档取档内最强的一只（最强档 = 本章最厉害的怪，含 Boss）
        var sorted = new List<MonsterStatsEntry>(pool);
        sorted.Sort(CompareByHp);
        int levelTier = Mathf.Clamp((LevelSystem.CurrentLevel - 1) / MonsterLevelPerTier, 0, MonsterTierCount - 1);

        GridMapData data = _data;
        int startIdx = data.Index(data.startCol, data.startRow);
        var mainSet = new HashSet<int>(data.mainPathIndices);
        var used = new List<int>();

        // ── 可见小怪：主线为主 —— 主路 / 紧邻主路的格，每个区域 1 只（越深档越高）──
        for (int region = 0; region < MonsterRegionCount; region++)
        {
            var cand = new List<int>();
            for (int i = 0; i < data.cells.Length; i++)
            {
                if (GridMapDefs.RegionOf(data, i) != region) continue;
                if (data.cells[i].kind != GridCellKind.Walkable) continue;
                if (!MonsterCellFree(data, i, startIdx)) continue;
                if (!mainSet.Contains(i) && !NextToMainPath(data, i, mainSet)) continue;
                cand.Add(i);
            }
            Shuffle(cand);
            for (int k = 0; k < cand.Count; k++)
            {
                int idx = cand[k];
                if (!SpacingOk(idx, used)) continue;
                int tier = Mathf.Max(TierOfRegion(region), levelTier);
                if (tier > MonsterTierCount - 1) tier = MonsterTierCount - 1;
                var pick = PickTierMonster(sorted, tier);
                used.Add(idx);
                _monsters.Add(new MonsterInst
                {
                    cellIndex = idx,
                    monsterId = pick.id,
                    spriteIndex = pick.spriteIndex,
                    hidden = false,
                    gone = false,
                    flipX = _rollRnd.Next(2) == 1,
                });
                break;
            }
        }
        int visCount = _monsters.Count;

        // ── 隐形伏击：探索周边为主 —— 离开主路（含紧邻主路都排除）的可走格 ──
        var hiddenCand = new List<int>();
        for (int i = 0; i < data.cells.Length; i++)
        {
            if (data.cells[i].kind != GridCellKind.Walkable) continue;
            if (!MonsterCellFree(data, i, startIdx)) continue;
            if (mainSet.Contains(i) || NextToMainPath(data, i, mainSet)) continue;
            hiddenCand.Add(i);
        }
        Shuffle(hiddenCand);
        int hidTarget = HiddenMonsterCountMin + _rollRnd.Next(HiddenMonsterCountMax - HiddenMonsterCountMin + 1);
        int hidAdded = 0;
        for (int i = 0; i < hiddenCand.Count && hidAdded < hidTarget; i++)
        {
            int idx = hiddenCand[i];
            if (!SpacingOk(idx, used)) continue;
            int region = GridMapDefs.RegionOf(data, idx);
            int tier = Mathf.Max(TierOfRegion(region), levelTier);
            if (tier > MonsterTierCount - 1) tier = MonsterTierCount - 1;
            var pick = PickTierMonster(sorted, tier);
            used.Add(idx);
            hidAdded++;
            _monsters.Add(new MonsterInst
            {
                cellIndex = idx,
                monsterId = pick.id,
                spriteIndex = pick.spriteIndex,
                hidden = true,
                gone = false,
                flipX = _rollRnd.Next(2) == 1,
            });
        }

        Debug.Log("[GridMapRun] 地块小怪已撒：可见 " + visCount + " 只（主线，按区域分档）/ 隐形 " + hidAdded
                  + " 只（探索区）levelTier=" + levelTier);
    }

    /// <summary>这一格有没有还没解决的小怪（可见实体 / 隐形伏击都算）。</summary>
    public bool HasMonsterAt(int idx)
    {
        if (_monsters == null) return false;
        for (int i = 0; i < _monsters.Count; i++)
        {
            if (!_monsters[i].gone && _monsters[i].cellIndex == idx) return true;
        }
        return false;
    }

    /// <summary>这一格小怪的 monster_stats id（没有 / 已打赢 / 隐形 → null；UI 只画可见怪）。</summary>
    public string MonsterIdAt(int idx)
    {
        if (_monsters == null) return null;
        for (int i = 0; i < _monsters.Count; i++)
        {
            var m = _monsters[i];
            if (m.gone || m.hidden || m.cellIndex != idx) continue;
            return m.monsterId;
        }
        return null;
    }

    /// <summary>这一格可见小怪的立绘编号（UI 用 MonsterSpriteLoader 按章取图）；没有 → -1。</summary>
    public int MonsterSpriteAt(int idx)
    {
        if (_monsters == null) return -1;
        for (int i = 0; i < _monsters.Count; i++)
        {
            var m = _monsters[i];
            if (m.gone || m.hidden || m.cellIndex != idx) continue;
            return m.spriteIndex;
        }
        return -1;
    }

    /// <summary>这一格可见小怪的朝向（false = 图源原样朝左，true = 镜像朝右）；没有 → false。</summary>
    public bool MonsterFlipAt(int idx)
    {
        if (_monsters == null) return false;
        for (int i = 0; i < _monsters.Count; i++)
        {
            var m = _monsters[i];
            if (m.gone || m.hidden || m.cellIndex != idx) continue;
            return m.flipX;
        }
        return false;
    }

    /// <summary>
    /// 每走一步调一次（TryWalk 末尾）：玩家周围一圈（八邻 ≤1）有可见小怪 → 它扑击并进战斗；
    /// 隐形伏击只在玩家踩上它所在格时触发。一次只触发一只。
    /// <para>🔴 玩家站在特殊格（任务/营地/商店/赌格…）时先不触发：让该格自己的弹窗先走完，
    /// 玩家走回普通地面再被扑，避免「任务卡刚弹出来就切战斗」。</para>
    /// </summary>
    public void TickMonsters(int playerIdx)
    {
        if (_monsters == null || _monsters.Count == 0) return;
        // 这一格本身刚弹了专属弹窗（可选战斗/赌格/营地）：先处理完，不叠加触发。
        // 🔴 不拦 _pendingBattleIndex：打输的普通小怪会留下 pending 供重试，一刀切会让它以后再也不扑人；
        //    必打格 / Boss 已由下面「玩家必须站在 Walkable 格」这一条排除（它们的格子不是 Walkable）。
        if (_pendingOptional >= 0 || _pendingGamble >= 0 || _pendingCamp >= 0) return;
        if (playerIdx < 0 || playerIdx >= _data.cells.Length) return;
        if (_data.cells[playerIdx].kind != GridCellKind.Walkable) return;

        int cols = _data.cols;
        int pc = playerIdx % cols;
        int pr = playerIdx / cols;
        for (int i = 0; i < _monsters.Count; i++)
        {
            var m = _monsters[i];
            if (m.gone) continue;
            if (_battleCleared.Contains(m.cellIndex)) continue;

            if (m.hidden)
            {
                if (m.cellIndex != playerIdx) continue;   // 隐形：踩上才触发
            }
            else
            {
                int dc = Math.Abs(m.cellIndex % cols - pc);
                int dr = Math.Abs(m.cellIndex / cols - pr);
                if (dc > 1 || dr > 1) continue;           // 可见：周围一圈（含对角）
            }

            var cell = _data.Get(m.cellIndex % cols, m.cellIndex / cols);
            if (!m.hidden)
            {
                var pounce = OnMonsterPounce;
                if (pounce != null) pounce(m.cellIndex);   // 先扑一下（UI 播动画），再进战斗
            }
            FireBattle(MakeAsk(m.cellIndex, cell, true, false, false));
            return;
        }
    }

    /// <summary>小怪被打赢：置 gone（UI 回图重建时不再画），本局不再出现。</summary>
    public void ClearMonsterIfDefeated(int cellIndex)
    {
        if (_monsters == null) return;
        for (int i = 0; i < _monsters.Count; i++)
        {
            if (_monsters[i].cellIndex != cellIndex || _monsters[i].gone) continue;
            var m = _monsters[i];
            m.gone = true;
            _monsters[i] = m;
            return;
        }
    }

    /// <summary>
    /// 候选格通用过滤：避开出生点附近、营地/传送/任务/岔路口/游荡格/小生物格/Boss 格/已被消耗格。
    /// 主路 / 探索区由调用方各自加条件（可见怪贴主路，隐形伏击离开主路）。
    /// </summary>
    bool MonsterCellFree(GridMapData data, int idx, int startIdx)
    {
        if (data.cells[idx].consumed) return false;
        if (data.campIndices.Contains(idx) || data.portalIndices.Contains(idx)) return false;
        if (data.questIndices.Contains(idx) || data.forkHintCells.Contains(idx)) return false;
        if (idx == _wanderCellIndex) return false;
        // Boss 格及其贴身 2 格不放怪：别在 Boss 门口再来一场伏击
        if (ManhattanDist(idx, data.Index(data.bossCol, data.bossRow)) < 3) return false;
        if (HasCritterAt(idx)) return false;
        if (ManhattanDist(idx, startIdx) < MonsterSpawnDistMin) return false;
        return true;
    }

    /// <summary>这一格是否紧邻主路（上下左右任一邻居在主路上）。</summary>
    static bool NextToMainPath(GridMapData data, int idx, HashSet<int> mainSet)
    {
        int c = idx % data.cols;
        int r = idx / data.cols;
        for (int d = 0; d < 4; d++)
        {
            int nc = c + GridMapDefs.DirCol[d];
            int nr = r + GridMapDefs.DirRow[d];
            if (!data.InBounds(nc, nr)) continue;
            if (mainSet.Contains(data.Index(nc, nr))) return true;
        }
        return false;
    }

    /// <summary>与已选小怪保持最小曼哈顿距离，别扎堆。</summary>
    bool SpacingOk(int idx, List<int> used)
    {
        for (int i = 0; i < used.Count; i++)
        {
            if (ManhattanDist(idx, used[i]) < MonsterSpacing) return false;
        }
        return true;
    }

    /// <summary>地图区域 → 基础强度档：起点两区 0，之后每区抬一档，Boss 区最强（3）。</summary>
    static int TierOfRegion(int region)
    {
        if (region <= 1) return 0;
        if (region == 2) return 1;
        if (region == 3) return 2;
        return 3;
    }

    /// <summary>baseHp 升序比较（同值按 id 稳定排序，保证同 seed 同结果）。</summary>
    static int CompareByHp(MonsterStatsEntry a, MonsterStatsEntry b)
    {
        if (a == null) return b == null ? 0 : -1;
        if (b == null) return 1;
        int c = a.baseHp.CompareTo(b.baseHp);
        return c != 0 ? c : string.CompareOrdinal(a.id, b.id);
    }

    /// <summary>
    /// 按强度档取外观：把本章怪按 baseHp 均分 4 档，取该档里最强的一只。
    /// 最强档的档顶就是本章最厉害的怪（含 Boss）。
    /// </summary>
    static MonsterStatsEntry PickTierMonster(List<MonsterStatsEntry> sortedAsc, int tier)
    {
        int n = sortedAsc.Count;
        if (n == 0) return null;
        if (tier < 0) tier = 0;
        if (tier > MonsterTierCount - 1) tier = MonsterTierCount - 1;
        int lo = tier * n / MonsterTierCount;
        int hi = tier == MonsterTierCount - 1 ? n - 1 : (tier + 1) * n / MonsterTierCount - 1;
        if (hi < lo) hi = lo;
        if (hi >= n) hi = n - 1;
        return sortedAsc[hi];
    }

    /// <summary>Fisher-Yates 洗牌（走 _rollRnd，同 seed 同序）。</summary>
    void Shuffle(List<int> list)
    {
        for (int i = list.Count - 1; i > 0; i--)
        {
            int j = _rollRnd.Next(i + 1);
            int tmp = list[i];
            list[i] = list[j];
            list[j] = tmp;
        }
    }
}
