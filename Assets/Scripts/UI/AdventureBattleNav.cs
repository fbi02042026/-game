using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 【2026-12-09 冒险界面就地起局】新冒险页入口按钮的点击路由。
/// 单一职责：只把「无限裂隙 / 每日副本 / 探索」三个按钮的点击，转成对 hub 的意图调用；
/// 不碰界面动画（AdventureBattleStateDriver）、不起局（AdventureBattleStarter）。
///
/// 挂在 BattleUI_New.prefab 根节点，三个按钮 Inspector 指定。
/// 模式索引与 AdventureUI.ModeNames 一致：0 主线 / 1 每日副本 / 2 无限裂隙 / 3 BOSS / 4 活动。
/// </summary>
public class AdventureBattleNav : MonoBehaviour
{
    [Header("左侧副本入口")]
    [SerializeField] Button _riftBtn;     // 无限裂隙 → 老冒险页 mode 2
    [SerializeField] Button _dailyBtn;    // 每日副本 → 老冒险页 mode 1

    [Header("右侧入口")]
    [SerializeField] Button _exploreBtn;  // 探索 → 格子地图

    const int ModeDaily = 1;
    const int ModeRift = 2;

    void Start()
    {
        Wire(_riftBtn, OnRift);
        Wire(_dailyBtn, OnDaily);
        Wire(_exploreBtn, OnExplore);
    }

    void OnDestroy()
    {
        Unwire(_riftBtn, OnRift);
        Unwire(_dailyBtn, OnDaily);
        Unwire(_exploreBtn, OnExplore);
    }

    static void Wire(Button btn, UnityEngine.Events.UnityAction action)
    {
        if (btn == null) return;
        btn.onClick.RemoveListener(action);
        btn.onClick.AddListener(action);
    }

    static void Unwire(Button btn, UnityEngine.Events.UnityAction action)
    {
        if (btn == null) return;
        btn.onClick.RemoveListener(action);
    }

    void OnRift() => OpenLegacyEntry(ModeRift);
    void OnDaily() => OpenLegacyEntry(ModeDaily);

    /// <summary>副本入口 → 让 hub 用老冒险页对应模式打开，返回按钮回新页。</summary>
    void OpenLegacyEntry(int mode)
    {
        var hub = TownHubController.Instance;
        if (hub == null)
        {
            Debug.LogError("[AdventureBattleNav] TownHubController 不存在，无法打开副本入口");
            return;
        }
        hub.OpenLegacyEntryMode(mode);
    }

    /// <summary>探索 → 格子地图（复用主线开图唯一入口 GridMapBattleSession.EnterChapter）。</summary>
    void OnExplore()
    {
        int chapter = ChapterRouteTable.CurrentChapterToAdvance(SaveSystem.Instance?.Data);
        if (chapter < 1) chapter = 1;

        if (GridMapBattleSession.CurrentRun != null) GridMapUI.Instance?.Hide();
        GridMapBattleSession.EnterChapter(chapter, unchecked(System.Environment.TickCount));
        Debug.Log($"[AdventureBattleNav] 探索 → 格子地图 章 {chapter}");
    }
}
