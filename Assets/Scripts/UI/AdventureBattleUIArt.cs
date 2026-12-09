using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// AdventureBattleUI 路径贴图（2026-12-08）。
/// 给 prefab 里 6 个新增节点按 Resources 路径加载 sprite。
/// 56 字符 guid 的图拖不进 prefab，m_Sprite 留空，由本脚本运行时贴。
/// 挂在 AdventureBattleUI.prefab 根节点上，与 IdleDriver 并列。
/// </summary>
public class AdventureBattleUIArt : MonoBehaviour
{
    static Sprite _chest;
    static Sprite _stageName;
    static Sprite _rift;
    static Sprite _event;
    static Sprite _map;
    static Sprite _nextStageBg;

    void Start()
    {
        ApplySprites();
    }

    void ApplySprites()
    {
        // ChestIcon — 宝箱
        var chestIcon = transform.Find("ChestIcon") as RectTransform;
        if (chestIcon != null)
        {
            var img = chestIcon.GetComponent<Image>();
            if (img != null)
            {
                img.sprite = LoadSprite("UI/Art/Adventure/宝箱/金箱关闭", ref _chest);
                if (img.sprite == null)
                    Debug.LogError("[AdventureBattleUIArt] 缺图: UI/Art/Adventure/宝箱/金箱关闭");
                img.preserveAspect = true;
            }
        }

        // StageName — 关卡名（文字节点，不贴图；代码填文字）
        var stageName = transform.Find("StageName") as RectTransform;
        if (stageName != null)
        {
            var txt = stageName.GetComponent<Text>();
            if (txt != null)
            {
                txt.text = "第一章";
            }
        }

        // RiftEntry — 无限裂隙
        var riftEntry = transform.Find("RiftEntry") as RectTransform;
        if (riftEntry != null)
        {
            var img = riftEntry.GetComponent<Image>();
            if (img != null)
            {
                img.sprite = LoadSprite("UI/Art/Adventure/冒险_0000s_0008_迷宫", ref _rift);
                if (img.sprite == null)
                    Debug.LogError("[AdventureBattleUIArt] 缺图: UI/Art/Adventure/冒险_0000s_0008_迷宫");
                img.preserveAspect = true;
            }
        }

        // EventEntry — 活动副本
        var eventEntry = transform.Find("EventEntry") as RectTransform;
        if (eventEntry != null)
        {
            var img = eventEntry.GetComponent<Image>();
            if (img != null)
            {
                img.sprite = LoadSprite("UI/Art/Adventure/冒险_0000s_0009_活动", ref _event);
                if (img.sprite == null)
                    Debug.LogError("[AdventureBattleUIArt] 缺图: UI/Art/Adventure/冒险_0000s_0009_活动");
                img.preserveAspect = true;
            }
        }

        // MapEntry — 格子地图
        var mapEntry = transform.Find("MapEntry") as RectTransform;
        if (mapEntry != null)
        {
            var img = mapEntry.GetComponent<Image>();
            if (img != null)
            {
                img.sprite = LoadSprite("UI/Art/Adventure/WorldMap", ref _map);
                if (img.sprite == null)
                    Debug.LogError("[AdventureBattleUIArt] 缺图: UI/Art/Adventure/WorldMap");
                img.preserveAspect = true;
            }
        }

        // NextStageBtn — 下一关（纯色底 + 文字）
        var nextStage = transform.Find("NextStageBtn") as RectTransform;
        if (nextStage != null)
        {
            var img = nextStage.GetComponent<Image>();
            if (img != null)
            {
                img.sprite = LoadSprite("UI/Art/Adventure/冒险_0000s_0005_开始冒险", ref _nextStageBg);
                if (img.sprite == null)
                {
                    // 纯色底兜底（不是资源兜底，是按钮底色）
                    img.color = new Color(0.8f, 0.6f, 0.2f, 1f);
                }
                img.preserveAspect = true;
            }
            var txt = nextStage.GetComponent<Text>();
            if (txt != null)
            {
                txt.text = "下一关";
            }
        }
    }

    static Sprite LoadSprite(string path, ref Sprite cache)
    {
        if (cache != null) return cache;
        cache = Resources.Load<Sprite>(path);
        return cache;
    }
}
