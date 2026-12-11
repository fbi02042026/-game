#if UNITY_EDITOR
using UnityEngine;
using UnityEngine.UI;
using UnityEditor;
using System.IO;

/// <summary>
/// 装备洗练弹窗预制体生成器（2026-12-11 主人「我要预制体」；银橙AI 出规格 + 落地）。
///
/// 菜单：Tools/UI/生成装备洗练弹窗预制体
/// 一键生成 Assets/Resources/Prefabs/UI/EquipRefinePopup.prefab。
///
/// 🔴 关键口径（对齐 AGENTS.md §2.3 / 2026-10-23 拍板）：
///   本项目 UI 美术的 .meta guid 全是 56 字符（团结自有标识），这类图 **拖进 prefab 后 m_Sprite 不落盘**。
///   所以本生成器 **不把任何 sprite 写进 prefab**（Image.sprite 全部留空），
///   所有图由 <see cref="EquipRefineUIBinder"/> 在 Awake 时按 Resources 路径加载并赋值。
///   这是项目现行唯一可靠做法（与 BattleUI_New / DailyLoginFull 里 0 个 sprite guid 引用一致）。
///
/// 节点层级（必须与 EquipRefineUIBinder 的查找路径完全一致，改一处必改另一处）：
///   EquipRefinePopup (root: Canvas + CanvasScaler + GraphicRaycaster + EquipRefineUIBinder)
///   ├─ Dim                       全屏半透明黑（点击关闭由 Binder 挂）
///   └─ Box                       640×900 弹窗主体（RectTransform 占位，背景图由 Binder 按路径铺）
///      ├─ Header                 标题横幅占位（Binder 赋 通用窗体标头1）
///      │  └─ Title               文字「装备洗练」
///      ├─ BtnClose               关闭按钮（Binder 赋 关闭.png）
///      ├─ EquipSlot              装备位 100×100（Binder 赋 装备底 + 装备 icon）
///      ├─ AttrList               属性列表容器（Binder 按词条数生成行，运行时建）
///      ├─ CostBar                消耗条占位（Binder 赋底图 + 货币图标）
///      │  ├─ CostIcon            钻石图标（Binder 赋 icon_diamond_blue）
///      │  ├─ CostNum             文字「x1」
///      │  ├─ GoldIcon            金币图标（Binder 赋 icon_gold）
///      │  └─ GoldNum             文字「x1000」
///      ├─ BtnCancel              取消按钮（Binder 赋 取消按钮.png）
///      └─ BtnRefine              洗练按钮（Binder 赋 确定按钮.png）
///
/// 🔴 一次性脚手架（铁律 22）：预制体一旦被主人手工调整过，禁止再跑本菜单覆盖。
/// </summary>
public class EquipRefinePopupPrefabBuilder
{
    public const string PrefabPath = "Assets/Resources/Prefabs/UI/EquipRefinePopup.prefab";
    const int SORT_ORDER = 900;   // GameConfig.UiSort.TownPopup，运行时 ApplyPopup 会再套一次

    const float BOX_W = 640f;
    const float BOX_H = 900f;

    [MenuItem("Tools/UI/生成装备洗练弹窗预制体")]
    public static void Generate()
    {
        if (File.Exists(PrefabPath))
        {
            bool yes = EditorUtility.DisplayDialog("已存在预制体",
                "EquipRefinePopup.prefab 已存在。\n\n再跑本菜单会 **整棵子树重建**，主人手工摆过的排版会丢失。\n\n确认要覆盖重建吗？",
                "覆盖重建", "取消");
            if (!yes) return;
        }

        EnsureFolders();
        bool existed = File.Exists(PrefabPath);

        GameObject root = existed
            ? PrefabUtility.LoadPrefabContents(PrefabPath)
            : new GameObject("EquipRefinePopup",
                typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));

        // 增量口径：清掉旧子树重建（本生成器只服务首次落地 / 明确覆盖）
        for (int i = root.transform.childCount - 1; i >= 0; i--)
            Object.DestroyImmediate(root.transform.GetChild(i).gameObject);

        Build(root);

        PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
        if (existed) PrefabUtility.UnloadPrefabContents(root);
        else Object.DestroyImmediate(root);

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();

        Debug.Log("[EquipRefinePopupPrefabBuilder] 装备洗练弹窗预制体已生成：" + PrefabPath
                  + (existed ? "（覆盖重建）" : "（首次创建）")
                  + "。所有图片由 EquipRefineUIBinder 运行时按路径加载。");
        EditorUtility.DisplayDialog("生成完成",
            "装备洗练弹窗预制体已生成！\n\n路径：" + PrefabPath
            + "\n\n节点名已与 EquipRefineUIBinder 对齐。\n图全部由 Binder 按 Resources 路径加载（不写进 prefab）。", "确定");
    }

    static void Build(GameObject root)
    {
        // ---- 根 Canvas ----
        var canvas = root.GetComponent<Canvas>();
        if (canvas == null) canvas = root.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceCamera;
        canvas.overrideSorting = true;
        canvas.sortingOrder = SORT_ORDER;
        var scaler = root.GetComponent<CanvasScaler>();
        if (scaler == null) scaler = root.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        scaler.referenceResolution = new Vector2(GameConfig.DESIGN_WIDTH, GameConfig.DESIGN_HEIGHT);
        scaler.matchWidthOrHeight = 1f;
        if (root.GetComponent<GraphicRaycaster>() == null) root.AddComponent<GraphicRaycaster>();
        if (root.GetComponent<EquipRefineUIBinder>() == null) root.AddComponent<EquipRefineUIBinder>();
        Stretch(root.transform as RectTransform);

        // ---- Dim ----
        var dim = Img(root.transform, "Dim", false);
        dim.color = new Color(0f, 0f, 0f, 0.65f);
        Stretch(dim.rectTransform);

        // ---- Box ----
        var box = Img(root.transform, "Box", false);
        Anch(box.rectTransform, V(0.5f, 0.5f), V(0.5f, 0.5f), V(0.5f, 0.5f), Vector2.zero, new Vector2(BOX_W, BOX_H));

        // ---- Header 横幅（顶部）----
        var header = Img(box.transform, "Header", false);
        Anch(header.rectTransform, V(0.5f, 1f), V(0.5f, 1f), V(0.5f, 1f), new Vector2(0f, -24f), new Vector2(560f, 96f));
        var title = Txt(header.transform, "Title", "装备洗练", 48, new Color(1f, 0.96f, 0.85f));
        Stretch(title.rectTransform);

        // ---- BtnClose ----
        var close = Img(box.transform, "BtnClose", false);
        Anch(close.rectTransform, V(1f, 1f), V(1f, 1f), V(1f, 1f), new Vector2(-16f, -16f), new Vector2(48f, 48f));
        var closeBtn = close.gameObject.AddComponent<Button>();
        closeBtn.targetGraphic = close;

        // ---- EquipSlot ----
        var slot = Img(box.transform, "EquipSlot", false);
        Anch(slot.rectTransform, V(0.5f, 1f), V(0.5f, 1f), V(0.5f, 1f), new Vector2(0f, -150f), new Vector2(108f, 108f));

        // ---- AttrList（运行时按词条数建行）----
        var listGo = new GameObject("AttrList", typeof(RectTransform));
        listGo.transform.SetParent(box.transform, false);
        Anch(listGo.transform as RectTransform, V(0.5f, 1f), V(0.5f, 1f), V(0.5f, 1f),
             new Vector2(0f, -290f), new Vector2(540f, 360f));

        // ---- CostBar ----
        var costBar = Img(box.transform, "CostBar", false);
        Anch(costBar.rectTransform, V(0.5f, 0f), V(0.5f, 0f), V(0.5f, 0f), new Vector2(0f, 150f), new Vector2(540f, 72f));
        var costIcon = Img(costBar.transform, "CostIcon", false);
        Anch(costIcon.rectTransform, V(0.5f, 0.5f), V(0.5f, 0.5f), V(0.5f, 0.5f), new Vector2(-150f, 0f), new Vector2(44f, 44f));
        var costNum = Txt(costBar.transform, "CostNum", "x1", 24, new Color(1f, 1f, 1f));
        Anch(costNum.rectTransform, V(0.5f, 0.5f), V(0.5f, 0.5f), V(0.5f, 0.5f), new Vector2(-108f, 0f), new Vector2(80f, 40f));
        var goldIcon = Img(costBar.transform, "GoldIcon", false);
        Anch(goldIcon.rectTransform, V(0.5f, 0.5f), V(0.5f, 0.5f), V(0.5f, 0.5f), new Vector2(60f, 0f), new Vector2(44f, 44f));
        var goldNum = Txt(costBar.transform, "GoldNum", "x1000", 24, new Color(1f, 1f, 1f));
        Anch(goldNum.rectTransform, V(0.5f, 0.5f), V(0.5f, 0.5f), V(0.5f, 0.5f), new Vector2(130f, 0f), new Vector2(120f, 40f));

        // ---- 底部双按钮 ----
        MakeButton(box.transform, "BtnCancel", new Vector2(-140f, 56f), "取消", 220f);
        MakeButton(box.transform, "BtnRefine", new Vector2(140f, 56f), "洗练", 260f);

        GameFonts.ApplyToHierarchy(root.transform);
    }

    static void MakeButton(Transform box, string name, Vector2 pos, string caption, float w)
    {
        var img = Img(box, name, false);
        Anch(img.rectTransform, V(0.5f, 0f), V(0.5f, 0f), V(0.5f, 0f), pos, new Vector2(w, 96f));
        var btn = img.gameObject.AddComponent<Button>();
        btn.targetGraphic = img;
        var label = Txt(img.transform, "Label", caption, 36, new Color(1f, 1f, 1f));
        Stretch(label.rectTransform);
    }

    // ---- 小工具：图片一律留空 sprite，由 Binder 运行时按路径加载 ----
    static Image Img(Transform parent, string name, bool sliced)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        go.transform.SetParent(parent, false);
        var img = go.GetComponent<Image>();
        img.color = Color.white;
        img.raycastTarget = true;
        return img;
    }

    static Text Txt(Transform parent, string name, string content, int size, Color color)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Text));
        go.transform.SetParent(parent, false);
        var t = go.GetComponent<Text>();
        t.text = content;
        t.fontSize = size;
        t.color = color;
        t.alignment = TextAnchor.MiddleCenter;
        t.raycastTarget = false;
        t.horizontalOverflow = HorizontalWrapMode.Wrap;
        t.verticalOverflow = VerticalWrapMode.Overflow;
        t.font = GameFonts.GetChinese();
        return t;
    }

    static Vector2 V(float x, float y) => new Vector2(x, y);

    static void Anch(RectTransform rt, Vector2 amin, Vector2 amax, Vector2 pivot, Vector2 pos, Vector2 size)
    {
        rt.anchorMin = amin;
        rt.anchorMax = amax;
        rt.pivot = pivot;
        rt.anchoredPosition = pos;
        rt.sizeDelta = size;
    }

    static void Stretch(RectTransform rt)
    {
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;
    }

    static void EnsureFolders()
    {
        if (!AssetDatabase.IsValidFolder("Assets/Resources/Prefabs/UI"))
        {
            if (!AssetDatabase.IsValidFolder("Assets/Resources/Prefabs"))
                AssetDatabase.CreateFolder("Assets/Resources", "Prefabs");
            AssetDatabase.CreateFolder("Assets/Resources/Prefabs", "UI");
        }
    }
}
#endif
