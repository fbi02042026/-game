using System;
using System.Collections.Generic;

/// <summary>
/// 格子地图支线的两段短剧情（2026-12-06 拍板：支线要有剧情触发 / 按线索一步步走）。
/// <para>· 开场：点支线格播 2 拍，播完才弹带「前往」的线索卡——玩家先知道缘由，再知道去哪。</para>
/// <para>· 收尾：打赢守线索的怪、回图遮罩收完后播 1 拍，随后发奖 toast 已由结算侧发出。</para>
/// <para>🔴 走 StoryDirector + DialogueUI 现成出口，不新建剧情窗、不碰 prefab；</para>
/// <para>🔴 说话人只用「你」+ 旁白，不借前台小姐口吻（她的台词汇在 GlobalToastUI.Persona，别混）。</para>
/// </summary>
public static class GridMapSideQuestStory
{
    /// <summary>接到线索：字条 → 你。播完 onDone 接线索卡。</summary>
    public static void PlayClue(int chapter, Action onDone)
    {
        var beats = new List<StoryBeat>
        {
            StoryDirector.Narration(
                "石台上压着半张字条，露水把字泡得发糊。只剩一句还看得清：「东西让人拿走了，守着的还在这儿。」"),
            StoryDirector.Solo("你",
                "照字条说的，前头那头蹲着的家伙身上有线索。跟过去看看。",
                StoryPortraits.Player),
        };
        StoryDirector.Ensure().Play(beats, onDone, null, false, "支线 · 字条上的线索");
    }

    /// <summary>完成后收尾：同一场景续话（skipLocationReveal），不再弹一次地点黑幕。</summary>
    public static void PlayOutro(int chapter, Action onDone)
    {
        var beat = StoryDirector.Solo("你",
            "从它身上摸出来的东西，和字条对上了。这趟没白跑。",
            StoryPortraits.Player);
        beat.skipLocationReveal = true;
        StoryDirector.Ensure().Play(new List<StoryBeat> { beat }, onDone ?? (() => { }));
    }
}
