using UnityEngine;

/// <summary>
/// 格子地图「不是打仗的那些格」的统一告知弹窗：事件图标放弹窗中间偏上 + 事件名 + 一句说明。
/// <para>· 分工（主人 2026-12-02 拍板）：**能打的格（普通战斗 / 精英 / Boss）走战斗确认弹窗**，
///   其余格（商店 / 休息 / 随机事件 / 宝箱 / 传送 / 侵蚀 / 任务节点）统一走这里，一套外观，玩家不用重新认。</para>
/// <para>· 弹窗本体一律复用 <see cref="StaminaConfirmPopup.ShowNotice"/>（真模态、单按钮），
///   图标走它自带的 ShowNotice(icon) 重载，**不新造弹窗、不新造预制体**。</para>
/// <para>· 文案是 C# 常量（项目约定：叙事文案不落表）。改词只改这里。</para>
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
                return true;
            default:
                return false;
        }
    }

    /// <summary>弹窗标题 = 这格是什么。</summary>
    public static string TitleOf(GridCellKind kind)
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
            default:                   return "";
        }
    }

    /// <summary>弹窗正文 = 一句话说明（有趣、口语，不写说明书）。</summary>
    public static string BodyOf(GridCellKind kind)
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
            default:
                return "";
        }
    }

    /// <summary>弹窗里那个图标：直接用地图上这一格用的事件图，玩家一眼对得上。</summary>
    public static void Show(GridCellKind kind, Sprite icon)
    {
        StaminaConfirmPopup.ShowNotice(TitleOf(kind), BodyOf(kind), "知道了", null, icon);
    }
}
