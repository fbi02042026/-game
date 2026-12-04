using System;
using System.Collections;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 进格子地图（裂隙开图）/ 战斗出来回图 的 Loading 遮罩（2026-12-03 主人拍板）。
/// <para>· 🔴 <b>复用现有 LoadingUI 预制体</b>（Resources/Prefabs/Loading/LoadingUI）：
///   左上角 logo、提示字、进度角标等全部原样不动（主人拍板「loading 界面只换背景，
///   logo 不要动、文字也先不动」）；只把背景图换成 loading02（进图）/ loading03（回图）。</para>
/// <para>· 文字可读性保险：给提示字 / 进度角标后面垫一层半透黑底（<see cref="AddTextBackings"/>），
///   只新增垫底节点、不动任何现有节点布局；主人觉得多余时把开关常量置 false 即可。</para>
/// <para>· 目的：盖住开图 / 回图那一帧的重活（GridMapRun.Generate + GridMapUI 建树 + 贴图首载），
///   防「卡一下 / 图没刷出来就看到黑阶梯」。</para>
/// <para>· 流程：当帧盖 loading → 下一帧执行重活（保证遮罩真渲染过一帧）→ 保底
///   <see cref="MinShowSeconds"/> → 淡出销毁。调手感只改文件顶部两个常量。</para>
/// <para>· 为什么不演章节卡（主人 2026-12-03 问「要不要用章节黑屏」）：章节卡语义是「进战斗章」，
///   格子地图在城镇场景内开图，演章节卡会跟之后点战斗格进真战斗时的章节卡重复；loading 才是本场景语义。</para>
/// <para>· Canvas 走统一出口（LoadingUI.PrepareCanvas → UICanvasSetup.RefreshPopup，Screen Space - Camera 铁律），
///   层级 UiSort.Loading。</para>
/// </summary>
public static class GridMapEntryLoading
{
    /// <summary>进图 Loading 背景图（Resources 下路径加载，须为 Sprite 导入；缺图 LogError 不兜底假图）。</summary>
    const string EnterResource = "UI/loading/loading02";
    /// <summary>战斗出来回图 Loading 背景图（2026-12-03 主人拍板「出来也要加载 用 loading03」）。</summary>
    public const string ReturnBgResource = "UI/loading/loading03";
    /// <summary>重活执行后的保底显示时长（秒）：让 loading「走一下」，别闪一帧就走。</summary>
    const float MinShowSeconds = 0.7f;
    /// <summary>淡出时长（秒）。</summary>
    const float FadeOutSeconds = 0.3f;
    /// <summary>是否给提示字/进度角标垫半透黑底（主人拍板「字看不清就加个背景让它明显一点」；
    /// 只垫底不动文字，觉得多余改 false）。</summary>
    const bool EnableTextBackings = true;

    static GameObject _current;

    /// <summary>
    /// 遮罩是否还在（含淡出过程）。入场过场（GridMapUI.PlayIntro）靠它在淡出收完后再开播，
    /// 不然 0.9s 的推近动画会被 loading 盖住看不见。
    /// </summary>
    public static bool IsActive => _current != null;

    /// <summary>
    /// 先盖 loading（当帧可见）→ 下一帧执行 <paramref name="heavy"/> → 保底显示 → 淡出销毁。
    /// 重活抛异常也照样收掉遮罩（LogException 后走保底时长），不让玩家闷死在 loading 里。
    /// <para><paramref name="bgResource"/>：背景图资源路径；null/空 = 进图默认 loading02，
    /// 战斗出来回图传 <see cref="ReturnBgResource"/>（loading03）。只换背景，预制体其余节点不动。</para>
    /// </summary>
    public static void RunWithLoading(Action heavy, string bgResource = null, Action onComplete = null)
    {
        if (heavy == null) return;
        if (string.IsNullOrEmpty(bgResource)) bgResource = EnterResource;
        if (_current != null) UnityEngine.Object.Destroy(_current);   // 快速连点防叠加：旧的立即销毁

        var prefab = Resources.Load<GameObject>(LoadingUI.ResourcePath);
        if (prefab == null)
        {
            // 预制体不在就不硬撑：LogError 后直接干重活（开图流程不能被 loading 卡死）。
            Debug.LogError("[GridMapEntryLoading] 缺少 LoadingUI 预制体 Resources/" + LoadingUI.ResourcePath +
                           " —— 本次不盖 loading 直接开图");
            heavy();
            onComplete?.Invoke();
            return;
        }

        var go = UnityEngine.Object.Instantiate(prefab);
        go.name = "GridMapLoading";
        _current = go;

        var ui = go.GetComponent<LoadingUI>();
        if (ui == null) ui = go.AddComponent<LoadingUI>();
        ui.PrepareCanvas();                       // 统一出口：Camera 模式 + UiSort.Loading + 根铺满
        ui.SetBackdropResource(bgResource);       // 🔴 只换背景图；logo / 文字原样不动
        if (EnableTextBackings) AddTextBackings(ui); // 字在花花绿绿的新背景上要看得清

        var group = go.AddComponent<CanvasGroup>();
        group.blocksRaycasts = true;              // 遮罩期挡住一切点击，防连点穿透到底下正在建的地图

        var host = go.AddComponent<Host>();
        host.Run(Routine(host, group, heavy, onComplete));
    }

    static IEnumerator Routine(Host host, CanvasGroup group, Action heavy, Action onComplete)
    {
        yield return null;   // 让 loading 真渲染一帧，再干重活
        try { heavy(); }
        catch (Exception e) { Debug.LogException(e); }
        float t = 0f;
        while (t < MinShowSeconds)
        {
            t += Time.unscaledDeltaTime;
            yield return null;
        }
        float f = 0f;
        while (f < FadeOutSeconds)
        {
            f += Time.unscaledDeltaTime;
            if (group != null) group.alpha = 1f - Mathf.Clamp01(f / FadeOutSeconds);
            yield return null;
        }
        if (host != null) UnityEngine.Object.Destroy(host.gameObject);
        if (_current == host.gameObject) _current = null;
        onComplete?.Invoke();   // 【2026-12-04】遮罩收完后回调（章末剧情补播用）
    }

    // ─────────────────────────────────────────────────────────────
    // 文字可读性垫底（2026-12-03 主人拍板「字看不清就加个背景让它明显一点」）
    // 只「新增一个垫底 Image 插到文字后面」，不改文字节点自身的坐标/锚点/颜色 ——
    // 铁律「布局以用户手改预制体为准；运行时不改坐标/锚点」不被破坏。
    // ─────────────────────────────────────────────────────────────

    /// <summary>给提示字（StoryTip）与进度角标（ProgressCorner 整组）垫半透黑底。</summary>
    static void AddTextBackings(LoadingUI ui)
    {
        ui.AutoBind();
        AddBackingBehind(ui.tipText != null ? ui.tipText.rectTransform : null, 22f);
        // 进度角标是 Label + Percent 一组，垫在角标容器后面一次盖俩
        var corner = ui.percentText != null ? ui.percentText.transform.parent as RectTransform : null;
        AddBackingBehind(corner, 16f);
    }

    /// <summary>
    /// 在 <paramref name="target"/> 后面垫一层半透黑底：复制目标的锚点/轴心/位置/尺寸，
    /// 四周各外扩 <paramref name="pad"/>。幂等（同父级已有 TextBacking 就跳过）。
    /// </summary>
    static void AddBackingBehind(RectTransform target, float pad)
    {
        if (target == null || target.parent == null) return;
        var parent = target.parent;
        if (parent.Find("TextBacking") != null) return;   // 幂等：别重复垫

        var go = new GameObject("TextBacking", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        go.transform.SetParent(parent, false);
        var rt = go.GetComponent<RectTransform>();
        var img = go.GetComponent<Image>();
        img.color = new Color(0f, 0f, 0f, 0.42f);   // 半透黑：够衬字、不至于一块死黑
        img.raycastTarget = false;

        rt.anchorMin = target.anchorMin;
        rt.anchorMax = target.anchorMax;
        rt.pivot = target.pivot;
        rt.anchoredPosition = target.anchoredPosition;
        rt.sizeDelta = target.sizeDelta + new Vector2(pad * 2f, pad * 2f);

        // 插到目标节点正后方一位 = 渲染在它底下、其他节点之上（先建先画的兄弟序）
        go.transform.SetSiblingIndex(target.GetSiblingIndex());
    }

    /// <summary>自销毁宿主：只挂协程，不参与任何逻辑。</summary>
    sealed class Host : MonoBehaviour
    {
        public void Run(IEnumerator routine) => StartCoroutine(routine);
    }
}
