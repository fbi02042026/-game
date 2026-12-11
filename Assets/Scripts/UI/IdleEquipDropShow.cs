using System.Collections;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 挂机抽装备掉落演出（2026-12-11 主人拍板）。
/// <para>抽到装备后：图标从画面上方掉到挂机舞台中下部 → 落地弹一下 → 显示装备名 → 停留淡出销毁。</para>
/// <para>品质光柱：蓝/紫/橙（Rarity >= Rare）才加品质色光带，白/绿不加光（按主人要求）；照常掉落。</para>
/// <para>纯代码生成、不改任何 prefab；独立屏幕空间 Canvas，层级 BattleHud(950)：盖住挂机画面、低于 Toast。</para>
/// <para>单一职责：只做视觉演出，不碰抽奖数值 / 发放 / 存档 —— 那些仍走 IdleDrawSystem 与 ItemGrantSystem。</para>
/// </summary>
public class IdleEquipDropShow : MonoBehaviour
{
    public static IdleEquipDropShow Instance { get; private set; }

    const int SortOrder = GameConfig.UiSort.BattleHud;

    // ===== 720×1280 设计基准，画布中心为 (0,0) =====
    const float IconSize = 96f;
    const float NameW = 180f;
    const float NameH = 30f;
    const float NameGap = 4f;
    const float StartY = 560f;     // 起点：画面上方
    const float EndY = -210f;      // 落点：挂机舞台下部（对齐 IdleFloatText.FallbackStageY）
    const float BeamW = 26f;       // 品质光柱宽
    const float BeamH = 520f;      // 品质光柱高

    // ===== 时序（秒）=====
    const float FallSeconds = 0.55f;
    const float BounceSeconds = 0.34f;
    const float HoldSeconds = 2.0f;   // 【2026-12-11 主人「掉到地面的效果 2秒后消失」】落地后停留 2 秒再淡出
    const float FadeSeconds = 0.5f;

    Canvas _canvas;

    void Awake()
    {
        Instance = this;
        BuildCanvas();
    }

    void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    void BuildCanvas()
    {
        if (_canvas != null) return;
        var go = new GameObject("IdleEquipDropCanvas", typeof(RectTransform), typeof(Canvas));
        go.transform.SetParent(transform, false);
        _canvas = go.GetComponent<Canvas>();

        // 透明全屏底：瘦屏下 UICanvasSetup 不会垫黑底盖住挂机画面（对齐 IdleFloatText 同款处理）
        var bg = new GameObject("Backdrop", typeof(RectTransform), typeof(Image));
        bg.transform.SetParent(go.transform, false);
        Stretch(bg.transform as RectTransform);
        var bgImg = bg.GetComponent<Image>();
        bgImg.color = new Color(0f, 0f, 0f, 0f);
        bgImg.raycastTarget = false;

        UICanvasSetup.ApplyPopup(_canvas, SortOrder);
        var raycaster = _canvas.GetComponent<GraphicRaycaster>();
        if (raycaster != null) raycaster.enabled = false;   // 演出不吃点击
    }

    /// <summary>静态入口：任一抽装备成功分支调用；组件未挂载报位置不兜底。</summary>
    public static void Play(EquipInstance inst)
    {
        if (inst == null) return;
        if (Instance == null)
        {
            Debug.LogError("[IdleEquipDropShow] 演出组件未挂载到挂机页根节点（IdleDriver 未 Ensure），本次不显示掉落");
            return;
        }
        Instance.StartCoroutine(Instance.CoDrop(inst));
    }

    IEnumerator CoDrop(EquipInstance inst)
    {
        var sprite = EquipIcons.Resolve(inst);
        string equipName = !string.IsNullOrEmpty(inst.equipName) ? inst.equipName : (inst.templateId ?? "装备");
        bool hasBeam = inst.rarity >= Rarity.Rare;   // 蓝/紫/橙加光；白/绿不加（主人 12-11 口径）

        // ── 演出根 ──
        var go = new GameObject("IdleEquipDrop", typeof(RectTransform), typeof(CanvasGroup));
        go.transform.SetParent(_canvas.transform, false);
        var rootRt = go.transform as RectTransform;
        rootRt.anchorMin = rootRt.anchorMax = new Vector2(0.5f, 0.5f);
        rootRt.pivot = new Vector2(0.5f, 0.5f);
        rootRt.sizeDelta = new Vector2(NameW, IconSize + NameH + NameGap);
        var group = go.GetComponent<CanvasGroup>();
        group.blocksRaycasts = false;
        group.interactable = false;

        float iconY = (NameH + NameGap) * 0.5f;
        float x = Random.Range(-150f, 150f);

        // ── 品质光柱（先建=在后层；白/绿跳过）──
        if (hasBeam) BuildBeam(rootRt.transform, iconY, RarityPalette.Get(inst.rarity));

        // ── 装备图标 ──
        var iconGo = new GameObject("Icon", typeof(RectTransform), typeof(Image));
        iconGo.transform.SetParent(go.transform, false);
        var iconRt = iconGo.transform as RectTransform;
        iconRt.anchorMin = iconRt.anchorMax = new Vector2(0.5f, 0.5f);
        iconRt.pivot = new Vector2(0.5f, 0.5f);
        iconRt.anchoredPosition = new Vector2(0f, iconY);
        iconRt.sizeDelta = new Vector2(IconSize, IconSize);
        var iconImg = iconGo.GetComponent<Image>();
        iconImg.sprite = sprite;
        iconImg.preserveAspect = true;
        iconImg.raycastTarget = false;
        if (sprite == null)
            Debug.LogError("[IdleEquipDropShow] 装备图标取不到：" + (inst.templateId ?? "?") + "（图标不显示，不兜底）");

        // ── 名字标签（图标下方，黑底 + 品质色字）──
        BuildName(go.transform, equipName, inst.rarity, iconY);

        // ── 下落：加速坠落（ease-in）──
        float t = 0f;
        while (t < FallSeconds)
        {
            if (go == null) yield break;
            t += Time.unscaledDeltaTime;
            float k = Mathf.Clamp01(t / FallSeconds);
            rootRt.anchoredPosition = new Vector2(x, Mathf.Lerp(StartY, EndY, k * k));
            yield return null;
        }

        // ── 落地弹一下：位置小跳 + 图标挤压回弹 ──
        Vector2 home = new Vector2(x, EndY);
        t = 0f;
        while (t < BounceSeconds)
        {
            if (go == null) yield break;
            t += Time.unscaledDeltaTime;
            float k = Mathf.Clamp01(t / BounceSeconds);
            float hop = Mathf.Sin(k * Mathf.PI) * 26f * (1f - k * 0.4f);
            rootRt.anchoredPosition = home + new Vector2(0f, hop);
            float squash = Mathf.Sin(k * Mathf.PI * 2f) * (1f - k) * 0.18f;
            iconRt.localScale = new Vector3(1f + squash, 1f - squash, 1f);
            yield return null;
        }
        if (go == null) yield break;
        rootRt.anchoredPosition = home;
        iconRt.localScale = Vector3.one;

        // ── 停留 ──
        yield return new WaitForSecondsRealtime(HoldSeconds);
        if (go == null) yield break;

        // ── 淡出 ──
        t = 0f;
        while (t < FadeSeconds)
        {
            if (go == null) yield break;
            t += Time.unscaledDeltaTime;
            group.alpha = 1f - Mathf.Clamp01(t / FadeSeconds);
            yield return null;
        }
        if (go != null) Destroy(go);
    }

    /// <summary>品质竖光：外带 + 亮芯 + 地面光斑，全用品质色半透明 Image，不依赖任何贴图/材质。</summary>
    static void BuildBeam(Transform parent, float iconY, Color qc)
    {
        var beamGo = new GameObject("QualityBeam", typeof(RectTransform));
        beamGo.transform.SetParent(parent, false);
        var br = beamGo.transform as RectTransform;
        br.anchorMin = br.anchorMax = new Vector2(0.5f, 0.5f);
        br.pivot = new Vector2(0.5f, 0f);
        br.anchoredPosition = new Vector2(0f, iconY - IconSize * 0.35f);
        br.sizeDelta = new Vector2(BeamW, BeamH);

        // 外带（宽、淡）
        var halo = new GameObject("Halo", typeof(RectTransform), typeof(Image));
        halo.transform.SetParent(beamGo.transform, false);
        Stretch(halo.transform as RectTransform);
        var haloImg = halo.GetComponent<Image>();
        haloImg.color = new Color(qc.r, qc.g, qc.b, 0.30f);
        haloImg.raycastTarget = false;

        // 亮芯（窄、亮）
        var core = new GameObject("Core", typeof(RectTransform), typeof(Image));
        core.transform.SetParent(beamGo.transform, false);
        var cr = core.transform as RectTransform;
        cr.anchorMin = cr.anchorMax = new Vector2(0.5f, 0f);
        cr.pivot = new Vector2(0.5f, 0f);
        cr.anchoredPosition = Vector2.zero;
        cr.sizeDelta = new Vector2(BeamW * 0.4f, BeamH);
        var coreImg = core.GetComponent<Image>();
        coreImg.color = new Color(qc.r, qc.g, qc.b, 0.55f);
        coreImg.raycastTarget = false;

        // 地面光斑（扁椭圆）
        var spot = new GameObject("GroundGlow", typeof(RectTransform), typeof(Image));
        spot.transform.SetParent(parent, false);
        var sr = spot.transform as RectTransform;
        sr.anchorMin = sr.anchorMax = new Vector2(0.5f, 0.5f);
        sr.pivot = new Vector2(0.5f, 0.5f);
        sr.anchoredPosition = new Vector2(0f, iconY - IconSize * 0.55f);
        sr.sizeDelta = new Vector2(IconSize * 1.25f, 18f);
        var spotImg = spot.GetComponent<Image>();
        spotImg.color = new Color(qc.r, qc.g, qc.b, 0.4f);
        spotImg.raycastTarget = false;
    }

    static void BuildName(Transform parent, string text, Rarity rarity, float iconY)
    {
        var back = new GameObject("NameBack", typeof(RectTransform), typeof(Image));
        back.transform.SetParent(parent, false);
        var br = back.transform as RectTransform;
        br.anchorMin = br.anchorMax = new Vector2(0.5f, 0.5f);
        br.pivot = new Vector2(0.5f, 0.5f);
        br.anchoredPosition = new Vector2(0f, iconY - IconSize * 0.5f - NameGap - NameH * 0.5f);
        br.sizeDelta = new Vector2(NameW, NameH);
        var backImg = back.GetComponent<Image>();
        backImg.color = new Color(0f, 0f, 0f, 0.72f);
        backImg.raycastTarget = false;

        var label = new GameObject("NameText", typeof(RectTransform), typeof(Text));
        label.transform.SetParent(back.transform, false);
        Stretch(label.transform as RectTransform);
        var txt = label.GetComponent<Text>();
        txt.font = GameFonts.GetChinese();
        txt.fontSize = 17;
        txt.fontStyle = FontStyle.Bold;
        txt.color = RarityPalette.Get(rarity);
        txt.alignment = TextAnchor.MiddleCenter;
        txt.horizontalOverflow = HorizontalWrapMode.Overflow;
        txt.raycastTarget = false;
        txt.text = text;
    }

    static void Stretch(RectTransform rt)
    {
        if (rt == null) return;
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;
    }
}
