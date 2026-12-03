using UnityEngine;

/// <summary>
/// 格子地图「入图涟漪」（2026-12-03 主人拍板）：
/// 进图后以**玩家所在格**为圆心，一圈一圈向外扩散的「地块往下沉一下再弹回」的圆形水波。
/// <para>· 波前 = 屏幕空间的真圆：按格子到圆心的**像素距离**算延迟（不是按格数分环），
///   所以扩出去是一圈圆，不会出现"某一环没有新格"的断档；</para>
/// <para>· 单格动作 = 整格（地面/装饰/图标/迷雾）下沉 <see cref="RippleSinkDepth"/> 像素再回位，
///   走 sin(π·p) 曲线（0 → 最深 → 0），不写死逐帧 ease；</para>
/// <para>· 玩家棋子跟着脚下那格一起沉，否则地块沉下去人会悬空半拍；</para>
/// <para>· 🔴 只有**第一次进该章节地图**时播一次（PlayerPrefs 记 `gridmap_ripple_seen_&lt;章号&gt;`），
///   战斗返回 / 体力不足恢复 / 再次进同章都不播；</para>
/// <para>· 与入场过场（GridMapUI.Intro.cs）配合：过场推近结束后再起波，别在镜头还在飞的时候震。</para>
/// </summary>
public partial class GridMapUI
{
    // ── 可调参数（调手感只改这几个数）────────────────────────────
    /// <summary>单格下沉深度（px，content 坐标；1.5 倍镜头上屏幕约 15px）。</summary>
    const float RippleSinkDepth = 10f;
    /// <summary>
    /// 波前扩散速度（px/秒，content 坐标）。🔴 与 RippleDuration 一起决定"波带宽度"：
    /// 带子宽 ≈ Speed × Duration。带子太宽（> 半个屏）会从"一圈圈水波"变成"整屏一起抖"。
    /// 现在 1100 × 0.26 ≈ 286px，约等于可见半径的 2/3，能看出是一圈在推。
    /// </summary>
    const float RippleSpeed = 1100f;
    /// <summary>单格从"沉下去"到"弹回来"的时长（秒）。越短越像"弹一下"。</summary>
    const float RippleDuration = 0.26f;
    /// <summary>
    /// 最远半径（px，content 坐标）：超出这个距离的格子不参与。
    /// 720×1280 屏在 1.5 倍镜头下，可见区在 content 空间约 480×709，半对角线 ≈ 430，
    /// 取 620 让波前跑到屏幕外一点再收，整段动画 ≈ 0.56 + 0.26 ≈ 0.82 秒。
    /// </summary>
    const float RippleMaxRadius = 620f;
    /// <summary>已看过标记的 PlayerPrefs 前缀（按章号分开记）。</summary>
    const string RippleSeenKeyPrefix = "gridmap_ripple_seen_";

    bool _ripplePlaying;
    float _rippleTime;
    int _rippleCol = -1;
    int _rippleRow = -1;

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
    /// 首次进本章时调一次：置标记 + 从玩家格起波。已看过 / 状态未就绪直接空转。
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
        StartRipple(_run.CurCol, _run.CurRow);
    }

    /// <summary>从指定格起波（玩家格）。</summary>
    internal void StartRipple(int col, int row)
    {
        _ripplePlaying = true;
        _rippleTime = 0f;
        _rippleCol = col;
        _rippleRow = row;
    }

    /// <summary>立刻收波：所有格子归位（Hide / 换章 / 拖拽重置时兜底，幂等）。</summary>
    internal void StopRipple()
    {
        if (!_ripplePlaying) return;
        _ripplePlaying = false;
        _rippleTime = 0f;
        _rippleCol = -1;
        _rippleRow = -1;
        for (int i = 0; i < _active.Count; i++) _active[i].SetRippleOffset(0f);
        if (_player != null) _player.SetRippleOffset(0f);
    }

    /// <summary>
    /// 距圆心 <paramref name="dist"/> 像素的格子，在 t 时刻的下沉量（0 或负数）。
    /// 波前按 RippleSpeed 匀速外推：t 时刻到达 dist = t×speed，只有波前刚扫过的格子在下沉。
    /// </summary>
    float RippleOffsetAtDistance(float dist, float t)
    {
        if (dist > RippleMaxRadius) return 0f;
        float local = t - dist / RippleSpeed;
        if (local <= 0f || local >= RippleDuration) return 0f;
        float p = local / RippleDuration;
        // 0 → 最深 → 0：sin 曲线天生两头为零，不用额外补 ease
        return -RippleSinkDepth * Mathf.Sin(p * Mathf.PI);
    }

    /// <summary>格子到涟漪圆心的屏幕距离（与 TileCenter 同一套等距投影，故等于屏上真实距离）。</summary>
    float RippleDistanceOf(int col, int row)
    {
        float dx = (col - _rippleCol - (row - _rippleRow)) * StepX;
        float dy = -(col - _rippleCol + (row - _rippleRow)) * StepY;
        return Mathf.Sqrt(dx * dx + dy * dy);
    }

    /// <summary>
    /// 每帧推进涟漪：按「到圆心的像素距离」错开时间算下沉量。只遍历视口内的 _active（几十个），
    /// 池化新建的格子下一帧就会拿到正确位移，不会漏。
    /// </summary>
    void UpdateRipple(float dt)
    {
        if (!_ripplePlaying) return;
        _rippleTime += Mathf.Max(0f, dt);

        float total = RippleMaxRadius / RippleSpeed + RippleDuration;
        if (_rippleTime >= total)
        {
            StopRipple();
            return;
        }

        for (int i = 0; i < _active.Count; i++)
        {
            GridMapTile t = _active[i];
            if (t == null) continue;
            t.SetRippleOffset(RippleOffsetAtDistance(RippleDistanceOf(t.Col, t.Row), _rippleTime));
        }

        if (_player != null && _run != null)
        {
            float pd = RippleDistanceOf(_run.CurCol, _run.CurRow);
            _player.SetRippleOffset(RippleOffsetAtDistance(pd, _rippleTime));
        }
    }
}
