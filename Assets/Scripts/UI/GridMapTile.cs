using System.Collections;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
// ICanvasRaycastFilter 在 UnityEngine.UI 下，RectTransformUtility 在 UnityEngine 下，无需额外 using

/// <summary>
/// 格子地图的单个格子节点（轻量 Image 组合，由 GridMapUI 池化复用）。
/// <para>· 源图 256×256，菱形中心在源图 (128,133)；根节点中心相对格心抬高 5px，使菱形中心落在格心；</para>
/// <para>· 🔴 2026-12-02 分层渲染：Ground / Block(装饰) / Icon(事件图标) / Fog(迷雾) 分挂四个层容器；</para>
/// <para>  层间固定顺序（地面<装饰<图标<迷雾），层内按 col+row 排序——前排地面不再截断后排装饰根部；</para>
/// <para>· 🔴 Blocked 格不画任何事件图标；迷雾遮罩是每格一块，按状态直接切色不闪烁。</para>
/// </summary>
public class GridMapTile : MonoBehaviour, IPointerClickHandler, ICanvasRaycastFilter
{
    public const float SourceSize = 256f;
    /// <summary>菱心在源图纵轴的位置（自顶向下）；地面与遮挡共用它算根节点抬升，勿改。</summary>
    public const float DiamondCenterY = 133f;
    /// <summary>
    /// 遮挡层相对地面的上移量（px）。地块素材自带厚度，装饰按同图幅叠会整体偏低 11~20px，
    /// 2026-12-02 主人复测定为 26（装饰最下像素与地块对齐后再上抬 26px，正好）。只影响遮挡，不影响地块。
    /// </summary>
    public const float BlockLift = 26f;
    /// <summary>
    /// 【历史常量 · 12-06 拍板、12-08 停用】门图在通用 BlockLift(26) 之上的额外上抬（px）。
    /// 🔴 2026-12-08 主人反馈「Boss 门地块怎么在地块上面」：门图改为贴地，Bind 里已不再读取本常量。
    /// 保留仅为历史痕迹 / 兼容外部引用，正常渲染路径不使用（死字段说明）。
    /// </summary>
    public const float GateLiftExtra = 20f;
    // 【2026-12-06 主人「营地什么的图标再大一点」】82→96 / 122→142（约 +17%），
    // 所有走 _icon 的事件图标（营地/商店/休息/剧情/事件等）经 IconSizeOf 等比放大；
    // 宝箱(118)与小生物(66)是独立实体，不走此值，保持原样。
    public const float IconHeight = 96f;
    public const float IconMaxWidth = 142f;

    // 【2026-12-04 主人拍板】未探索不再是黑色遮罩，改成浅色云雾：
    // 按格 variant 抖出 4 档明暗（像云的厚薄），冷色偏蓝；已探索 6 成记忆，视野内全亮。
    static readonly Color[] FogMistLevel =
    {
        new Color(0.74f, 0.79f, 0.88f),
        new Color(0.82f, 0.86f, 0.93f),
        new Color(0.88f, 0.90f, 0.95f),
        new Color(0.78f, 0.83f, 0.91f),
    };
    // 【2026-12-06 主人反馈「开放的地块应该始终都是亮的」】曾经走过（Explored）与当前视野内（Visible）
    // 同亮度：不再按玩家周围一圈分级压暗；只有未探索（Hidden）才盖云雾。
    const float FogTintExplored = 1f;
    // 不可走格 / 已消耗图标的固有色（原有口径不变，与迷雾明度相乘合成）
    const float BlockedGroundTint = 0.72f;
    const float ConsumedIconTint = 0.55f;

    GridMapUI _owner;
    Image _ground;
    Image _block;
    Image _icon;
    Image _iconBg;
    RectTransform _iconBgRt;
    Image _fog;
    Image _highlight;
    RectTransform _iconRt;
    RectTransform _blockRt;
    RectTransform _fogRt;

    int _col = -1;
    int _row = -1;
    // 【2026-12-03 入图涟漪】各层的基础位置 + 当前下沉量：分层后各层节点是独立兄弟，
    // 只动 Root 会让装饰/图标/迷雾留在原地，所以每个层节点都要按同一个 dy 一起走。
    Vector2 _basePos;
    Vector2 _iconBasePos;
    Vector2 _iconBgBasePos;
    float _rippleDy;
    // 【2026-12-04 入图显现】地块基础缩放（= 装饰 blockScale）与当前显现度 p∈[0,1]：
    // 0 = 完全不显示（波前还没到），1 = 正常大小。显现时整格各层一起从 0 放大弹出。
    float _blockBaseScale = 1f;
    float _appear = 1f;
    // 【2026-12-08 更新】当前格的装饰层上移量：普通装饰 26；水 0；entry/bossgate 门图 0（贴地，见 Bind）。
    float _blockLift = BlockLift;
    // 迷雾状态与两个固有压暗口径分开存，颜色统一在 ApplyTint 合成，互不覆盖
    GridFogState _fogState = GridFogState.Visible;
    // 【2026-12-04】云雾档位索引（Bind 时从 cell.variant 取）：Hidden 用它抖明暗
    int _mistIdx = 1;
    // 【2026-12-04】云雾贴图（GridMapUI 从 Resources/UI/Art/格子地图/cloud 加载 6 张）：未探索时整格盖云
    Sprite _fogSprite;
    bool _blocked;
    bool _consumed;
    // 该格"有没有事件图标"的固有状态：与 enabled 分开，Hidden 关掉后 Visible 才能再打开
    bool _hasIcon;
    // 【2026-12-06 主人拍板】所有格子都不要白底图标框，图标直接放地块上
    bool _hideIconBg;

    public int Col { get { return _col; } }
    public int Row { get { return _row; } }
    public RectTransform Root { get; private set; }

    public static GridMapTile Create(Transform groundParent, Transform blockParent,
        Transform iconParent, Transform fogParent, GridMapUI owner)
    {
        var go = new GameObject("GridTile", typeof(RectTransform));
        go.transform.SetParent(groundParent, false);
        var tile = go.AddComponent<GridMapTile>();
        tile._owner = owner;
        tile.Root = go.GetComponent<RectTransform>();
        tile.Root.anchorMin = tile.Root.anchorMax = new Vector2(0.5f, 0.5f);
        tile.Root.pivot = new Vector2(0.5f, 0.5f);
        tile.Root.sizeDelta = new Vector2(SourceSize, SourceSize);

        // Ground 留在 tile 节点下（父级是 LayerGround）：它是唯一 raycast 热区，
        // 点击才能冒泡到本组件的 OnPointerClick；移到别的层会断点击。
        tile._ground = tile.MakeImage(go.transform, "Ground", Vector2.zero, new Vector2(SourceSize, SourceSize));
        tile._ground.raycastTarget = true;

        // 🔴 2026-12-02 分层：装饰 / 图标 / 迷雾各挂独立层容器，层间固定顺序，
        //    前排地面不再截断后排装饰根部。坐标在 Bind 里按 tileCenter 写绝对位置。
        tile._block = tile.MakeImage(blockParent, "Block", Vector2.zero, new Vector2(SourceSize, SourceSize));
        tile._blockRt = tile._block.rectTransform;

        // 底框先建（先绘制）、图标再压上去：事件图标垫一张米白圆角贴纸。
        tile._iconBg = tile.MakeImage(iconParent, "IconBg", Vector2.zero,
            new Vector2(IconHeight + GridIconFrame.Pad * 2f, IconHeight + GridIconFrame.Pad * 2f));
        tile._iconBgRt = tile._iconBg.rectTransform;
        // 【2026-12-04】底框 pivot 改底边(0.5,0)，与图标一致 —— 入图涟漪缩放时才同步、不错位。
        // 中心位置由 Bind 里的 anchoredPosition 补偿，视觉位置不变。
        tile._iconBgRt.pivot = new Vector2(0.5f, 0f);
        tile._iconBg.sprite = GridIconFrame.Sprite;
        tile._iconBg.type = Image.Type.Sliced;

        tile._icon = tile.MakeImage(iconParent, "Icon", Vector2.zero, new Vector2(IconHeight, IconHeight));
        tile._iconRt = tile._icon.rectTransform;
        // 【2026-12-07 主人「关闭任务卡后点任务点打不开」】任务标志（祭坛）放大后上半截盖在上一行地块上，
        // 点图标身体会命中上面那格。给图标挂点击转发：任务标志的图标可点击，命中后按「本格」处理。
        var iconRelay = tile._icon.gameObject.AddComponent<GridMapIconClickRelay>();
        iconRelay.Tile = tile;
        // 【2026-12-06 主人拍板】白底框全去掉后图标直接贴地块：营地等事件图标统一加黑描边，
        // 与草地拉开轮廓。挂在 _icon 上随节点池化复用；enabled / 缩放 / consumed 灰度由 Image 自身驱动，描边自动跟随。
        var iconOutline = tile._icon.gameObject.AddComponent<Outline>();
        iconOutline.effectColor = new Color(0f, 0f, 0f, 0.85f);
        iconOutline.effectDistance = new Vector2(1.2f, -1.2f);
        // 🔴 2026-12-03：定稿 §3.4b/预览 ICON_FOOT=0 —— 图标底边中点必须落在菱形中心(格心)，
        // 旧代码在 Bind 里多写 +10 让所有图标整体飘高 10px，与预览不一致。
        tile._iconRt.pivot = new Vector2(0.5f, 0f);

        // 迷雾独立顶层：盖住装饰 / 图标（装饰格上只会出现迷雾、天气）。
        tile._fog = tile.MakeImage(fogParent, "Fog", Vector2.zero, new Vector2(SourceSize, SourceSize));
        tile._fogRt = tile._fog.rectTransform;

        // 高亮留在地面层：任务目标格一定可走、无装饰遮挡。
        tile._highlight = tile.MakeImage(go.transform, "Highlight", Vector2.zero, new Vector2(SourceSize, SourceSize));
        tile._highlight.color = new Color(1f, 0.9f, 0.3f, 0f);
        tile._highlight.enabled = false;

        return tile;
    }

    Image MakeImage(Transform parent, string name, Vector2 pos, Vector2 size)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Image));
        go.transform.SetParent(parent, false);
        var rt = go.GetComponent<RectTransform>();
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.anchoredPosition = pos;
        rt.sizeDelta = size;
        var img = go.GetComponent<Image>();
        img.raycastTarget = false;
        img.enabled = false;
        return img;
    }

    /// <summary>把池中取出的节点绑到某一格。blockScale：树 0.80 / 石 0.86 / 其余 1。fogSprite：云雾贴图（可空）。</summary>
    public void Bind(int col, int row, Vector2 tileCenter, GridCell cell,
        Sprite ground, Sprite block, float blockScale, Sprite icon, Vector2 iconSize,
        Sprite fogSprite, GridFogState fog)
    {
        _col = col;
        _row = row;
        _blocked = cell.kind == GridCellKind.Blocked;
        _consumed = cell.consumed;
        // 【2026-12-06 主人拍板】所有格子都不要白底图标框，图标直接放地块上
        _hideIconBg = true;
        // 【2026-12-04】云雾档位：variant 低 2 位取 4 档明暗，未探索格按它抖出云的厚薄
        _mistIdx = cell.variant % 4;
        _fogSprite = fogSprite;
        // 图幅中心(128) → 菱心(DiamondCenterY) 的差值，让菱心正好落在格心。
        // 🔴 分层后各层容器与 _content 同坐标系，分挂的节点要写「相对 content 中心」的绝对位置。
        Vector2 basePos = tileCenter + new Vector2(0f, DiamondCenterY - SourceSize * 0.5f);
        _basePos = basePos;
        _rippleDy = 0f;                 // 复用节点时清掉上一轮的涟漪位移，避免残留半沉
        // 【2026-12-04】复用节点时显现度归 1（满显）；涟漪起波会再按距离压回 0。
        // 必须先归 1 再算各层缩放，否则会把上一格残留的 _appear 乘进新格子。
        // 【2026-12-04 主人二次拍板】门图要在装饰层"跟其他装饰一样"处理：统一用 BlockLift 上移。
        // 【2026-12-04 主人反馈】水面是平的，不应上移：Water → 0（贴地），其余装饰 → BlockLift(26)。
        _blockLift = cell.blockKind == GridBlockKind.Water ? 0f : BlockLift;
        // 【2026-12-08 主人反馈「Boss 门地块怎么在地块上面」】门图贴地：上抬归零，与周围地块齐平。
        // 历史：12-04 挪到装饰层 +BlockLift(26)，12-06 再 +GateLiftExtra(20) = 抬 46px。
        // 门图仍走装饰层（门洞下垫草地不变，不双影），只是这一层位移归零。
        // GateLiftExtra 常量保留但不再使用（历史拍板痕迹，勿删，避免其它引用失效）。
        if (cell.groundKind == GridGroundKind.Entry || cell.groundKind == GridGroundKind.BossGate)
            _blockLift = 0f;
        _appear = 1f;
        Root.anchoredPosition = basePos;
        if (Root != null) Root.localScale = Vector3.one;
        if (_blockRt != null) _blockRt.anchoredPosition = basePos + new Vector2(0f, _blockLift);
        if (_fogRt != null) _fogRt.anchoredPosition = basePos;
        gameObject.SetActive(true);

        if (_ground != null)
        {
            _ground.sprite = ground;
            _ground.enabled = ground != null;
            // 颜色不在这里定：blocked × 迷雾在 ApplyTint 一次合成（Bind 末尾 ApplyFog 会调）
        }

        if (_block != null)
        {
            _block.sprite = block;
            // 🔴 2026-12-08 主人反馈「任务标志在装饰上面」：有事件图标的格不画装饰，
            // 图标不再浮在树/石/水上（生成时随机撒的装饰没排除任务格）。
            // 门图（Entry/BossGate）本身无图标，不受影响，仍走装饰层贴地。
            _block.enabled = block != null && icon == null;
            float s = blockScale <= 0f ? 1f : blockScale;
            _blockBaseScale = s;
            _blockRt.localScale = new Vector3(s, s, 1f);   // Bind 统一满显；显现动画由 SetAppear 之后驱动
        }
        if (_iconRt != null) _iconRt.localScale = Vector3.one;
        if (_iconBgRt != null) _iconBgRt.localScale = Vector3.one;
        if (_fogRt != null) _fogRt.localScale = Vector3.one;

        if (_icon != null)
        {
            // 🔴 阻挡格一个事件图标都不许放
            bool show = cell.kind != GridCellKind.Blocked && icon != null;
            _hasIcon = show;
            _icon.sprite = icon;
            _icon.enabled = show;
            if (show)
            {
                _iconRt.sizeDelta = iconSize;
                // 【12-06 主人「营地图标在地块上的位置往上点」】-5 → +10：图标底边从格心抬到格心上方
                // 15px（basePos.y 已含菱心补偿 +5）。只动 y，尺寸/锚点/x 不变。
                // 【2026-12-07 主人「任务标志往下移到中心点位置」】主线/支线祭坛（任务标志）底边回落到格心：
                // basePos 已含菱心补偿 +5，故 -5 即底边落在格心；其它事件图标保持 +10 不动。
                float iconLift = (cell.kind == GridCellKind.Story || cell.kind == GridCellKind.SideQuest)
                    ? -5f : 10f;
                _iconRt.anchoredPosition = basePos + new Vector2(0f, iconLift);
                _iconBasePos = _iconRt.anchoredPosition;
                // 【2026-12-07】只有任务标志（主线/支线祭坛）的图标吃点击并转发到本格；
                // 营地等其它图标保持点击穿透（避免大图标矩形抢掉周围地块的点击）。
                _icon.raycastTarget = cell.kind == GridCellKind.Story || cell.kind == GridCellKind.SideQuest;
                // 颜色不在这里定：consumed × 迷雾在 ApplyTint 一次合成
            }
        }

        if (_iconBg != null)
        {
            // 底框 = 图标尺寸四周各外扩 Pad，中心对齐图标；没图标的格（含阻挡格）一律不画
            // 【2026-12-06】全部格子不要白底框（_hideIconBg 恒 true）
            bool showBg = cell.kind != GridCellKind.Blocked && icon != null && !_hideIconBg;
            _iconBg.enabled = showBg;
            if (showBg)
            {
                _iconBgRt.sizeDelta = new Vector2(iconSize.x + GridIconFrame.Pad * 2f,
                                                  iconSize.y + GridIconFrame.Pad * 2f);
                // 【2026-12-04】pivot 改底边后，底框底边 = 图标底边下方 Pad，仍是四周外扩 Pad：
                // 底框中心 y = (basePos.y-5-Pad) + (iconSize.y+2Pad)/2 = basePos.y-5+iconSize.y/2 = 图标中心。
                _iconBgRt.anchoredPosition = basePos + new Vector2(0f, -5f - GridIconFrame.Pad);
                _iconBgBasePos = _iconBgRt.anchoredPosition;
            }
        }

        if (_highlight != null) _highlight.enabled = false;
        ApplyFog(fog);
    }

    /// <summary>
    /// 【2026-12-04 主人拍板】迷雾 = 未探索整格盖云雾贴图（_fogSprite），已探索/视野内不盖。
    /// 云雾之下地面仍按 ApplyTint 蒙一层云色 tint，双层叠加出云的厚薄。
    /// </summary>
    public void ApplyFog(GridFogState state)
    {
        _fogState = state;
        if (_fog != null)
        {
            bool showCloud = state == GridFogState.Hidden && _fogSprite != null;
            _fog.enabled = showCloud;
            if (showCloud)
            {
                _fog.sprite = _fogSprite;
                _fog.type = Image.Type.Simple;
                _fog.color = new Color(0.93f, 0.95f, 1f, 0.9f);
            }
        }
        ApplyTint();
    }

    public void ApplyConsumed(bool consumed)
    {
        _consumed = consumed;
        ApplyTint();
    }

    /// <summary>
    /// 颜色唯一出口：地面 / 装饰 / 图标底框 / 图标 各自的固有色 × 迷雾明度一次合成，
    /// 三处状态（blocked / consumed / fog）互不覆盖。
    /// 🔴 未探索格（Hidden）连事件图标一起藏掉，防剧透；地形留 30% 明度看得见轮廓。
    /// </summary>
    void ApplyTint()
    {
        // 迷雾色唯一出口：视野内白 / 已探索灰 0.62 / 未探索按 _mistIdx 取云雾色
        Color fog = _fogState == GridFogState.Visible ? Color.white
                  : _fogState == GridFogState.Explored
                      ? new Color(FogTintExplored, FogTintExplored, FogTintExplored)
                      : FogMistLevel[_mistIdx >= 0 && _mistIdx < FogMistLevel.Length ? _mistIdx : 1];
        bool hidden = _fogState == GridFogState.Hidden;

        if (_ground != null && _ground.enabled)
        {
            // 【2026-12-04 主人拍板「打开过的地块地面要变暗」】地面也吃 consumed：
            // 与已消耗图标同口径（ConsumedIconTint），不再只按 blocked × 迷雾算。
            float g = (_blocked ? BlockedGroundTint : 1f) * (_consumed ? ConsumedIconTint : 1f);
            _ground.color = new Color(g * fog.r, g * fog.g, g * fog.b, 1f);
        }
        if (_block != null && _block.enabled)
        {
            // 装饰一起蒙云雾色，不压到全黑：留剪影
            _block.color = new Color(fog.r, fog.g, fog.b, 1f);
        }
        if (_icon != null)
        {
            // 未探索：图标不画（含底框），防剧透；用 _hasIcon 判固有状态，Hidden 关掉后 Visible 能再开回
            bool showIcon = _hasIcon && !hidden;
            _icon.enabled = showIcon;
            if (showIcon)
            {
                float v = (_consumed ? ConsumedIconTint : 1f)
                        * (_fogState == GridFogState.Explored ? FogTintExplored : 1f);
                _icon.color = new Color(v, v, v, 1f);
            }
        }
        if (_iconBg != null)
        {
            _iconBg.enabled = _hasIcon && !hidden && !_hideIconBg;
            if (_iconBg.enabled)
            {
                float b = _fogState == GridFogState.Explored ? FogTintExplored : 1f;
                _iconBg.color = new Color(b, b, b, 1f);
            }
        }
    }

    /// <summary>选中任务的目标格脉冲高亮（alpha 由 GridMapUI.Update 每帧给）。</summary>
    public void ApplyQuestHighlight(bool on, float alpha)
    {
        if (_highlight == null) return;
        _highlight.enabled = on;
        if (on) _highlight.color = new Color(1f, 0.9f, 0.3f, Mathf.Clamp01(alpha) * 0.75f);
    }

    /// <summary>
    /// 【2026-12-03 主人拍板】入图涟漪：整格向下位移 <paramref name="dy"/> 像素（负数 = 下沉）。
    /// <para>🔴 必须四个层节点一起走：Ground 在 LayerGround、装饰在 LayerBlock、图标在 LayerIcon、
    /// 迷雾在 LayerFog，它们是同级的独立节点，只动 Root 会「地面沉下去、树和图标留在空中」。</para>
    /// <para>0 = 回原位。每帧由 GridMapUI.UpdateRipple 驱动，动画结束统一归零。</para>
    /// </summary>
    public void SetRippleOffset(float dy)
    {
        if (Mathf.Abs(_rippleDy - dy) < 0.01f) return;   // 同值不重复写 RectTransform
        _rippleDy = dy;
        if (Root == null) return;
        Vector2 d = new Vector2(0f, dy);
        Root.anchoredPosition = _basePos + d;
        if (_blockRt != null) _blockRt.anchoredPosition = _basePos + new Vector2(0f, _blockLift) + d;
        if (_fogRt != null) _fogRt.anchoredPosition = _basePos + d;
        // 图标/底框只在「本格真有图标」时才有有效基础位置（Bind 里设的），否则会写到上一轮的旧坐标
        if (_hasIcon)
        {
            if (_iconRt != null) _iconRt.anchoredPosition = _iconBasePos + d;
            if (_iconBgRt != null) _iconBgRt.anchoredPosition = _iconBgBasePos + d;
        }
    }

    /// <summary>
    /// 【2026-12-04 入图涟漪改为"逐渐出现"】整格显现度 <paramref name="p"/>∈[0,1]：
    /// 0 = 缩成一点（还没出现），1 = 正常大小。🔴 地面/装饰/图标/底框/迷雾五层一起缩放，
    /// 只缩 Root 会让树/图标留在原地（它们挂在别的层容器、是独立兄弟节点）。
    /// 缩放与涟漪位移（SetRippleOffset 改 anchoredPosition）互不冲突，可叠加。
    /// </summary>
    public void SetAppear(float p)
    {
        p = Mathf.Clamp01(p);
        if (Mathf.Abs(_appear - p) < 0.001f) return;
        _appear = p;
        if (Root != null) Root.localScale = new Vector3(p, p, 1f);
        if (_blockRt != null) _blockRt.localScale = new Vector3(_blockBaseScale * p, _blockBaseScale * p, 1f);
        if (_iconRt != null) _iconRt.localScale = new Vector3(p, p, 1f);
        if (_iconBgRt != null) _iconBgRt.localScale = new Vector3(p, p, 1f);
        if (_fogRt != null) _fogRt.localScale = new Vector3(p, p, 1f);
    }

    /// <summary>
    /// 【2026-12-06 主人拍板】踩地脉冲：玩家踩上一格，整格向下沉再回弹（easeOutBack 轻微过冲）。
    /// 复用 SetRippleOffset 的四层同走机制（Ground/装饰/图标/迷雾一起动），不新增节点。
    /// </summary>
    const float StepSinkDepth = 6f;
    const float StepSinkDown = 0.08f;
    const float StepSinkUp = 0.16f;
    Coroutine _sinkCo;

    public void PlayStepSink()
    {
        if (_sinkCo != null) StopCoroutine(_sinkCo);
        _sinkCo = StartCoroutine(CoStepSink());
    }

    IEnumerator CoStepSink()
    {
        float t = 0f;
        while (t < StepSinkDown)
        {
            t += Time.unscaledDeltaTime;
            SetRippleOffset(-StepSinkDepth * Mathf.SmoothStep(0f, 1f, t / StepSinkDown));
            yield return null;
        }
        t = 0f;
        while (t < StepSinkUp)
        {
            t += Time.unscaledDeltaTime;
            float p = t / StepSinkUp;
            const float s = 1.70158f;   // 标准 back 过冲
            float os = 1f + (s + 1f) * (p - 1f) * (p - 1f) * (p - 1f) + s * (p - 1f) * (p - 1f);
            SetRippleOffset(-StepSinkDepth * (1f - os));   // 【2026-12-06 修】回弹阶段：1-os 从 1→0，offset 从 -6→0（原来 os 0→1 导致又往下沉）
            yield return null;
        }
        SetRippleOffset(0f);
        _sinkCo = null;
    }

    /// <summary>回收到池：解除绑定并隐藏，不销毁节点。</summary>
    public void Recycle()
    {
        if (_sinkCo != null) { StopCoroutine(_sinkCo); _sinkCo = null; }   // 踩地动画别写到已回池的节点上
        _col = -1;
        _row = -1;
        _hasIcon = false;
        if (_ground != null) _ground.enabled = false;
        if (_block != null) _block.enabled = false;
        if (_icon != null) _icon.enabled = false;
        if (_iconBg != null) _iconBg.enabled = false;
        if (_fog != null) _fog.enabled = false;
        if (_highlight != null) _highlight.enabled = false;
        // 显现度归位：否则涟漪中途收起(Hide)时缩成一点的格子，下次 Bind 会带着旧缩放闪一下
        _appear = 1f;
        if (Root != null) Root.localScale = Vector3.one;
        if (_blockRt != null) _blockRt.localScale = new Vector3(_blockBaseScale, _blockBaseScale, 1f);
        if (_iconRt != null) _iconRt.localScale = Vector3.one;
        if (_iconBgRt != null) _iconBgRt.localScale = Vector3.one;
        if (_fogRt != null) _fogRt.localScale = Vector3.one;
        gameObject.SetActive(false);
    }

    // 🔴 层内排序出口：各方法只在自己的层容器里调，不跨层；GridMapUI.SortTilesByLayer 统一调度。
    public void SiblingLastGround() { if (Root != null) Root.SetAsLastSibling(); }
    public void SiblingLastBlock() { if (_blockRt != null) _blockRt.SetAsLastSibling(); }
    public void SiblingLastIcon()
    {
        if (_iconBgRt != null) _iconBgRt.SetAsLastSibling(); // 底框先画
        if (_iconRt != null) _iconRt.SetAsLastSibling();     // 图标压在底框上
    }
    public void SiblingLastFog() { if (_fogRt != null) _fogRt.SetAsLastSibling(); }

    public void OnPointerClick(PointerEventData eventData)
    {
        if (_col < 0 || _row < 0) return;
        if (_owner != null) _owner.OnTileClicked(_col, _row);
    }

    /// <summary>【2026-12-07】任务标志图标被点：等价于点这一格（图标上半截盖在上一行地块上，不能按坐标判格）。</summary>
    public void NotifyIconClicked()
    {
        OnPointerClick(null);
    }

    /// <summary>
    /// 【2026-12-03 主人反馈"点 A 走到的不是 A"】热区必须是菱形，不能是 256×256 方形。
    /// Ground 是方形 Image，相邻格的方形角会互相盖住，点在缝隙里会命中后面/前面的格子。
    /// 这里按真实顶面菱形（半宽 121.5 / 半高 100）做命中判定。
    /// </summary>
    public bool IsRaycastLocationValid(Vector2 sp, Camera eventCamera)
    {
        if (_ground == null || !_ground.enabled) return false;
        Vector2 local;
        if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(_ground.rectTransform, sp, eventCamera, out local))
            return false;
        // 🔴 2026-12-06 修「点击坐标有时偏移」：菱心补偿必须用「顶面菱形实测菱心」(Map.cs 真源 y=127.5)，
        // 不能用 DiamondCenterY=133（含厚度侧面口径）。两者差 5.5px：
        // 旧代码 local.y+5 假设菱心在 local.y=-5（贴图 y=133），但玩家看到/点的是顶面菱形（贴图 y=127.5 → local.y=+0.5）。
        // 热区比可见菱形低了 5.5px → 点菱形上沿 miss（命中上面格）、点下沿外误命中下面格。
        // 改为 local.y-0.5，热区与可见菱形对齐。
        // 热区分母仍是图像菱形 121.5/100（不是格心间距 119/85）：StepY=85 < 半高 100，相邻行重叠 ~30px，
        // 用格心间距时重叠区前排判不中、后排判中 → 点下面那格命中上面一格。121.5/100 + 层内排序修正。
        float nx = Mathf.Abs(local.x) / GridMapUI.TileHalfW;
        float ny = Mathf.Abs(local.y - 0.5f) / GridMapUI.TileHalfH;
        return nx + ny <= 1f;
    }
}

/// <summary>
/// 【2026-12-07】任务标志（祭坛）图标的点击转发：图标放大后上半截盖在上一行地块上，
/// 直接按坐标射线会命中上面那格；这里把点击转成本格的 <see cref="GridMapTile.NotifyIconClicked"/>。
/// 只对 Story / SideQuest 图标开启 raycastTarget（见 GridMapTile.Bind）。
/// </summary>
public class GridMapIconClickRelay : MonoBehaviour, IPointerClickHandler
{
    public GridMapTile Tile;

    public void OnPointerClick(PointerEventData eventData)
    {
        if (Tile != null) Tile.NotifyIconClicked();
    }
}
