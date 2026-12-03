using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 冒险页「Newstage」章节选择器（2026-12-02 主人新增 prefab 节点）。
/// <para>节点：RightContent/Newstage/{di (1), kuang, icon(Viewport/Content/1..8), TitleBar/ChapterTitle}。</para>
/// <para>唯一职责：8 个章节条的绑定、解锁灰态、选中高亮、点选落位；
/// 不碰关卡详情、不碰进本流程（进格子地图由 AdventureUI.GridMap.cs 负责）。</para>
/// <para>图片按路径加载：NewStage 目录 8 张图的 .meta 是 56 字符 guid（§2.3 口径：不修 guid，一律路径加载）；
/// 预制体里那 8 条 sprite 引用是空壳，加载失败 LogError 不兜底。</para>
/// </summary>
public partial class AdventureUI
{
    const string NewStageNodeName = "Newstage";
    const string NewStageSpriteDir = "UI/Art/Adventure/NewStage/";
    // 8 条图的中文名与章节号同源；不用表、不猜，缺图即报错。
    static readonly string[] NewStageSpriteNames =
    {
        "1森林", "2墓园", "3雨林", "4草原", "5海岸", "6洞穴", "7熔岩", "8冰川"
    };

    /// <summary>未解锁章节条的压灰系数（对齐活动横条 0.45 口径）。</summary>
    const float NewStageLockGray = 0.45f;
    /// <summary>已解锁但未选中：正常白；选中：暖色高亮（代码变色，不加新美术）。</summary>
    static readonly Color NewStageNormalColor = new Color(1f, 1f, 1f, 1f);
    static readonly Color NewStageSelectedColor = new Color(1f, 0.92f, 0.62f, 1f);

    readonly Image[] _newStageRows = new Image[8];
    Sprite[] _newStageSprites;
    bool _newStageWired;

    /// <summary>幂等绑定：从 prefab 层级找 8 条；缺节点 LogError 不静默。</summary>
    void BindNewStage()
    {
        if (_newStageWired) return;
        var stage = transform.Find("RightContent/" + NewStageNodeName);
        if (stage == null)
        {
            Debug.LogError("[AdventureUI] RightContent 下找不到 Newstage 节点，章节列表不可用");
            return;
        }
        var content = stage.Find("icon/Viewport/Content");
        if (content == null)
        {
            Debug.LogError("[AdventureUI] Newstage/icon/Viewport/Content 缺失，章节列表无法绑定");
            return;
        }
        for (int i = 0; i < 8; i++)
        {
            var row = content.Find((i + 1).ToString());
            if (row == null)
            {
                Debug.LogError("[AdventureUI] Newstage 章节条 " + (i + 1) + " 缺失");
                continue;
            }
            var img = row.GetComponent<Image>();
            if (img == null)
            {
                Debug.LogError("[AdventureUI] Newstage 章节条 " + (i + 1) + " 没有 Image");
                continue;
            }
            _newStageRows[i] = img;
        }
        // 8 条 prefab 没挂 Button：运行时补，改点击不改排版（与活动横条同口径）。
        for (int i = 0; i < 8; i++)
        {
            var img = _newStageRows[i];
            if (img == null) continue;
            var btn = img.GetComponent<Button>();
            if (btn == null) btn = img.gameObject.AddComponent<Button>();
            btn.targetGraphic = img;
            int chapter = i + 1;
            btn.onClick.RemoveAllListeners();
            btn.onClick.AddListener(() => OnNewStageChapterClicked(chapter));
        }
        _newStageWired = true;
    }

    /// <summary>进页/切模式时刷一次：图片按路径钉死 + 解锁灰态 + 选中高亮。</summary>
    void RefreshNewStage()
    {
        if (!_newStageWired) BindNewStage();
        var stage = transform.Find("RightContent/" + NewStageNodeName);
        if (stage != null)
        {
            stage.gameObject.SetActive(IsMainMode(_selectedMode));
            // 【2026-12-03】只留 Newstage 一套：旧「主线」下的三块全藏（节点不删，随时可恢复）——
            // 旧「关卡」列表（新流程走格子地图）、旧「TitleBar」（Newstage 自带章节标题）、
            // WorldMapBtn（主人要求先去掉的世界地图按钮）。
            // 刷新顺序：RefreshAll → RefreshChapterChrome(RefreshMapLayers 会开旧「主线」) → 本方法，故这里最后落位。
            var oldMain = transform.Find("RightContent/" + MainNodeName);
            if (oldMain != null)
            {
                var oldStages = oldMain.Find("关卡");
                if (oldStages != null) oldStages.gameObject.SetActive(false);
                var oldTitle = oldMain.Find("TitleBar");
                if (oldTitle != null) oldTitle.gameObject.SetActive(false);
                var worldMap = oldMain.Find("WorldMapBtn");
                if (worldMap != null) worldMap.gameObject.SetActive(false);
            }
        }

        if (_newStageSprites == null)
        {
            _newStageSprites = new Sprite[8];
            for (int i = 0; i < 8; i++)
            {
                var sp = Resources.Load<Sprite>(NewStageSpriteDir + NewStageSpriteNames[i]);
                if (sp == null)
                    Debug.LogError("[AdventureUI] NewStage 图片缺失：" + NewStageSpriteDir + NewStageSpriteNames[i]);
                _newStageSprites[i] = sp;
            }
        }

        var data = SaveSystem.Instance?.Data;
        bool useDiff = IsMainMode(_selectedMode) && _selectedDiff > 0;
        for (int i = 0; i < 8; i++)
        {
            var img = _newStageRows[i];
            if (img == null) continue;
            int chapter = i + 1;
            bool unlocked = useDiff
                ? ChapterRouteTable.CanEnterAtDiff(chapter, _selectedDiff, data)
                : ChapterRouteTable.CanEnter(chapter, data);
            bool selected = unlocked && chapter == _selectedChapter;

            if (_newStageSprites[i] != null) img.sprite = _newStageSprites[i];
            var c = selected ? NewStageSelectedColor : NewStageNormalColor;
            if (!unlocked)
            {
                c = new Color(c.r * NewStageLockGray, c.g * NewStageLockGray,
                              c.b * NewStageLockGray, 1f);
            }
            img.color = c;
            // Button 与灰态同源：锁住的章节点不动，且不误报「即将开放」。
            var btn = img.GetComponent<Button>();
            if (btn != null) btn.interactable = unlocked;
        }

        var title = stage != null ? stage.Find("TitleBar/ChapterTitle")?.GetComponent<Text>() : null;
        if (title != null)
            title.text = GameConfig.GetChapterTitleText(_selectedChapter);
    }

    void OnNewStageChapterClicked(int chapter)
    {
        var data = SaveSystem.Instance?.Data;
        bool ok = _selectedDiff > 0
            ? ChapterRouteTable.CanEnterAtDiff(chapter, _selectedDiff, data)
            : ChapterRouteTable.CanEnter(chapter, data);
        if (!ok)
        {
            Toast(_selectedDiff > 0 ? ChapterRouteTable.DiffChapterLockHint : "先通关上一章才开启");
            return;
        }
        if (_selectedChapter == chapter) return;
        _selectedChapter = chapter;
        RefreshAll();
    }
}
