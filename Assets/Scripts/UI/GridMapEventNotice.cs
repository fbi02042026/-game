using UnityEngine;

/// <summary>
/// 格子地图「不是打仗的那些格」的统一告知弹窗：事件图标放弹窗中间偏上 + 事件名 + 一句说明。
/// <para>· 分工（主人 2026-12-02 拍板）：**能打的格（普通战斗 / 精英 / Boss）走战斗确认弹窗**，
///   其余格（商店 / 休息 / 随机事件 / 宝箱 / 传送 / 侵蚀 / 任务节点）统一走这里，一套外观，玩家不用重新认。</para>
/// <para>· 弹窗本体走「卷轴告知窗」新皮（<see cref="GridMapPopupUI.ShowScroll"/>，prefab 版，
///   2026-12-05 主人拍板替换原 StaminaConfirmPopup.ShowNotice），一套外观，玩家不用重新认。</para>
/// <para>🔴 2026-12-03 主人拍板「事件和剧情不要写死，以后只改数据就行」：
///   剧情点 / 随机事件的标题、正文、图标改由 <c>grid_map_event.csv</c>（<see cref="GridMapEventTable"/>）提供，
///   按格子的 contentId 取；表缺失 / 该格没绑内容时才回退到本文件按格子类型的默认文案（下面 Fallback* 段）。</para>
/// </summary>
public static class GridMapEventNotice
{
    /// <summary>这一格有没有"非战斗告知"；没有的返回 false（战斗/营地/赌格各自有专属弹窗）。</summary>
    public static bool Has(GridCellKind kind)
    {
        switch (kind)
        {
            case GridCellKind.Shop:
            case GridCellKind.Rest:
            case GridCellKind.Event:
            case GridCellKind.Chest:
            case GridCellKind.Portal:
            case GridCellKind.Corrupt:
            case GridCellKind.Story:
            case GridCellKind.SideQuest:
                return true;
            default:
                return false;
        }
    }

    /// <summary>弹窗标题 = 这格是什么。contentId > 0 时优先用表里的内容。</summary>
    public static string TitleOf(GridCellKind kind, int contentId = 0)
    {
        var def = GridMapEventTable.BySlot(contentId);
        if (def != null && !string.IsNullOrEmpty(def.title)) return def.title;
        return FallbackTitle(kind);
    }

    /// <summary>弹窗正文 = 一句话说明（有趣、口语，不写说明书）。contentId > 0 时优先用表里的内容。</summary>
    public static string BodyOf(GridCellKind kind, int contentId = 0)
    {
        var def = GridMapEventTable.BySlot(contentId);
        if (def != null && !string.IsNullOrEmpty(def.body)) return def.body;
        return FallbackBody(kind);
    }

    /// <summary>
    /// 表里给这一格配的图标名（UI/Art/格子地图/ 下，不含扩展名）；没配返回 null，
    /// 调用方回退到格子类型的默认图。图标也是数据，加新事件想换图只改表。
    /// </summary>
    public static string IconNameOf(int contentId)
    {
        var def = GridMapEventTable.BySlot(contentId);
        return def != null && !string.IsNullOrEmpty(def.icon) ? def.icon : null;
    }

    /// <summary>弹窗里那个图标：直接用地图上这一格用的事件图，玩家一眼对得上。</summary>
    public static void Show(GridCellKind kind, Sprite icon, int contentId = 0)
    {
        // 【2026-12-05 主人拍板】告知窗换「卷轴告知窗」新皮（GridMapPopupUI.ShowScroll，prefab 版）。
        GridMapPopupUI.ShowScroll(TitleOf(kind, contentId), BodyOf(kind, contentId), icon, null);
    }

    // ============================================================
    // 兜底文案（表缺失 / 该格没绑内容时用；改常用文案请改 grid_map_event.csv）
    // ============================================================

    static string FallbackTitle(GridCellKind kind)
    {
        switch (kind)
        {
            case GridCellKind.Shop:    return "流浪商人";
            case GridCellKind.Rest:    return "歇脚地";
            case GridCellKind.Event:   return "有动静";
            case GridCellKind.Chest:   return "一只箱子";
            case GridCellKind.Portal:  return "传送阵";
            case GridCellKind.Corrupt: return "侵蚀地";
            case GridCellKind.Story:   return "任务节点";
            case GridCellKind.SideQuest: return "支线任务";
            default:                   return "";
        }
    }

    static string FallbackBody(GridCellKind kind)
    {
        switch (kind)
        {
            case GridCellKind.Shop:
                return "摊车支在这儿，货摆得比人还精神。有金币就谈，没有也能白看一眼。";
            case GridCellKind.Rest:
                return "一块背风的石头，几根没烧完的柴。坐一会儿，喘口气再走。";
            case GridCellKind.Event:
                return "草丛那边一直在响。是宝还是坑，得走过去才知道。";
            case GridCellKind.Chest:
                return "锁扣烂得差不多了，掰一下就开。里面装了什么，打开才算。";
            case GridCellKind.Portal:
                return "阵纹还亮着。踩上去，就能在这片地里已经点亮过的阵眼之间来回跳。";
            case GridCellKind.Corrupt:
                return "地面发黑，踩久了会沾上麻烦。能绕就绕，绕不开就快点走。";
            case GridCellKind.Story:
                return "这一格和任务有关。抬头看一眼任务面板，别走过头。";
            case GridCellKind.SideQuest:
                return "这一格有一条支线。点开看看，做不做随你。";
            default:
                return "";
        }
    }
}
