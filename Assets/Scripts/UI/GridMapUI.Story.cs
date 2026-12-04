using System.Collections;
using UnityEngine;

/// <summary>
/// GridMapUI「章末剧情补播」分片（2026-12-04 任务触发 T4）：
/// 格子图打通 Boss 回城后，loading 遮罩收完播一次章末剧情（ChapterStoryBeats.TryPlayPostBoss）。
/// </summary>
public partial class GridMapUI
{
    /// <summary>
    /// 【2026-12-04 章末剧情补播】回城遮罩收完后调：起协程播本章 Boss 后剧情。
    /// StoryDirector 是 MonoBehaviour 单例，静态 session 不可直接起协程——经本 MonoBehaviour 起。
    /// </summary>
    public void PlayPostBossStory(int chapter)
    {
        StartCoroutine(PlayPostBossStoryRoutine(chapter));
    }

    IEnumerator PlayPostBossStoryRoutine(int chapter)
    {
        // 等一帧确保遮罩已销毁、UI 就绪
        yield return null;
        ChapterStoryBeats.TryPlayPostBoss(chapter, null);
    }
}
