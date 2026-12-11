using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 【2026-12-09 冒险界面战斗化】新冒险页适配层。
/// 挂在 BattleUI_New.prefab 根节点，实现 ITownPage 让 TownHubController 能把它当冒险页管理。
///
/// 职责（只做适配，不碰战斗逻辑）：
/// · PreloadOnce：把 prefab 自带的整屏 Canvas 降级为普通 UI 子树（底栏才露出来），根 RT 铺满。
/// · ShowPage/HidePage：轻量显隐，供 TownHub 切页调用。
/// · 回老页：OpenLegacy() 调 TownHubController.OpenLegacyAdventure()，由 Inspector 指定按钮触发。
///
/// 战斗逻辑仍由同根的 AdventureBattleStateDriver / IdleDriver / AdventureBattleStarter 负责。
/// </summary>
public class AdventureBattlePage : MonoBehaviour, ITownPage
{
    public MainNavTab Tab => MainNavTab.Adventure;

    [Header("回老页按钮（Inspector 指定；留空则代码里找同名节点）")]
    [SerializeField] Button _backToLegacyBtn;

    bool _preloaded;

    public void PreloadOnce()
    {
        if (_preloaded) return;

        // 自带 Canvas 降级为普通子节点：嵌进 GuildHallUI 主 Canvas，底栏 MainBottomNav 才能盖在上面可点。
        // 【2026-12-09 修「点冒险无反应」】必须 Destroy 而不是 enabled=false ——
        // 仅 disable 时挂在根 Canvas 下的 Graphic 仍归属这个禁用画布，整页不渲染；
        // 与老冒险页 ConfigureHostCanvasOnce 同一出口（TownPageCanvas.Configure 的 nested 分支真销毁画布）。
        // 根 RT 用项目统一的 Stretch 规范（prefab 里存的是 scale=0 归一态，运行时展开）。
        TownPageCanvas.Configure(gameObject, 5, stripCanvasWhenNested: true);
        // 【2026-12-10 层级优化】根 Canvas 销毁后，内部 override 嵌套 Canvas 仍会压过大厅底栏；
        // 统一压平为父 Canvas 普通层级，底栏靠 RaiseSharedChrome 的兄弟顺序自然在最上。
        TownPageCanvasGuard.FlattenNestedCanvases(gameObject);

        var rt = transform as RectTransform;
        if (rt != null)
            UICanvasSetup.EnsureRootStretch(rt);

        // 【2026-12-10 主人拍板(分辨率适配口径)】map 缩放随分辨率自适应：
        // 720×1280 → 1；1224×2770 → 1.3；中间按屏宽取中间值（见 ScaleMapToFill）。
        // 整个 battleNew 节点不缩放：根 RT 已铺满屏幕，与大厅顶栏/底栏是兄弟，节点缩放会双重缩放+错位。
        ScaleMapToFill();

        // 【2026-12-09 主人「顶部那个第一章 普通 去掉」】挂机态顶栏这两个标签是战斗 HUD 残留，
        // 挂机页用不到章节/难度信息，隐藏节点（不改 prefab、不删）。
        var topBar = transform.Find("TopBar");
        if (topBar != null)
        {
            var stageIcon = topBar.Find("StageIcon");
            if (stageIcon != null) stageIcon.gameObject.SetActive(false);
            var diffIcon = topBar.Find("DifficultyIcon");
            if (diffIcon != null) diffIcon.gameObject.SetActive(false);
        }

        if (_backToLegacyBtn == null)
        {
            var t = transform.Find("BackToLegacyBtn");
            if (t != null) _backToLegacyBtn = t.GetComponent<Button>();
        }
        if (_backToLegacyBtn != null)
        {
            _backToLegacyBtn.onClick.RemoveListener(OpenLegacy);
            _backToLegacyBtn.onClick.AddListener(OpenLegacy);
        }

        _preloaded = true;
        gameObject.SetActive(false);
    }

    /// <summary>
    /// map 缩放随分辨率自适应（2026-12-10 主人拍板口径，不再来回改）：
    /// · 720×1280（设计分辨率）→ localScale = 1（自然尺寸）；
    /// · 1224×2770 → localScale = 1.3（主人拍板的宽屏值）；
    /// · 中间分辨率按屏宽在 1 ~ 1.3 之间线性取中间值；窄于设计宽封底 1，宽于 936 封顶 1.3。
    /// 只写 localScale，幂等；位置/pivot/Background 一律不动。
    /// 之前 cover 口径（恒 1.338）换分辨率不变、自然尺寸口径（恒 1）宽屏太小，都作废。
    /// </summary>
    void ScaleMapToFill()
    {
        var map = transform.Find("map") as RectTransform;
        if (map == null)
        {
            Debug.LogError("[AdventureBattlePage] 缺少 map 节点，挂机页背景无法铺满");
            return;
        }

        // 主人两个锚点：720 宽 → 1；1224 宽 → 1.3。936 宽（=720×1.3）恰好取满 1.3。
        const float MapScaleDesign = 1f;   // 720×1280 设计分辨率
        const float MapScaleWide = 1.3f;   // 1224×2770 宽屏（主人拍板值）
        float t = (Screen.width - GameConfig.DESIGN_WIDTH) / (GameConfig.DESIGN_WIDTH * (MapScaleWide / MapScaleDesign - 1f));
        float scale = Mathf.Lerp(MapScaleDesign, MapScaleWide, Mathf.Clamp01(t));
        map.localScale = new Vector3(scale, scale, 1f);
    }

    public void ShowPage()
    {
        EnsurePreloaded();
        gameObject.SetActive(true);
        transform.SetAsLastSibling();
        // 【2026-12-10 分辨率适配】开页重算 map 缩放：Screen.width 运行时才准，幂等。
        ScaleMapToFill();
        // 【2026-12-11 主人手摆 changzhuzhuangbei 常驻装备栏】开页绑定 + 按当前职业刷装备
        //（局外真源 legacyEquipPool 带出件，回退职业起步套；幂等，缺节点只报一次错）。
        AdventureEquipBar.EnsureInPage(transform);
        // hall 取 GuildHallUI.Instance（大厅真源），不用 transform.parent（新页父链未必是大厅根）。
        Transform hall = GuildHallUI.Instance != null
            ? GuildHallUI.Instance.transform
            : transform.parent;
        TownSharedChrome.RaiseSharedChrome(hall);
        // 【2026-12-10 修「顶条没有资源条」】与 GridMapUI / CharacterUI.ResBar 同口径：
        // 整屏页必须把资源条「迁」进来（Show = SetParent + SetAsLastSibling + 世界对齐），
        // 只 SetMode 不迁 = 条留在大厅 TopBar，被整屏新页盖住（老冒险页不整屏盖顶条，故老页只 SetMode 就行）。
        ResourceStrip.Show(transform, ResourceStrip.Mode.Adventure);
        // 【2026-12-10 诊断】运行时时打印舞台显示窗口：分辨 RawImage 宽度是否恢复、纹理是否挂上。
        var viewTf = transform.Find("IdleStageView");
        var view = viewTf != null ? viewTf.GetComponent<RawImage>() : null;
        if (view != null)
        {
            var vrt = view.rectTransform;
            Debug.Log("[AdventureBattlePage] 运行时 IdleStageView rect=" + vrt.rect.ToString() +
                " active=" + view.gameObject.activeInHierarchy +
                " tex=" + (view.texture != null ? view.texture.width + "x" + view.texture.height : "null"));
        }
    }

    public void HidePage()
    {
        if (!gameObject.activeSelf) return;
        // 【2026-12-10】与 Show 成对：条归还大厅 TopBar（内部 Home() 会 SetMode(Main) 还原四格）。
        ResourceStrip.Release();
        gameObject.SetActive(false);
    }

    void EnsurePreloaded()
    {
        if (!_preloaded) PreloadOnce();
    }

    /// <summary>回老冒险页（选章节/难度/副本）。由 Inspector 按钮或代码调用。</summary>
    public void OpenLegacy()
    {
        TownHubController hub = TownHubController.Instance;
        if (hub != null)
            hub.OpenLegacyAdventure();
    }
}
