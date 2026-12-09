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

        var rt = transform as RectTransform;
        if (rt != null)
            UICanvasSetup.EnsureRootStretch(rt);

        // 【2026-12-09 主人拍板「把 map 整个节点进行缩放，不要单独缩放背景；map 位置先不要调整，只改缩放」】
        // Background 节点的 sprite guid 断链（运行时是空图），启用+envelope 也没内容可渲染，故撤销那套改动。
        // 真正显示的是 map 节点（669×957，含 1/2/3/walk 关卡子节点）——整体等比放大铺满父容器，
        // 只改 localScale；anchoredPosition / pivot 一律不动，Background 保持 prefab 原样（禁用）。
        // 地图中心不在父容器正中（prefab y=170），纯放大要额外补这段纵向偏移才能盖住下边缘。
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
    /// 整体缩放 map 节点铺满父容器（只改 localScale，位置/pivot/Background 一律不动）。
    /// 地图中心带纵向偏移（prefab y=170），cover 时按「半高+偏移」算，保证上下都盖住。
    /// </summary>
    void ScaleMapToFill()
    {
        var map = transform.Find("map") as RectTransform;
        if (map == null)
        {
            Debug.LogError("[AdventureBattlePage] 缺少 map 节点，挂机页背景无法铺满");
            return;
        }

        var parent = map.parent as RectTransform;
        float pw = parent != null ? parent.rect.width : GameConfig.DESIGN_WIDTH;
        float ph = parent != null ? parent.rect.height : GameConfig.DESIGN_HEIGHT;
        if (pw < 1f) pw = GameConfig.DESIGN_WIDTH;
        if (ph < 1f) ph = GameConfig.DESIGN_HEIGHT;

        // map 自身 rect（不含 scale）= sizeDelta 669×957；子节点一起放大。
        Vector2 mapSize = map.rect.size;
        float mw = mapSize.x > 1f ? mapSize.x : 669f;
        float mh = mapSize.y > 1f ? mapSize.y : 957f;
        float offsetY = Mathf.Abs(map.anchoredPosition.y);

        float scaleX = pw / mw;
        float scaleY = (ph * 0.5f + offsetY) * 2f / mh;   // cover：把偏移算进覆盖高度
        float scale = Mathf.Max(scaleX, scaleY);
        map.localScale = new Vector3(scale, scale, 1f);
    }

    public void ShowPage()
    {
        EnsurePreloaded();
        gameObject.SetActive(true);
        transform.SetAsLastSibling();
        // 页面显形后再算一次 map 缩放：PreloadOnce 时父容器 rect 可能仍为 0（走兜底），
        // 此时 rect 已稳定，瘦屏逻辑高才能算准；只写 localScale，幂等。
        ScaleMapToFill();
        // 【2026-12-09 修「顶部资源条呢」】与老 AdventureUI.ShowPage 完全同源：
        // hall 取 GuildHallUI.Instance（大厅真源），不用 transform.parent（新页父链未必是大厅根）；
        // 并把顶条列模式设成钻石+体力（老冒险页口径）。顶条/底栏提到最上层，不被新页盖住。
        Transform hall = GuildHallUI.Instance != null
            ? GuildHallUI.Instance.transform
            : transform.parent;
        TownSharedChrome.RaiseSharedChrome(hall);
        ResourceStrip.SetMode(ResourceStrip.Mode.DiamondStamina);
    }

    public void HidePage()
    {
        if (!gameObject.activeSelf) return;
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
