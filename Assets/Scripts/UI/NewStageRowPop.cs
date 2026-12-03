using System.Collections;
using UnityEngine;
using UnityEngine.EventSystems;

/// <summary>
/// Newstage 章节条点击弹跳（2026-12-03 主人「选中章节给个提示/点击效果」）。
/// <para>只动自身 localScale：点一下放大→回落→轻微过冲→归位，弹一次；不改 color（选中暖色仍归
/// AdventureUI.NewStage.cs）、不改位置、不碰 prefab。</para>
/// <para>与全项目按压反馈互斥：同节点的 UiButtonPressFeedback 会被 Suppress 并移除——它是缩小+变暗，
/// 既盖掉本弹跳，也会压掉选中暖色；Suppress 名单还能阻止 canvas 收尾补扫时把它挂回来。</para>
/// </summary>
[DisallowMultipleComponent]
public sealed class NewStageRowPop : MonoBehaviour, IPointerClickHandler
{
    /// <summary>放大峰值系数。</summary>
    const float PopScale = 1.1f;
    /// <summary>回落过冲系数（小于 1，制造「弹」的手感）。</summary>
    const float Overshoot = 0.97f;
    const float UpTime = 0.06f;
    const float MidTime = 0.1f;
    const float BackTime = 0.08f;

    Vector3 _baseScale = Vector3.one;
    Coroutine _co;
    bool _animating;

    void Awake()
    {
        _baseScale = transform.localScale;
        // 同节点的全项目按压反馈是「缩小+变暗」，与本弹跳争 localScale，还会把选中暖色压暗 → 抑制并移除。
        UiButtonPressFeedback.Suppress(gameObject);
        var fb = GetComponent<UiButtonPressFeedback>();
        if (fb != null) Destroy(fb);
    }

    public void OnPointerClick(PointerEventData eventData)
    {
        // 拖列表松手时 EventSystem 也会派 click；与 OnNewStageChapterClicked 同口径，正在拖就不弹。
        var drag = GetComponentInParent<NewStageScrollDragState>();
        if (drag != null && drag.IsDraggingNow) return;
        if (_co != null) StopCoroutine(_co);
        _co = StartCoroutine(CoPop());
    }

    IEnumerator CoPop()
    {
        _animating = true;
        Vector3 baseScale = _baseScale;
        Vector3 peak = baseScale * PopScale;
        Vector3 dip = baseScale * Overshoot;

        float t = 0f;
        while (t < UpTime)
        {
            t += Time.unscaledDeltaTime;
            transform.localScale = Vector3.Lerp(baseScale, peak, Mathf.Clamp01(t / UpTime));
            yield return null;
        }
        t = 0f;
        while (t < MidTime)
        {
            t += Time.unscaledDeltaTime;
            transform.localScale = Vector3.Lerp(peak, dip, Mathf.Clamp01(t / MidTime));
            yield return null;
        }
        t = 0f;
        while (t < BackTime)
        {
            t += Time.unscaledDeltaTime;
            transform.localScale = Vector3.Lerp(dip, baseScale, Mathf.Clamp01(t / BackTime));
            yield return null;
        }

        transform.localScale = baseScale;
        _animating = false;
        _co = null;
    }

    void OnDisable()
    {
        if (_co != null) { StopCoroutine(_co); _co = null; }
        _animating = false;
        transform.localScale = _baseScale;
    }
}
