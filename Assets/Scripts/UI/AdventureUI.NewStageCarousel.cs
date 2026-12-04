using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 冒险页 Newstage 章节列表的「聚焦轮播」层（2026-12-04 主人拍板：把网页预览的交互效果接进项目）。
/// <para>【12-04 二次改版口径】① 缩放以「选中章」为锚：选中行恒为最大，按列表位置向上下每格约缩 7%
/// （第一章选中 → 第二章才开始缩），切换平滑过渡；</para>
/// <para>② 透明度按「距视口中心」算（滚动远近层次），选中行保底 0.85；</para>
/// <para>③ 三档状态：选中 = 暖金高亮 + 细金边框（预览同款 4 条细条，不用 Outline）；
/// 已解锁未选中 = 白 × 0.78；未解锁 = × 0.55 灰（预览口径）+锁；</para>
/// <para>④ 松手吸附（"哒哒"定位感）+ 点击定位；焦点卡显示居中章（图/名/状态/进度/提示）。</para>
/// <para>不碰：顶部资源条 / 左侧模式 Tab / 底部 DetailPanel / prefab 已下发节点（FocusCard/SelectHint 只绑定不改结构）。</para>
/// <para>回退：删掉本文件并还原 NewStage.cs / NewStageScroll.cs 的小改即回 12-03 静态滚动列表。</para>
/// </summary>
public partial class AdventureUI
{
    const string NewStageFocusNodeName = "FocusCard";
    /// <summary>列表上方「选择章节」提示文字节点（2026-12-04 已落进 prefab，只加这一个节点）。</summary>
    const string NewStageSelectHintNodeName = "SelectHint";
    /// <summary>焦点卡与标题 / 列表之间的留白（stage 局部像素）。</summary>
    const float NewStageFocusGap = 4f;
    /// <summary>列表节奏：视口一屏约放 5.2 条 → 内容必然超出视口，产生滚动余量（预览同比例）。</summary>
    const float NewStageRowsPerScreen = 5.2f;
    /// <summary>缩放分母：scale = 1 - (格数/14)，即每往外一格约缩 7%（主人「每格缩5%-10%」落在区间内）。</summary>
    internal const float NewStageZoomDenominator = 14f;
    /// <summary>缩放下钳（预览 0.60 口径）。</summary>
    internal const float NewStageZoomMin = 0.6f;
    /// <summary>透明度每格衰减量（预览 1-d/620 ≈ 每格 -11%）。</summary>
    internal const float NewStageAlphaPerPitch = 0.11f;
    /// <summary>透明度下钳（预览 0.62 口径）。</summary>
    internal const float NewStageAlphaMin = 0.62f;
    /// <summary>已解锁但未选中的压暗系数（预览 brightness 0.78 口径）。</summary>
    internal const float NewStageDimNoSel = 0.78f;
    /// <summary>【12-04 主人「太黑了看不到图」】未解锁行的亮度：预览 grayscale+brightness(0.55) 口径，
    /// 取代旧 0.78×0.45≈0.35 的双重压暗（图基本看不见）。</summary>
    internal const float NewStageLockBrightness = 0.55f;
    /// <summary>吸附"哒哒"音量（复用 ui_click 素材，比全局点击音 0.7 轻）。</summary>
    const float NewStageTickVolume = 0.4f;
    /// <summary>滚动速度低于该值（content 像素/秒）视为惯性结束，开始吸附。</summary>
    internal const float NewStageSnapVelocity = 40f;

    RectTransform _newStageFocus;
    Image _newStageFocusArt;
    Text _newStageFocusLabel;
    Text _newStageFocusState;
    /// <summary>焦点卡底条：通关进度（X/Y 动态）与「点击探索 ▸ / 先通关上一章」提示。</summary>
    Text _newStageFocusProgress;
    Text _newStageFocusGoHint;
    /// <summary>列表上方「选择章节」提示文字（prefab 节点，运行时只定位）。</summary>
    Text _newStageSelectHint;
    /// <summary>焦点卡的细金边框（预览同款，运行时补，常显）。</summary>
    RectTransform _newStageFocusBorder;
    NewStageSnapAgent _newStageSnap;
    AudioClip _newStageTickClip;
    bool _newStageCarouselWired;

    /// <summary>
    /// 焦点卡骨架（幂等）。【2026-12-04 主人授权改 prefab】骨架（FocusCard + SelectHint）已直接落进
    /// 预制体（只加这两个节点，Newstage 其余节点一个没动）——优先绑定预制节点；
    /// 整卡缺失（旧 prefab）才走运行时创建兜底；绑到了但缺部件只 LogError 不静默。
    /// </summary>
    void EnsureNewStageFocusCard()
    {
        if (_newStageFocus != null) return;
        var stage = transform.Find("RightContent/" + NewStageNodeName) as RectTransform;
        if (stage == null) return;

        var bound = stage.Find(NewStageFocusNodeName) as RectTransform;
        if (bound != null)
        {
            _newStageFocus = bound;
            // 【12-04 修复「边框显示不完整」】章节图画在 Art 子节点（上下黑条之间、保比例），
            // 不再铺满整卡被 TopBar 压住图自带边框的顶边；旧结构无 Art 回落卡本体。
            _newStageFocusArt = bound.Find("Art")?.GetComponent<Image>() ?? bound.GetComponent<Image>();
            var bar = bound.Find("TopBar");
            _newStageFocusLabel = bar != null ? bar.Find("NameText")?.GetComponent<Text>() : null;
            _newStageFocusState = bar != null ? bar.Find("StateText")?.GetComponent<Text>() : null;
            var bottomBar = bound.Find("BottomBar");
            _newStageFocusProgress = bottomBar != null ? bottomBar.Find("ProgressText")?.GetComponent<Text>() : null;
            _newStageFocusGoHint = bottomBar != null ? bottomBar.Find("GoHintText")?.GetComponent<Text>() : null;
            if (_newStageFocusArt == null || _newStageFocusLabel == null || _newStageFocusState == null
                || _newStageFocusProgress == null || _newStageFocusGoHint == null)
                Debug.LogError("[AdventureUI] Newstage/FocusCard 预制节点缺部件：需要 Image + TopBar(NameText/StateText) + BottomBar(ProgressText/GoHintText)");
            // 预览同款细金边框（主人 12-04「怎么都没有你预览上的边框」）：4 条细条拼成，prefab 不摆，运行时补。
            var boundBorder = bound.Find("Border") as RectTransform;
            _newStageFocusBorder = boundBorder != null ? boundBorder : BuildNewStageGoldBorder(bound, 3f);
            var hint = stage.Find(NewStageSelectHintNodeName);
            _newStageSelectHint = hint != null ? hint.GetComponent<Text>() : null;
            if (_newStageSelectHint == null)
                Debug.LogError("[AdventureUI] Newstage 缺 SelectHint 提示文字节点（prefab 已下发，别删）");
            return;
        }

        var baseText = stage.GetComponentInChildren<Text>(true);
        if (baseText == null || baseText.font == null)
        {
            Debug.LogError("[AdventureUI] Newstage 找不到可复用字体的 Text（ChapterTitle 缺失？），焦点卡无法建立");
            return;
        }

        var go = new GameObject(NewStageFocusNodeName, typeof(RectTransform), typeof(Image));
        var rt = (RectTransform)go.transform;
        rt.SetParent(stage, false);
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.pivot = new Vector2(0.5f, 0.5f);
        var icon = stage.Find("icon");
        rt.SetSiblingIndex(icon != null ? icon.GetSiblingIndex() : stage.childCount - 1);

        var art = go.GetComponent<Image>();
        art.raycastTarget = false;
        // Art 子节点：图限制在上下黑条之间、保比例，图自带的金色边框完整可见。
        var artGo = new GameObject("Art", typeof(RectTransform), typeof(Image));
        var artRt = (RectTransform)artGo.transform;
        artRt.SetParent(rt, false);
        artRt.anchorMin = Vector2.zero;
        artRt.anchorMax = Vector2.one;
        artRt.offsetMin = new Vector2(0f, 28f);
        artRt.offsetMax = new Vector2(0f, -32f);
        var artImg = artGo.GetComponent<Image>();
        artImg.raycastTarget = false;
        artImg.preserveAspect = true;
        BuildNewStageGoldBorder(rt, 3f);

        var barGo = new GameObject("TopBar", typeof(RectTransform), typeof(Image));
        var topBar = (RectTransform)barGo.transform;
        topBar.SetParent(rt, false);
        topBar.anchorMin = new Vector2(0f, 1f);
        topBar.anchorMax = new Vector2(1f, 1f);
        topBar.pivot = new Vector2(0.5f, 1f);
        topBar.sizeDelta = new Vector2(0f, 30f);
        topBar.anchoredPosition = Vector2.zero;
        var barImg = barGo.GetComponent<Image>();
        barImg.color = new Color(0.02f, 0.055f, 0.047f, 0.78f);
        barImg.raycastTarget = false;

        _newStageFocusLabel = CreateNewStageOverlayText(topBar, baseText.font, 20f,
            new Color(0.95f, 0.84f, 0.52f, 1f), TextAnchor.MiddleLeft,
            new Vector2(10f, 0f), new Vector2(-140f, 0f));
        _newStageFocusState = CreateNewStageRightText(topBar, baseText.font, 18f,
            new Color(0.81f, 0.88f, 0.77f, 1f), TextAnchor.MiddleRight);

        // 底条：通关进度 + 进入提示（与 prefab 版同构）。
        var bottomGo = new GameObject("BottomBar", typeof(RectTransform), typeof(Image));
        var bottom = (RectTransform)bottomGo.transform;
        bottom.SetParent(rt, false);
        bottom.anchorMin = new Vector2(0f, 0f);
        bottom.anchorMax = new Vector2(1f, 0f);
        bottom.pivot = new Vector2(0.5f, 0f);
        bottom.sizeDelta = new Vector2(0f, 26f);
        bottom.anchoredPosition = Vector2.zero;
        var bottomImg = bottomGo.GetComponent<Image>();
        bottomImg.color = new Color(0.02f, 0.055f, 0.047f, 0.68f);
        bottomImg.raycastTarget = false;
        _newStageFocusProgress = CreateNewStageOverlayText(bottom, baseText.font, 18f,
            new Color(0.84f, 0.89f, 0.80f, 1f), TextAnchor.MiddleLeft,
            new Vector2(10f, 0f), new Vector2(-140f, 0f));
        _newStageFocusGoHint = CreateNewStageRightText(bottom, baseText.font, 18f,
            new Color(0.94f, 0.81f, 0.48f, 1f), TextAnchor.MiddleRight);

        // 「选择章节」提示（旧 prefab 兜底路径也建，名字与 prefab 版一致）。
        var hintGo = new GameObject(NewStageSelectHintNodeName, typeof(RectTransform), typeof(Text));
        var hintRt = (RectTransform)hintGo.transform;
        hintRt.SetParent(stage, false);
        hintRt.anchorMin = hintRt.anchorMax = new Vector2(0.5f, 0.5f);
        hintRt.pivot = new Vector2(0.5f, 0.5f);
        hintRt.sizeDelta = new Vector2(354f, 24f);
        var hintText = hintGo.GetComponent<Text>();
        hintText.font = baseText.font;
        hintText.fontSize = 18;
        hintText.color = new Color(0.91f, 0.86f, 0.72f, 1f);
        hintText.alignment = TextAnchor.MiddleCenter;
        hintText.raycastTarget = false;
        _newStageSelectHint = hintText;

        _newStageFocus = rt;
        _newStageFocusArt = artImg;
    }

    /// <summary>焦点卡定位：贴标题下方，占框内高约 26%（预览比例），宽随 kuang 内缩 16。</summary>
    void LayoutNewStageFocusCard(float titleBottom, float kuangBottom)
    {
        if (_newStageFocus == null) return;
        var stage = (RectTransform)_newStageFocus.parent;
        var kuang = stage.Find("kuang") as RectTransform;
        float w = (kuang != null ? kuang.sizeDelta.x : 340f) - 16f;
        float frameH = titleBottom - kuangBottom;
        float focusH = Mathf.Clamp(frameH * 0.26f, 90f, 150f);
        float focusTop = titleBottom - NewStageFocusGap;
        _newStageFocus.sizeDelta = new Vector2(w, focusH);
        _newStageFocus.anchoredPosition = new Vector2(
            kuang != null ? kuang.anchoredPosition.x : _newStageFocus.anchoredPosition.x,
            focusTop - focusH * 0.5f);
        // 「选择章节」提示贴焦点卡下沿：EnsureNewStageScroll / FitNewStageRowsToFrame 按它的底沿收视口顶。
        if (_newStageSelectHint != null)
        {
            var hintRt = _newStageSelectHint.rectTransform;
            hintRt.sizeDelta = new Vector2(w, 24f);
            hintRt.anchoredPosition = new Vector2(
                kuang != null ? kuang.anchoredPosition.x : hintRt.anchoredPosition.x,
                focusTop - focusH - 2f - 12f);
        }
    }

    /// <summary>横向拉伸文字（左对齐信息条）。</summary>
    static Text CreateNewStageOverlayText(RectTransform parent, Font font, float size, Color color,
        TextAnchor align, Vector2 offMin, Vector2 offMax)
    {
        var go = new GameObject("Text", typeof(RectTransform), typeof(Text));
        var rt = (RectTransform)go.transform;
        rt.SetParent(parent, false);
        rt.anchorMin = new Vector2(0f, 0f);
        rt.anchorMax = new Vector2(1f, 1f);
        rt.offsetMin = offMin;
        rt.offsetMax = offMax;
        var t = go.GetComponent<Text>();
        t.font = font;
        t.fontSize = Mathf.RoundToInt(size);
        t.color = color;
        t.alignment = align;
        t.raycastTarget = false;
        return t;
    }

    /// <summary>右锚固定宽文字（状态角标）。</summary>
    static Text CreateNewStageRightText(RectTransform parent, Font font, float size, Color color, TextAnchor align)
    {
        var go = new GameObject("Text", typeof(RectTransform), typeof(Text));
        var rt = (RectTransform)go.transform;
        rt.SetParent(parent, false);
        rt.anchorMin = new Vector2(1f, 0f);
        rt.anchorMax = new Vector2(1f, 1f);
        rt.pivot = new Vector2(1f, 0.5f);
        rt.sizeDelta = new Vector2(130f, 0f);   // 【12-04】110→130：「已解锁 · 进入」7 字不裁
        rt.anchoredPosition = new Vector2(-10f, 0f);
        var t = go.GetComponent<Text>();
        t.font = font;
        t.fontSize = Mathf.RoundToInt(size);
        t.color = color;
        t.alignment = align;
        t.raycastTarget = false;
        return t;
    }

    /// <summary>
    /// 聚焦轮播层（幂等）：给 8 条补 CanvasGroup / 细金边框，并在视口上挂吸附代理。
    /// 首次接线时把 _selectedChapter 无动画对中。
    /// </summary>
    void EnsureNewStageCarousel()
    {
        if (_newStageScroll == null) return;
        var vp = _newStageScroll.viewport;
        if (vp == null) return;

        if (_newStageSnap == null)
        {
            int n = _newStageRows.Length;
            var rows = new RectTransform[n];
            var groups = new CanvasGroup[n];
            var imgs = new Image[n];
            var arts = new Image[n];
            var borders = new RectTransform[n];
            for (int i = 0; i < n; i++)
            {
                var img = _newStageRows[i];
                if (img == null) continue;
                rows[i] = (RectTransform)img.transform;
                imgs[i] = img;
                groups[i] = img.GetComponent<CanvasGroup>();
                if (groups[i] == null) groups[i] = img.gameObject.AddComponent<CanvasGroup>();
                // 【12-04 四轮】行 = 底图(行本体) + Art(章节图)：状态色（暖金/压暗/锁灰）画在 Art 上，
                // 底图保持 prefab 深色不变；旧结构（无 Art）回落到行本体。
                arts[i] = img.transform.Find("Art")?.GetComponent<Image>();
                if (arts[i] == null) arts[i] = img;
                // 【12-04 主人「没有你预览上的边框」】选中章的细金边框（旧 Outline 太淡弃用）。
                borders[i] = BuildNewStageGoldBorder(rows[i], 2.5f);
                borders[i].gameObject.SetActive(false);
            }
            _newStageSnap = vp.gameObject.AddComponent<NewStageSnapAgent>();
            _newStageSnap.Setup(this, _newStageScroll, rows, groups, imgs, arts, borders);
        }

        if (!_newStageCarouselWired)
        {
            _newStageCarouselWired = true;
            if (_newStageTickClip == null)
            {
                _newStageTickClip = Resources.Load<AudioClip>("Audio/SFX/ui_click");
                if (_newStageTickClip == null)
                    Debug.LogError("[AdventureUI] 缺少吸附音效素材：Resources/Audio/SFX/ui_click（不兜底不静默）");
            }
            // 【12-04 修复「没有变」】首刷时布局可能还没落定（Layout 组件本帧末才重排），
            // 立即 SnapNow 会拿垃圾几何把对中丢掉 → 列表停在顶部、看不到金色聚焦画面。
            // 改为延迟 3 帧再对中；延迟期内代理不做吸附/变色（避免拿无效几何乱摆）。
            _newStageSnap.RequestDeferredSnap(_selectedChapter, 3);
            OnNewStageCenterChanged(_selectedChapter);   // 焦点卡首刷（不播声）
            Debug.Log("[AdventureUI] 聚焦轮播已接管 Newstage 章节列表（当前章 " + _selectedChapter + "）");
        }
    }

    /// <summary>拖拽中标记（代理需要：拖动期间不吸附、不改焦点）。</summary>
    internal bool NewStageDragNow
    {
        get { return _newStageDrag != null && _newStageDrag.IsDraggingNow; }
    }

    /// <summary>章节 i（0 基）当前解锁态（RefreshNewStage 每刷重算，代理每帧读）。</summary>
    internal bool NewStageRowUnlocked(int index)
    {
        return _newStageUnlocked != null && index >= 0 && index < _newStageUnlocked.Length && _newStageUnlocked[index];
    }

    /// <summary>
    /// 当前选中章（0 基）。【12-04 主人口径「选中的是最大的，依次往上下缩小」】
    /// 聚焦缩放以此行为锚：选中行恒为 1.0，按列表位置向上下每格缩 1/14 —— 不再按视口中心算
    /// （第一章选中时它贴视口顶也能保持最大，从第二章才开始缩）。
    /// </summary>
    internal int NewStageSelectedIndex0 => _selectedChapter - 1;

    /// <summary>
    /// 预览同款细金边框（主人 12-04）：4 条 Image 细条拼成 Top/Bottom/Left/Right，
    /// 不新增美术、不用 Outline（描边在大图上几乎看不见）。返回边框根节点（铺满父级）。
    /// </summary>
    static RectTransform BuildNewStageGoldBorder(RectTransform parent, float thickness)
    {
        var root = new GameObject("Border", typeof(RectTransform));
        var rt = (RectTransform)root.transform;
        rt.SetParent(parent, false);
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;
        BuildBorderStrip(rt, "Top", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f),
            new Vector2(0f, thickness));
        BuildBorderStrip(rt, "Bottom", new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0.5f, 0f),
            new Vector2(0f, thickness));
        BuildBorderStrip(rt, "Left", new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(0f, 0.5f),
            new Vector2(thickness, 0f));
        BuildBorderStrip(rt, "Right", new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(1f, 0.5f),
            new Vector2(thickness, 0f));
        return rt;
    }

    /// <summary>边框单条：Image 细条，不收射线。</summary>
    static void BuildBorderStrip(RectTransform root, string name, Vector2 anchorMin, Vector2 anchorMax,
        Vector2 pivot, Vector2 sizeDelta)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Image));
        var rt = (RectTransform)go.transform;
        rt.SetParent(root, false);
        rt.anchorMin = anchorMin;
        rt.anchorMax = anchorMax;
        rt.pivot = pivot;
        rt.sizeDelta = sizeDelta;
        rt.anchoredPosition = Vector2.zero;
        var img = go.GetComponent<Image>();
        img.color = new Color(1f, 0.78f, 0.4f, 1f);
        img.raycastTarget = false;
    }

    /// <summary>吸附"哒哒"：复用 ui_click 素材，小音量；缺素材已建层时报过错，这里静默跳过不炸。</summary>
    internal void NewStageTick()
    {
        if (_newStageTickClip == null) return;
        GameAudio.PlaySfx(_newStageTickClip, NewStageTickVolume);
    }

    /// <summary>居中章节变化（滚动中实时）：焦点卡与章节标题跟随，不整页刷新。</summary>
    internal void OnNewStageCenterChanged(int chapter)
    {
        if (chapter < 1 || chapter > 8) return;
        if (_newStageFocusArt != null && _newStageSprites != null)
        {
            _newStageFocusArt.sprite = _newStageSprites[chapter - 1];
            _newStageFocusArt.color = Color.white;   // Art 子节点独立于底图，白色着色不被染暗
            _newStageFocusArt.preserveAspect = true; // 图 387×97，卡矩形略高，保比例完整显示自带边框
        }
        string mapName = GameConfig.GetChapterMapName(chapter);
        if (_newStageFocusLabel != null) _newStageFocusLabel.text = "第 " + chapter + " 章 · " + mapName;
        bool unlocked = NewStageRowUnlocked(chapter - 1);
        if (_newStageFocusState != null)
            _newStageFocusState.text = unlocked ? "已解锁 · 进入" : "未开放";
        if (_newStageFocusProgress != null)
        {
            int total = ActProgressionDefs.StageCountOf(chapter);
            int cleared = SaveSystem.Instance?.Data?.ClearedStageCountInChapter(chapter) ?? 0;
            _newStageFocusProgress.text = "通关进度 " + Mathf.Min(cleared, total) + "/" + total;
        }
        if (_newStageFocusGoHint != null)
            _newStageFocusGoHint.text = unlocked ? "点击探索 ▸" : "先通关上一章";
        var stage = transform.Find("RightContent/" + NewStageNodeName);
        var title = stage != null ? stage.Find("TitleBar/ChapterTitle") : null;
        var titleText = title != null ? title.GetComponent<Text>() : null;
        if (titleText != null) titleText.text = mapName;
    }
}

/// <summary>
/// 章节列表聚焦轮播代理：挂在 Newstage 滚动视口上（运行时组件，不写回 prefab）。
/// <para>【12-04 主人口径改版】① 缩放以「选中章」为锚（NewStageSelectedIndex0）：选中行恒为最大，
/// 按列表位置向上下每格缩 1/14（第一章选中 → 第二章才开始缩），切换时平滑过渡；</para>
/// <para>② 透明度仍按「距视口中心」算（滚动时的远近层次），选中行保底 0.85 不被淡没；</para>
/// <para>③ 三档色：选中 = 暖金；已解锁未选中 = 白 × 0.78；未解锁 = × 0.55 灰（预览口径，取代旧双重压暗）；
/// 选中且已解锁的行开细金边框；</para>
/// <para>④ 松手吸附 / 点击定位 / "哒哒" 不变。NewStageRowPop 弹跳期间让出 localScale。</para>
/// </summary>
public class NewStageSnapAgent : MonoBehaviour
{
    ScrollRect _scroll;
    RectTransform _content;
    RectTransform _vp;
    RectTransform[] _rows;
    CanvasGroup[] _groups;
    Image[] _imgs;      // 行本体（底图，prefab 深色，不再参与状态变色）
    Image[] _arts;      // 章节图（状态色画在这里：暖金 / 压暗 / 锁灰）
    RectTransform[] _borders;
    NewStageRowPop[] _pops;
    AdventureUI _owner;

    readonly Vector3[] _corners = new Vector3[4];
    float[] _dy;
    float[] _sortBuf;
    int _center = -1;
    int _settled = -1;
    int _clickTarget = -1;
    int _pendingSnap = -1;       // 【12-04 修复】延迟对中：等布局落定（倒数帧数）再 SnapNow
    int _pendingSnapFrames = -1;

    public void Setup(AdventureUI owner, ScrollRect scroll, RectTransform[] rows,
        CanvasGroup[] groups, Image[] imgs, Image[] arts, RectTransform[] borders)
    {
        _owner = owner;
        _scroll = scroll;
        _vp = scroll.viewport;
        _content = scroll.content;
        _rows = rows;
        _groups = groups;
        _imgs = imgs;
        _arts = arts;
        _borders = borders;
        int n = rows.Length;
        _dy = new float[n];
        _sortBuf = new float[n];
        _pops = new NewStageRowPop[n];
        for (int i = 0; i < n; i++)
            _pops[i] = rows[i] != null ? rows[i].GetComponent<NewStageRowPop>() : null;
    }

    /// <summary>点击某条：平滑滚到中心（点击已有全局点击音，这里只负责位移）。</summary>
    public void ScrollRowToCenter(int chapter)
    {
        _clickTarget = chapter - 1;
        if (_scroll != null) _scroll.StopMovement();
    }

    /// <summary>无动画直接把某章对中（进页首刷用，不播声不回调）。</summary>
    public void SnapNow(int chapter)
    {
        int i = chapter - 1;
        if (_content == null || _rows == null || i < 0 || i >= _rows.Length || _rows[i] == null) return;
        float dy = RowCenterY(_rows[i]);
        var p = _content.anchoredPosition;
        _content.anchoredPosition = new Vector2(p.x, ClampContentY(p.y - dy));
        _center = i;
        _settled = i;
        _clickTarget = -1;
    }

    /// <summary>【12-04 修复】延迟 frames 帧后再 SnapNow（等 Layout 落定，几何才有效）。</summary>
    public void RequestDeferredSnap(int chapter, int frames)
    {
        _pendingSnap = chapter - 1;
        _pendingSnapFrames = Mathf.Max(1, frames);
    }

    void LateUpdate()
    {
        if (_rows == null || _vp == null || _content == null || _owner == null) return;
        if (!_vp.gameObject.activeInHierarchy) return;

        // 【12-04 修复】延迟对中等待期：几何未落定，跳过缩放/吸附避免拿垃圾数据乱摆。
        if (_pendingSnap >= 0)
        {
            if (--_pendingSnapFrames <= 0)
            {
                SnapNow(_pendingSnap + 1);
                _pendingSnap = -1;
            }
            return;
        }

        int best = -1;
        float bestAbs = float.MaxValue;
        for (int i = 0; i < _rows.Length; i++)
        {
            if (_rows[i] == null) { _dy[i] = float.MaxValue; continue; }
            float dy = RowCenterY(_rows[i]);
            _dy[i] = dy;
            float a = Mathf.Abs(dy);
            if (a < bestAbs) { bestAbs = a; best = i; }
        }
        if (best < 0) return;

        float pitch = CurrentPitch();

        // 【12-04 主人口径】缩放/金框以「选中章」为锚：选中恒最大，向上下按列表距离依次缩小。
        int sel = _owner.NewStageSelectedIndex0;
        float lerpT = 1f - Mathf.Pow(0.85f, Time.unscaledDeltaTime * 60f);
        for (int i = 0; i < _rows.Length; i++)
        {
            var row = _rows[i];
            if (row == null) continue;
            bool popping = _pops[i] != null && _pops[i].IsAnimating;
            if (!popping)
            {
                float units = Mathf.Abs(i - sel);
                float target = Mathf.Clamp(1f - units / AdventureUI.NewStageZoomDenominator, AdventureUI.NewStageZoomMin, 1f);
                float s = Mathf.Lerp(row.localScale.x, target, lerpT);
                row.localScale = new Vector3(s, s, 1f);
            }
            // 透明度仍按视口远近（滚动的层次感）；选中行保底 0.85，不让它在边缘被淡没。
            float alpha = Mathf.Clamp(
                1f - (Mathf.Abs(_dy[i]) / Mathf.Max(1f, pitch)) * AdventureUI.NewStageAlphaPerPitch,
                AdventureUI.NewStageAlphaMin, 1f);
            bool unlocked = _owner.NewStageRowUnlocked(i);
            bool isSel = i == sel;
            if (isSel) alpha = Mathf.Max(alpha, 0.85f);
            if (_groups[i] != null) _groups[i].alpha = alpha;
            Color col = isSel
                ? AdventureUI.NewStageSelectedColor
                : new Color(AdventureUI.NewStageDimNoSel, AdventureUI.NewStageDimNoSel, AdventureUI.NewStageDimNoSel, 1f);
            if (!unlocked)
                col = new Color(col.r * AdventureUI.NewStageLockBrightness, col.g * AdventureUI.NewStageLockBrightness,
                                col.b * AdventureUI.NewStageLockBrightness, 1f);
            // 【12-04 四轮】状态色画在 Art（章节图）上，底图保持深色；旧结构 arts[i]=行本体回落。
            if (_arts[i] != null) _arts[i].color = col;
            // 【12-04 主人「当前选中的有个边框 其他的可以没有」】边框只跟选中走，不看解锁态。
            if (_borders[i] != null && _borders[i].gameObject.activeSelf != isSel)
                _borders[i].gameObject.SetActive(isSel);
        }

        if (best != _center)
        {
            _center = best;
            _owner.NewStageTick();
            _owner.OnNewStageCenterChanged(best + 1);
        }

        if (!_owner.NewStageDragNow && _clickTarget >= 0)
        {
            if (_clickTarget >= _rows.Length || _rows[_clickTarget] == null) { _clickTarget = -1; return; }
            float target = ClampContentY(_content.anchoredPosition.y - _dy[_clickTarget]);
            float t = 1f - Mathf.Pow(0.82f, Time.unscaledDeltaTime * 60f);
            float y = Mathf.Lerp(_content.anchoredPosition.y, target, t);
            _content.anchoredPosition = new Vector2(_content.anchoredPosition.x, y);
            if (Mathf.Abs(y - target) < 1.5f)
            {
                _content.anchoredPosition = new Vector2(_content.anchoredPosition.x, target);
                _clickTarget = -1;
                _scroll.StopMovement();
            }
            return;
        }

        if (!_owner.NewStageDragNow && _scroll.velocity.magnitude < AdventureUI.NewStageSnapVelocity)
        {
            float target = ClampContentY(_content.anchoredPosition.y - _dy[best]);
            float t = 1f - Mathf.Pow(0.75f, Time.unscaledDeltaTime * 60f);
            float y = Mathf.Lerp(_content.anchoredPosition.y, target, t);
            _content.anchoredPosition = new Vector2(_content.anchoredPosition.x, y);
            _scroll.StopMovement();
            // 【12-04 四轮主人口径】「下面只是滑动列表，点击一下才选中」：
            // 滚动停稳不再自动改选中（原 OnNewStageSnapSettled 已删），选中只由点击行触发。
        }
    }

    /// <summary>行中心在视口局部系的 y（视口中心 = 0）。</summary>
    float RowCenterY(RectTransform row)
    {
        row.GetWorldCorners(_corners);
        return _vp.InverseTransformPoint((_corners[0] + _corners[2]) * 0.5f).y;
    }

    /// <summary>相邻行距（用当前 dy 排序后的平均差；缩放不改 anchoredPosition，节奏稳定）。</summary>
    float CurrentPitch()
    {
        int n = 0;
        for (int i = 0; i < _rows.Length; i++)
            if (_rows[i] != null && _dy[i] != float.MaxValue) _sortBuf[n++] = _dy[i];
        if (n < 2) return 100f;
        System.Array.Sort(_sortBuf, 0, n);
        float sum = 0f;
        int c = 0;
        for (int i = 1; i < n; i++) { sum += _sortBuf[i] - _sortBuf[i - 1]; c++; }
        float avg = sum / Mathf.Max(1, c);
        return avg > 1f ? avg : 100f;
    }

    /// <summary>content 可移动范围（pivot/anchor 都是中心点锚：±(内容高-视口高)/2；装得下则恒居中）。</summary>
    float ClampContentY(float y)
    {
        float over = (_content.rect.height - _vp.rect.height) * 0.5f;
        if (over <= 0f) return 0f;
        return Mathf.Clamp(y, -over, over);
    }
}
