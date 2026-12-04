using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 【2026-12-04 主人拍板】Newstage 模糊背景（AdventureUI partial）：
/// <para>在 Newstage 节点最底层铺一张「选中章横图 cover 放大 + 模糊/去饱和/压暗」的背景，
/// 切章时新旧交叉渐变 0.45s 不瞬切（渐变本体在 NewStageBackdrop.cs）。</para>
/// <para>节点运行时创建（BackdropRoot 挂 RectMask2D 裁超宽），prefab 不动；
/// 数据入口只有 RefreshNewStage 里的 EnsureNewStageBackdrop() 一处，选中章一变就会刷到。</para>
/// </summary>
public partial class AdventureUI
{
    /// <summary>上一次喂给背景的章号（0=还没喂过 → 首帧瞬时显示不播渐变）。</summary>
    int _newStageBackdropChapter;

    /// <summary>共享模糊材质（一个就够：参数固定，换图是每层 Image 各自的 sprite）。</summary>
    static Material _newStageBlurMat;

    internal static Material NewStageBlurMaterial
    {
        get
        {
            if (_newStageBlurMat == null)
            {
                var sh = Shader.Find("PixelTown/UI/BlurBackdrop");
                if (sh == null)
                {
                    // 项目口径：缺资源报错不兜底。材质为 null 时 Image 会以原图直出（无模糊），
                    // 且 NewStageBackdrop.CreateLayer 里还有一条 LogError，能立刻看见。
                    Debug.LogError("[AdventureUI] 缺 Shader PixelTown/UI/BlurBackdrop（Assets/Shaders/UIBlurBackdrop.shader），模糊背景不可用");
                    return null;
                }
                var m = new Material(sh) { hideFlags = HideFlags.HideAndDontSave };
                m.SetFloat("_Radius", 3f);     // 源图 387x97 放大 3~4 倍显示，±6 texel 取样 ≈ 屏幕 24~48px 模糊
                m.SetFloat("_Desat", 0.45f);   // 去饱和，不抢前景
                m.SetFloat("_Darken", 0.55f);  // 压暗，保证行/文字可读
                _newStageBlurMat = m;
            }
            return _newStageBlurMat;
        }
    }

    /// <summary>
    /// 幂等创建/刷新模糊背景。在 RefreshNewStage 尾部调用（选中章与 8 张图都已就位）。
    /// 首刷瞬时显示；之后章号变了走 0.45s 交叉渐变，章号没变只重算 cover 不重播。
    /// </summary>
    void EnsureNewStageBackdrop()
    {
        var stage = transform.Find("RightContent/" + NewStageNodeName);
        if (stage == null) return;

        var root = stage.Find("BackdropRoot");
        if (root == null)
        {
            var go = new GameObject("BackdropRoot", typeof(RectTransform), typeof(RectMask2D), typeof(NewStageBackdrop));
            var rt = (RectTransform)go.transform;
            rt.SetParent(stage, false);
            rt.SetAsFirstSibling();
            // 【16:5x 修复「背景没显示」】SetAsFirstSibling 会排到 Newstage 自带底图 di (1) 的
            // 前面（先画=垫底），整块被底图盖住 = 主人看到「跟没变一样」。垫底要垫在 di 之上：
            // 把 di 找出来，排到它后面一格（di 不存在则维持第 0 位）。
            var ownBg = stage.Find("di (1)") ?? stage.Find("di");
            if (ownBg != null) rt.SetSiblingIndex(ownBg.GetSiblingIndex() + 1);
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
            root = rt;
        }

        var bd = root.GetComponent<NewStageBackdrop>();
        if (bd == null)
        {
            Debug.LogError("[AdventureUI] Newstage/BackdropRoot 缺 NewStageBackdrop 组件，模糊背景不可用");
            return;
        }

        bool instant = _newStageBackdropChapter == 0;
        int ch = _selectedChapter;
        Sprite sp = ch >= 1 && ch <= 8 && _newStageSprites != null ? _newStageSprites[ch - 1] : null;
        if (sp == null)
        {
            // 图缺失在 RefreshNewStage 加载处已 LogError 过，这里不再重复刷屏
            _newStageBackdropChapter = ch;
            return;
        }
        bd.SetSprite(sp, instant);
        _newStageBackdropChapter = ch;
    }
}
