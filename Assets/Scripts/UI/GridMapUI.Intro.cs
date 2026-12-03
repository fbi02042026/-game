using System.Collections;
using UnityEngine;

/// <summary>
/// 格子地图入场过场（2026-12-03 主人拍板）：镜头从「拉远看周边一大片」缓缓推近到玩家所在格。
/// <para>· 唯一入口 = GridMapUI.Show 的 playIntro=true；
///   只首次进图播，战斗返回 / 体力不足恢复不播（否则每场仗回来都看一遍）。</para>
/// <para>· 缩放的是 _content（地图层根），不是相机、不是 Dim / 背景 / HUD —— 后三者不跟着动。</para>
/// <para>· 🔴 content 缩放会让「可见格子范围 / 边界钳制」按 1/scale 放大：
///   主文件的 RefreshVisibleTiles 与 ClampContent 已改成按 ContentScale 反算，
///   动画中不会露空白、拖不飞。</para>
/// <para>· 动画期间锁拖拽；SkipIntro() 供点击 / 新场景加载兜底立即收尾。</para>
/// <para>参数全部集中在本文件顶部常量：调手感只改这几个数，不动 Show / 主流程。</para>
/// </summary>
public partial class GridMapUI
{
    // ── 可调参数（主人跑编辑器看手感，只改这几个数）────────────────
    /// <summary>
    /// 起始缩放：拉远程度。原来 0.45 在 40×34 的大图上会一帧实例化近千个格子节点，
    /// 改成 0.75（= 默认 1.5 的一半），仍有明显推近感，池化规模降到几百，掉帧风险小。
    /// </summary>
    const float IntroStartScale = 0.75f;
    /// <summary>结束缩放：正常游戏视角（与 GridMapUI.DefaultContentScale 同一个值，别写死 1）。</summary>
    const float IntroEndScale = DefaultContentScale;
    /// <summary>推近时长（秒）。</summary>
    const float IntroDuration = 0.9f;
    /// <summary>缓动指数：3 = easeOutCubic（快起慢收）。越大收得越温柔。</summary>
    const int IntroEasePower = 3;

    Coroutine _introCo;
    bool _introPlaying;

    /// <summary>content 当前缩放（可见范围 / 边界钳制共用真源；未播动画时为 DefaultContentScale）。</summary>
    float ContentScale()
    {
        return _content != null && _content.localScale.x > 0.01f ? _content.localScale.x : 1f;
    }

    /// <summary>首次进图调用：从拉远的全图视角推近到玩家格。空转条件与 Show 一致，不额外报错。</summary>
    void PlayIntro()
    {
        if (!enabled || _content == null || _run == null)
        {
            Debug.LogWarning("[GridMapIntro] 过场跳过：地图未就绪");
            return;
        }
        SkipIntro(); // 幂等：清掉上一次残留（同实例再进图）
        _introCo = StartCoroutine(IntroRoutine());
    }

    IEnumerator IntroRoutine()
    {
        _introPlaying = true;

        // 【2026-12-03 主人拍板「进图走一下 loading 再进」】开图被 GridMapEntryLoading（loading02）
        // 遮罩盖住：先把保底时长+淡出走完（遮罩销毁）再播推近动画，不然 0.9s 过场全被盖在 loading 下面。
        // 遮罩是本次进图自己拉起的（EnterChapter 路径），会正常销毁，这里不会死等。
        while (GridMapEntryLoading.IsActive) yield return null;

        // 起点：地图格心包围盒中心，拉远到 IntroStartScale（前段章节能看到大半张，
        // 后段大地图只看周边一大片 —— 不承诺整图入镜，窄屏装不下）。
        // 终点：玩家格居中（CenterOnPlayer 的落点），IntroEndScale。
        Vector2 fullCenter = MapCenter();

        float s0 = IntroStartScale;
        _content.localScale = new Vector3(s0, s0, 1f);
        // 缩放以 content 原点为中心：要让「全图中心」落在视口中心，位移 = -fullCenter * s0
        _content.anchoredPosition = -fullCenter * s0;
        RefreshVisibleTiles();   // 按新 scale 重铺可见格（先铺够，动画中不露空白）

        float t = 0f;
        while (t < IntroDuration && _content != null)
        {
            t += Time.unscaledDeltaTime;
            float k = Mathf.Clamp01(t / IntroDuration);
            float e = 1f - Mathf.Pow(1f - k, IntroEasePower);   // easeOut
            float s = Mathf.Lerp(s0, IntroEndScale, e);
            _content.localScale = new Vector3(s, s, 1f);
            // 位移同乘 s：拉远与推近过程中，屏幕中心对应的格心平滑从全图中心滑到玩家格
            Vector2 targetCenter = Vector2.Lerp(fullCenter, TileCenter(_run.CurCol, _run.CurRow), e);
            _content.anchoredPosition = -targetCenter * s;
            // 镜头在移动：每帧按新位置重铺可见格，避免推近到边缘章节时露出没铺的空白。
            // 120~360 格遍历 + 池化复用，0.9 秒内开销可忽略。
            RefreshVisibleTiles();
            yield return null;
        }

        FinishIntro(true);   // 正常播完：镜头落定 → 起入图涟漪
    }

    /// <summary>地图格心包围盒中心（等距菱形的 x/y 范围，和 ClampContent 同一套公式）。</summary>
    Vector2 MapCenter()
    {
        if (_run == null || _run.Data == null) return Vector2.zero;
        GridMapData d = _run.Data;
        float minX = -(d.rows - 1) * StepX - TileHalfW;
        float maxX = (d.cols - 1) * StepX + TileHalfW;
        float minY = -(d.cols + d.rows - 2) * StepY - TileHalfH;
        float maxY = TileHalfH;
        return new Vector2((minX + maxX) * 0.5f, (minY + maxY) * 0.5f);
    }

    /// <summary>
    /// 立即收尾：scale 归 1、落回玩家格、解锁拖拽。幂等。
    /// <paramref name="playRipple"/>：只有「自然播完」才起入图涟漪；被打断（Hide / 点格子兜底）不起，
    /// 免得玩家没看见就白白消耗掉「第一次进本章」的标记。
    /// </summary>
    void FinishIntro(bool playRipple = false)
    {
        if (_introCo != null)
        {
            StopCoroutine(_introCo);
            _introCo = null;
        }
        if (!_introPlaying) return;
        _introPlaying = false;
        if (_content == null) return;
        _content.localScale = Vector3.one * DefaultContentScale;
        CenterOnPlayer();       // 含 ClampContent，落回玩家格并钳制边界（按新 scale 反算）
        RefreshVisibleTiles();
        // 【2026-12-03】镜头落定后才起入图涟漪（地块一圈圈下沉），否则镜头还在推近时震得乱。
        if (playRipple) TryPlayRipple();
    }

    /// <summary>外部兜底（点格子 / Hide / 场景切换）：把过场立刻结束到正常视角，不起涟漪。</summary>
    internal void SkipIntro()
    {
        if (_introCo == null && !_introPlaying) return;
        FinishIntro(false);
    }
}
