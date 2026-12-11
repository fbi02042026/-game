using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 考核执照弹窗 — 横向等级列表（LicenceUI 的 partial，单一职责：滑动列表 + 选中态边框）。
/// <para>预制体：GradeRow 上挂 ScrollRect，Viewport(RectMask2D) → Content 横向排列 E F D C B A S 七个 Grade。
/// 本文件不改预制体尺寸/排版，只做：按 LicenceSystem.Current 把 Content 滑到当前档，
/// 给当前档 Image 挂外描边材质球（其余档清掉），把 Pointer 箭头移到当前档下方。</para>
/// <para>缺节点 / 缺材质球一律 LogError，不兜底（AGENTS.md §4）。</para>
/// </summary>
public partial class LicenceUI
{
    const string GradeContentPath = "Panel/GradeRow/Viewport/Content";

    ScrollRect _strip;
    RectTransform _stripContent;
    RectTransform _stripPointer;
    Material _borderMat;

    /// <summary>绑滑动列表节点；从当前档 Grade 上取边框材质球（主人摆的，代码不造）。</summary>
    bool BindGradeStrip()
    {
        var row = Find<ScrollRect>("Panel/GradeRow");
        _stripContent = Find<RectTransform>(GradeContentPath);
        _stripPointer = Find<RectTransform>(GradeContentPath + "/Pointer");
        if (row == null || _stripContent == null || _stripPointer == null) return false;

        _strip = row;
        var first = Find<Image>(GradeContentPath + "/Grade" + DisplayOrder[0]);
        if (first == null) return false;
        _borderMat = first.material;   // 预制体已挂「btn11_外描边」，取其真值
        if (_borderMat == null)
            Debug.LogError("[Licence] 当前档徽章没有边框材质球（外描边），选中态不显示（不兜底）");
        return true;
    }

    /// <summary>选中档：边框材质只挂当前档，其余清空；Content 滑到该档；箭头跟随。</summary>
    /// <param name="tableIdx">LicenceDefs 表下标（0=F … 6=S），非展示序列索引。</param>
    void SelectGrade(int tableIdx)
    {
        if (_strip == null || _stripContent == null) return;
        tableIdx = Mathf.Clamp(tableIdx, 0, LicenceDefs.Count - 1);

        int displayIdx = FindGradeIndex(LicenceDefs.Of(tableIdx).Id);
        for (int i = 0; i < DisplayOrder.Length; i++)
        {
            var img = _gradeIcons[i];
            if (img == null) continue;
            bool isCur = i == displayIdx;
            img.material = isCur ? _borderMat : null;
            img.color = isCur ? Color.white : new Color(0.72f, 0.72f, 0.72f, 1f);
        }

        var target = _gradeIcons[displayIdx];
        if (target != null)
        {
            var p = target.rectTransform.anchoredPosition;
            _stripPointer.anchoredPosition = new Vector2(p.x - 2f, p.y - 48f);
        }
        // 先停惯性再定位：Refresh 重入（如允许点击切档）不会残留上次滑动速度
        _strip.velocity = Vector2.zero;
        // 【2026-12-11 主人「S 级划进来后就不用打了，不再滑动」】
        // 满 S（最高档）后不再滑动定位：S 已在最右，档位不再 +1，列表停住不动。
        if (tableIdx < LicenceDefs.Count - 1)
            _strip.horizontalNormalizedPosition = (float)tableIdx / (LicenceDefs.Count - 1);
    }
}
