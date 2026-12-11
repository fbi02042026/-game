using UnityEngine;

/// <summary>
/// 冒险执照状态（2026-12-11 主人拍板：执照 = **考出来的**，不是等级给的）。
/// <para>单一职责：只回答「我现在是第几档、下一档能不能考、通过了怎么记」。
/// 不碰战斗、不碰 UI、不碰奖励发放（奖励由调用方在通过时发）。</para>
/// <para>【与等级的关系】彻底解耦。等级仍是属性成长的来源（每级 +1 倾向属性），
/// 但等级变化<b>不会</b>再触发任何执照变化 —— 上一版「升到 11 级自动变铁级」已作废。</para>
/// </summary>
public static class LicenceSystem
{
    /// <summary>当前执照下标（0=F … 6=S）。读存档，无存档回落 0。</summary>
    public static int Current
    {
        get
        {
            var data = SaveSystem.Instance?.Data;
            if (data == null) return 0;
            return Mathf.Clamp(data.playerLicence, 0, LicenceDefs.Count - 1);
        }
    }

    /// <summary>当前执照短名（名牌两处用），如「F级」。</summary>
    public static string Name => LicenceDefs.NameOf(Current);

    /// <summary>当前执照全称（角色页用），如「F 级冒险者」。</summary>
    public static string FullName => LicenceDefs.FullOf(Current);

    /// <summary>是否还有下一档可考（满 S 后为 false）。</summary>
    public static bool HasNext => Current < LicenceDefs.Count - 1;

    /// <summary>下一档下标（满档时返回当前档，配合 HasNext 判）。</summary>
    public static int NextIndex => Mathf.Min(Current + 1, LicenceDefs.Count - 1);

    /// <summary>下一档考核的标题，如「E级考核 · 老兵 · 格罗姆」；已满档返回空串。</summary>
    public static string NextExamTitle => HasNext ? LicenceDefs.ExamTitleOf(NextIndex) : "";

    /// <summary>
    /// 【战斗层未接】考核战是否已可打。当前恒 false —— 战斗生成（改 ChapterManager 波次/Boss）
    /// 属下一批施工；入口按本属性显示为「即将开放」，点了给提示，不做假按钮。
    /// 战斗接上后把这里改成 true 即可，UI 与数据都不用动。
    /// </summary>
    public static bool ExamReady => false;

    /// <summary>
    /// 考核通过：把执照记到 idx（只升不降，防御性 Mathf.Max）。
    /// 由考核战结算调用，调用前先确认 idx == Current + 1（只准考下一档）。
    /// </summary>
    public static bool Pass(int idx)
    {
        var data = SaveSystem.Instance?.Data;
        if (data == null)
        {
            Debug.LogError("[Licence] 存档未就绪，考核结果无法落盘（不兜底）");
            return false;
        }
        int target = Mathf.Clamp(idx, 0, LicenceDefs.Count - 1);
        if (target <= data.playerLicence) return false;   // 不重复升级、不许跳档
        data.playerLicence = target;
        SaveSystem.Instance?.Save();

        var e = LicenceDefs.Of(target);
        Debug.Log($"[Licence] 考核通过：{e.Name}（考官 {e.Examiner}，难度锚第 {e.Chapter} 章）");
        GlobalToastUI.Show($"执照升级 · {e.Name}　{e.Desc}", true);
        return true;
    }

    /// <summary>【清档硬规则】进程级 static 无状态可清，保留接口与 NewGameReset 对齐（执照读存档，清档即回落 F）。</summary>
    public static void ResetForNewGame()
    {
        // 执照状态全在存档里（playerLicence），清档后自然回落 0；此处无需动作，仅保留调用点。
    }
}
