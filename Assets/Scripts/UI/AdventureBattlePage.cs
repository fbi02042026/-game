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
        // 根 RT 用项目统一的 Stretch 规范（prefab 里存的是 scale=0 归一态，运行时展开）。
        var ownCanvas = GetComponent<Canvas>();
        if (ownCanvas != null)
            ownCanvas.enabled = false;
        var scaler = GetComponent<CanvasScaler>();
        if (scaler != null)
            scaler.enabled = false;
        var raycaster = GetComponent<GraphicRaycaster>();
        if (raycaster != null)
            raycaster.enabled = false;

        var rt = transform as RectTransform;
        if (rt != null)
            UICanvasSetup.EnsureRootStretch(rt);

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

    public void ShowPage()
    {
        EnsurePreloaded();
        gameObject.SetActive(true);
        transform.SetAsLastSibling();
        // 与老 AdventureUI.ShowPage 同口径：把主界面顶条/底栏提回最上层，别让新页盖住底栏。
        Transform hall = transform.parent;
        TownSharedChrome.RaiseSharedChrome(hall);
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
