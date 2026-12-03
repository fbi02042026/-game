using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 详情弹窗右下角「同队另外两人」头像（2026-12-02 主人需求：佣兵队列里点开佣兵信息弹窗，
/// 右下角显示该佣兵所在小队的另外两名队友，已拥有=亮、未拥有=灰；玩家不算佣兵、不占小队位）。
/// <para>· 编队真源 = <see cref="MercSquadDefs"/>，本文件不抄名单；改队伍只改那一个文件。</para>
/// <para>· 节点全部运行时补建（不改 huodeyongbing 预制体、不新增美术文件）：
/// 底框复用项目现成出口 <see cref="GridIconFrame"/>，头像走 <see cref="MercPortraitSprites.GetHead"/>。</para>
/// <para>· 显隐只认入口：只有「详情态」显示；抽中弹窗 / 酒馆招募购买 / 阵亡复活一律收起（由 Fill 传参控制）。</para>
/// </summary>
public partial class MercObtainPopupUI : MonoBehaviour
{
    const string SquadRowNode = "SquadMates";
    const int SquadMateCount = 2;
    const float SquadMateSize = 68f;    // 含底框的外框边长
    const float SquadMateGap = 8f;      // 两个头像之间
    const float SquadMateInset = 12f;   // 头像相对底框每边的内缩
    const float SquadRowRight = 22f;    // 距 Panel 右边缘
    const float SquadRowBottom = 10f;   // 距 Panel 下边缘（按钮底沿在 -235，本行顶沿约 -247，留 12px）

    /// <summary>未拥有佣兵的头像压灰色（主人原话「未拥有就是灰的」；已拥有一律纯白）。</summary>
    static readonly Color SquadMateDim = new Color(0.42f, 0.42f, 0.42f, 1f);

    GameObject _squadRow;
    readonly Image[] _squadMates = new Image[SquadMateCount];
    readonly List<string> _squadBuffer = new List<string>();

    /// <summary>
    /// Bind 时调一次：在 Panel 右下角补建两个头像框（幂等；缺节点只报错，不兜底建第二份）。
    /// 几何一律按 Panel 600×650 的现成布局算 —— 底部按钮底沿 -235、Panel 底 -325，中间那条空带正好放下。
    /// </summary>
    void EnsureSquadMatesRow()
    {
        if (_squadRow != null || _root == null) return;
        var panel = _root.transform.Find("Panel") as RectTransform;
        if (panel == null)
        {
            Debug.LogError("[MercObtainPopup] 缺节点 Panel，同队队友头像挂不上（不兜底）");
            return;
        }

        var rowGo = new GameObject(SquadRowNode, typeof(RectTransform));
        rowGo.transform.SetParent(panel, false);
        var rowRt = (RectTransform)rowGo.transform;
        rowRt.anchorMin = rowRt.anchorMax = new Vector2(1f, 0f);   // 锚 Panel 右下角
        rowRt.pivot = new Vector2(1f, 0f);
        rowRt.sizeDelta = new Vector2(
            SquadMateSize * SquadMateCount + SquadMateGap * (SquadMateCount - 1), SquadMateSize);
        rowRt.anchoredPosition = new Vector2(-SquadRowRight, SquadRowBottom);

        for (int i = 0; i < SquadMateCount; i++)
        {
            var cell = new GameObject("Mate" + i, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            cell.transform.SetParent(rowGo.transform, false);
            var crt = (RectTransform)cell.transform;
            crt.anchorMin = crt.anchorMax = new Vector2(1f, 0f);
            crt.pivot = new Vector2(1f, 0f);
            crt.sizeDelta = new Vector2(SquadMateSize, SquadMateSize);
            crt.anchoredPosition = new Vector2(-i * (SquadMateSize + SquadMateGap), 0f);

            // 底框：米白圆角 + 深棕边（项目统一「图标垫底」出口，不新增美术）
            var frame = cell.GetComponent<Image>();
            frame.sprite = GridIconFrame.Sprite;
            // 68px 的小框走 Simple（整体等比缩小，圆角约 11px）；Sliced 的 23px 切边会把 4px 手绘边压掉一半
            frame.type = Image.Type.Simple;
            frame.color = Color.white;
            frame.raycastTarget = false;   // 不吃射线：点这块空白仍走 Dim 关窗

            var iconGo = new GameObject("Icon", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            iconGo.transform.SetParent(cell.transform, false);
            var irt = (RectTransform)iconGo.transform;
            irt.anchorMin = irt.anchorMax = new Vector2(0.5f, 0.5f);
            irt.pivot = new Vector2(0.5f, 0.5f);
            irt.anchoredPosition = Vector2.zero;
            irt.sizeDelta = new Vector2(SquadMateSize - SquadMateInset * 2f, SquadMateSize - SquadMateInset * 2f);

            var icon = iconGo.GetComponent<Image>();
            icon.preserveAspect = true;
            icon.raycastTarget = false;
            _squadMates[i] = icon;
        }

        rowGo.SetActive(false);
        _squadRow = rowGo;
    }

    /// <summary>
    /// Fill 末尾调：刷新右下角队友头像。
    /// <paramref name="show"/>=false（抽中 / 招募购买 / 阵亡复活）或该佣兵不在任何小队 → 整行收起。
    /// </summary>
    void ApplySquadMates(string hireId, bool show)
    {
        if (_squadRow == null) EnsureSquadMatesRow();
        if (_squadRow == null) return;   // 建不出来已在 Ensure 里报错

        _squadBuffer.Clear();
        if (show) MercSquadDefs.TeammatesOf(hireId, _squadBuffer);

        bool visible = _squadBuffer.Count > 0;
        _squadRow.SetActive(visible);
        if (!visible) return;

        var data = SaveSystem.Instance?.Data;
        for (int i = 0; i < _squadMates.Length; i++)
        {
            var icon = _squadMates[i];
            if (icon == null) continue;

            bool has = i < _squadBuffer.Count;
            icon.transform.parent.gameObject.SetActive(has);
            if (!has) continue;

            string mateId = _squadBuffer[i];
            var sp = MercPortraitSprites.GetHead(mateId);
            icon.sprite = sp;
            icon.enabled = sp != null;
            if (sp == null)
                Debug.LogError("[MercObtainPopup] 同队队友头像取图失败：hireId=" + mateId + "（不兜底）");

            // 主人口径：已拥有=亮，未拥有=灰
            bool owned = data != null && data.IsMercUnlocked(mateId);
            icon.color = owned ? Color.white : SquadMateDim;
        }
    }
}
