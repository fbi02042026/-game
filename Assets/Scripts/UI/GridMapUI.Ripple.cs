using System.Collections;
using UnityEngine;

/// <summary>
/// 格子地图「入图涟漪」（2026-12-03 立，2026-12-04 主人改口径）：
/// 进图后以**玩家所在格**为圆心，四周地块像水波一样**一圈圈逐渐出现**（从缩成一点弹出到正常大小）。
/// <para>🔴 2026-12-04 主人拍板「先出现玩家的位置，四周地块再像涟漪一样出现；现在是已经有了才播下沉动画」：
///   旧版是"地块全在、只是下沉回弹"，新版改成"地块随波前从无到有地出现"。玩家脚下的格子(dist=0)最先出现，
///   越远越晚，形成一圈向外扩散的显现场面。</para>
/// <para>· 波前 = 屏幕空间真圆：按格子到圆心的**像素距离**算延迟（不是按格数分环），扩出去是圆不是环，不会断档；</para>
/// <para>· 单格动作 = 五层（地面/装饰/图标/底框/迷雾）一起从 scale 0 放大到 1，easeOutBack 轻微过冲"弹一下"；</para>
/// <para>· 🔴 只有**第一次进该章节地图**时播一次（PlayerPrefs 记 `gridmap_ripple_seen_&lt;章号&gt;`），
///   战斗返回 / 体力不足恢复 / 再次进同章都不播（那些格子直接满显）。</para>
/// <para>· 与入场过场配合：2026-12-04 主人已去掉推近过场（直接定位玩家格），起波不再等镜头，loading 一收就播。</para>
/// </summary>
public partial class GridMapUI
{
    // ── 可调参数（调手感只改这几个数）────────────────────────────
    /// <summary>
    /// 波前扩散速度（px/秒，content 坐标）。🔴 与 AppearDuration 一起决定"波带宽度"：
    /// 带子宽 ≈ Speed × Duration。太宽会从"一圈圈水波"变成"整屏一起冒"。
    /// 现 1100 × 0.32 ≈ 352px。
    /// </summary>
    const float RippleSpeed = 1100f;
    /// <summary>单格从 scale 0 放大到 1 的时长（秒）。越短越像"啪"地弹出。</summary>
    const float AppearDuration = 0.32f;
    /// <summary>easeOutBack 过冲量：越大弹出回弹越明显（1.70158 = 标准 back）。</summary>
    const float AppearOvershoot = 1.2f;
    /// <summary>
    /// 最远半径（px，content 坐标）：超出这个距离的格子不参与（到时直接满显）。
    /// 720×1280 屏在 1.5 倍镜头下半对角 ≈ 430，取 620 让波前跑到屏幕外一点再收。
    /// </summary>
    const float RippleMaxRadius = 620f;
    /// <summary>已看过标记的 PlayerPrefs 前缀（按章号分开记）。</summary>
    const string RippleSeenKeyPrefix = "gridmap_ripple_seen_";

    bool _ripplePlaying;
    float _rippleTime;
    int _rippleCol = -1;
    int _rippleRow = -1;
    Coroutine _rippleWaitCo;   // 首次进图等 loading 遮罩收完再起波的等待协程

    static string RippleSeenKey(int chapterId) => RippleSeenKeyPrefix + chapterId;

    /// <summary>这一章是否已经播过入图涟漪（播过就不再播）。</summary>
    public static bool HasSeenRipple(int chapterId)
    {
        return chapterId > 0 && PlayerPrefs.GetInt(RippleSeenKey(chapterId), 0) != 0;
    }

    /// <summary>清掉标记（编辑器验收用：想看第二遍就清一下，不接 UI）。</summary>
    public static void ClearRippleSeen(int chapterId)
    {
        if (chapterId <= 0) return;
        PlayerPrefs.DeleteKey(RippleSeenKey(chapterId));
        PlayerPrefs.Save();
    }

    /// <summary>
    /// 首次进本章时调一次：置标记 + 从玩家格起波。已看过 / 状态未就绪直接空转（格子保持满显）。
    /// 🔴 标记在**起波前**就写：即使玩家立刻退出，也不该再看第二遍。
    /// </summary>
    internal void TryPlayRipple()
    {
        if (_run == null || _run.Data == null || _content == null) return;
        if (!gameObject.activeInHierarchy) return;   // 已收起就别消耗标记
        int chapter = _run.Data.chapterId;
        if (chapter <= 0 || HasSeenRipple(chapter)) return;
        PlayerPrefs.SetInt(RippleSeenKey(chapter), 1);
        PlayerPrefs.Save();
        // 【2026-12-04】🔴 进图 loading 遮罩还盖着（Show 在遮罩的 heavy() 里跑），
        // 直接起波会在遮罩下面播完、玩家看不到"地块逐渐出现"。先把格子压到 0 藏住，
        // 等遮罩淡出销毁后再真正起波。
        for (int i = 0; i < _active.Count; i++)
            if (_active[i] != null) _active[i].SetAppear(0f);
        if (_player != null) _player.SetAppear(0f);
        ApplyCritterAppear(0f);   // 【2026-12-04】小生物/宝箱也先藏住，等起波一起出现
        if (_rippleWaitCo != null) StopCoroutine(_rippleWaitCo);
        _rippleWaitCo = StartCoroutine(WaitLoadingThenRipple(_run.CurCol, _run.CurRow));
    }

    /// <summary>等 GridMapEntryLoading 遮罩收完（含淡出）再起波，确保玩家看得到地块逐个出现。</summary>
    IEnumerator WaitLoadingThenRipple(int col, int row)
    {
        while (GridMapEntryLoading.IsActive) yield return null;
        _rippleWaitCo = null;
        StartRipple(col, row);
    }

    /// <summary>从指定格起波（玩家格）。视口内现有格子全部先缩到 0。</summary>
    internal void StartRipple(int col, int row)
    {
        _ripplePlaying = true;
        _rippleTime = 0f;
        _rippleCol = col;
        _rippleRow = row;
        // 按 t=0 的波前状态初始化：圆心格缩到 0（下一帧开始弹），波前范围外直接满显（不闪）
        for (int i = 0; i < _active.Count; i++)
        {
            GridMapTile t = _active[i];
            if (t != null) t.SetAppear(AppearAtDistance(RippleDistanceOf(t.Col, t.Row), 0f));
        }
        if (_player != null) _player.SetAppear(AppearAtDistance(RippleDistanceOf(col, row), 0f));
        ApplyCritterAppear(0f);
    }

    /// <summary>立刻收波：所有格子/棋子显现度归 1（Hide / 换章 / 拖拽重置时兜底，幂等）。</summary>
    internal void StopRipple()
    {
        if (_rippleWaitCo != null)
        {
            StopCoroutine(_rippleWaitCo);   // 取消等待：Hide/换章后不该再有延迟起波
            _rippleWaitCo = null;
        }
        for (int i = 0; i < _active.Count; i++)
            if (_active[i] != null) _active[i].SetAppear(1f);
        if (_player != null) _player.SetAppear(1f);
        ResetCritterAppear();   // 生物/宝箱显现度归位（换章/收起兜底）
        _ripplePlaying = false;
        _rippleTime = 0f;
        _rippleCol = -1;
        _rippleRow = -1;
    }

    /// <summary>easeOutBack：p=0→0，p=1→1，中段轻微超过 1 再收回，形成"弹出"手感。</summary>
    static float EaseOutBack(float p)
    {
        float c3 = AppearOvershoot + 1f;
        float q = p - 1f;
        return 1f + c3 * q * q * q + AppearOvershoot * q * q;
    }

    /// <summary>
    /// 距圆心 <paramref name="dist"/> 像素的格子，在 t 时刻的显现度（0~1，可略过 1）。
    /// 波前 t×speed 扫到 dist 才开始放大，持续 AppearDuration。
    /// </summary>
    float AppearAtDistance(float dist, float t)
    {
        if (dist > RippleMaxRadius) return 1f;   // 波前范围外：直接满显（通常已在屏外）
        float local = t - dist / RippleSpeed;
        if (local <= 0f) return 0f;              // 波前还没到：不出现
        if (local >= AppearDuration) return 1f;  // 播完：满显
        return EaseOutBack(local / AppearDuration);
    }

    /// <summary>
    /// 涟漪进行中时，给"波前推进途中新绑定进视口"的格子算显现度（池化新格默认满显，会露馅）。
    /// 不在涟漪中直接返回 1（满显）。
    /// </summary>
    float RevealForBoundTile(int col, int row)
    {
        if (!_ripplePlaying) return 1f;
        return Mathf.Clamp01(AppearAtDistance(RippleDistanceOf(col, row), _rippleTime));
    }

    /// <summary>格子到涟漪圆心的屏幕距离（与 TileCenter 同一套等距投影，故等于屏上真实距离）。</summary>
    float RippleDistanceOf(int col, int row)
    {
        float dx = (col - _rippleCol - (row - _rippleRow)) * StepX;
        float dy = -(col - _rippleCol + (row - _rippleRow)) * StepY;
        return Mathf.Sqrt(dx * dx + dy * dy);
    }

    /// <summary>
    /// 每帧推进涟漪：按"到圆心的像素距离"错开显现时刻。只遍历视口内的 _active（几十个）；
    /// 池化新建的格子下一帧就会拿到正确显现度，不会漏。
    /// </summary>
    void UpdateRipple(float dt)
    {
        if (!_ripplePlaying) return;
        _rippleTime += Mathf.Max(0f, dt);

        float total = RippleMaxRadius / RippleSpeed + AppearDuration;
        if (_rippleTime >= total)
        {
            StopRipple();   // 收尾统一满显
            return;
        }

        for (int i = 0; i < _active.Count; i++)
        {
            GridMapTile t = _active[i];
            if (t == null) continue;
            t.SetAppear(AppearAtDistance(RippleDistanceOf(t.Col, t.Row), _rippleTime));
        }

        if (_player != null && _run != null)
        {
            float pd = RippleDistanceOf(_run.CurCol, _run.CurRow);
            _player.SetAppear(AppearAtDistance(pd, _rippleTime));
        }
        ApplyCritterAppear(_rippleTime);   // 生物/宝箱随各自所在格一起出现
    }
}
