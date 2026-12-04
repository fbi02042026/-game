using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 【2026-12-04 主人拍板】Newstage 模糊背景层：挂在 RightContent/Newstage/BackdropRoot 上。
/// <para>结构：BackdropRoot(stretch + RectMask2D，裁超出部分) / BackA + BackB（各带 CanvasGroup）。</para>
/// <para>职责：① 选中章横图按 cover 铺满（超宽裁掉，不失真）；② 切章时新旧两层交叉渐变 0.45s，
/// 不瞬切（主人明确要求「切换章节要有个渐变过程」）。</para>
/// <para>模糊/去饱和/压暗在 shader（PixelTown/UI/BlurBackdrop）里做，本组件只管换图与淡入淡出。</para>
/// <para>由 AdventureUI.NewStageBackdrop.cs（EnsureNewStageBackdrop）创建并喂数据；不接点击、不进存档。</para>
/// </summary>
[DisallowMultipleComponent]
public class NewStageBackdrop : MonoBehaviour
{
    /// <summary>交叉渐变时长（秒）。主人要求「有渐变过程」，0.45s 与吸附节奏接近，不拖沓。</summary>
    internal const float FadeDuration = 0.45f;

    Image _front;            // 当前可见层
    Image _back;             // 渐变时承载新图的那层
    CanvasGroup _frontCg;
    CanvasGroup _backCg;
    float _t = 1f;           // 渐变进度 0~1；>=1 表示已稳定
    bool _everSet;           // 是否刷过第一帧（首帧瞬时显示，之后才走渐变）

    void EnsureLayers()
    {
        if (_front != null) return;
        _front = CreateLayer("BackA");
        _back  = CreateLayer("BackB");
        _frontCg = _front.GetComponent<CanvasGroup>();
        _backCg  = _back.GetComponent<CanvasGroup>();
    }

    Image CreateLayer(string layerName)
    {
        var go = new GameObject(layerName, typeof(RectTransform), typeof(CanvasGroup), typeof(Image));
        var rt = (RectTransform)go.transform;
        rt.SetParent(transform, false);
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;
        var img = go.GetComponent<Image>();
        img.raycastTarget = false;   // 背景层不挡点击，行/焦点卡的 Button 才是点击入口
        img.material = AdventureUI.NewStageBlurMaterial;
        if (img.material == null)
            Debug.LogError("[NewStageBackdrop] 模糊材质缺失（Shader PixelTown/UI/BlurBackdrop 加载失败），背景将以原图直出");
        return img;
    }

    /// <summary>
    /// 刷背景图。首帧（instant=true）直接显示不播渐变；之后同图跳过、异图交叉渐变。
    /// </summary>
    public void SetSprite(Sprite sp, bool instant)
    {
        EnsureLayers();
        if (sp == null) return;

        if (!_everSet || instant)
        {
            _front.sprite = sp;
            ApplyCover(_front.rectTransform, sp);
            _frontCg.alpha = 1f;
            _backCg.alpha = 0f;
            _t = 1f;
            _everSet = true;
            return;
        }

        if (_front.sprite == sp)
        {
            // 同图：只重算 cover（换机/换分辨率后 rect 可能变过），不重播渐变
            ApplyCover(_front.rectTransform, sp);
            return;
        }

        // 切章：把新图放到背后那层，前层淡出、后层淡入，结束时角色互换
        (_front, _back) = (_back, _front);
        (_frontCg, _backCg) = (_backCg, _frontCg);
        _front.sprite = sp;
        ApplyCover(_front.rectTransform, sp);
        _t = 0f;
    }

    void Update()
    {
        if (_t >= 1f || _frontCg == null || _backCg == null) return;
        _t = Mathf.Min(1f, _t + Time.unscaledDeltaTime / FadeDuration);
        float e = Mathf.SmoothStep(0f, 1f, _t);
        _frontCg.alpha = e;
        _backCg.alpha = 1f - e;
    }

    /// <summary>cover 铺法：等比放大到盖满父矩形，超宽/超高部分由 RectMask2D 裁掉（不拉伸变形）。</summary>
    static void ApplyCover(RectTransform rt, Sprite sp)
    {
        var parent = (RectTransform)rt.parent;
        float pw = parent.rect.width, ph = parent.rect.height;
        float sw = sp.rect.width, sh = sp.rect.height;
        if (sw <= 1f || sh <= 1f || pw <= 0f || ph <= 0f) return;

        float s = Mathf.Max(pw / sw, ph / sh);
        rt.anchorMin = new Vector2(0.5f, 0.5f);
        rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.sizeDelta = new Vector2(sw * s, sh * s);
        rt.anchoredPosition = Vector2.zero;
    }
}
