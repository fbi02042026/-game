using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// GridMapUI「小生物装饰 + 宝箱效果」渲染分片（2026-12-03 主人给的 CritterFrames 素材）：
/// <para>· 小生物挂 LayerCritter（事件图标之上、路径圆点之下）：待机循环帧（新批 12fps），
///   玩家走近 1 格（八邻）或点它所在格就跑掉——往远离玩家的方向连跑 3 步后消失，本局不再出现；</para>
/// <para>· 🔴 朝向（主人 12-03 口径"方向不要全都一致"）：图源统一朝左，生成时 run 掷 50% 镜像
///   → 左右都有；逃跑按位移方向转身（图源朝左 → 向右跑才镜像）；</para>
/// <para>· 枢轴：悬浮类（幽灵/蝙蝠/火焰精灵）身体中点；其余底边落地（画布底 8px 落格心）；
///   超宽帧（蝙蝠展翼 387px）按宽 96 反缩；</para>
/// <para>· 宝箱格改用新插画（IconKindOf 已特判 tile 不画旧图标）：closed 静立 + 随机 shake
///   + 开箱 open 八帧，不垫米白底框（完整物件插画，图标底框规则不适用于场景物件）；</para>
/// <para>· 状态真源在 run（GridMapRun.Critters 分片），本文件只画：Show 重建、迷雾压暗、
///   逃跑插值、动画结束撤实体；迷雾压暗与 tile 同口径：Hidden 不显示、Explored 0.62、Visible 全亮。</para>
/// </summary>
public partial class GridMapUI
{
    RectTransform _critterLayer;

    const float CritterFleeStepSec = 0.13f;   // 逃跑每步耗时
    const int CritterFleeSteps = 3;           // 跑几步后消失
    const float CritterNoPathFadeSec = 0.35f; // 无路可逃时原地缩没的时长
    const float FogTintMulExplored = 1f;      // 与 GridMapTile.FogTintExplored 同口径：开放地块恒亮
    const float CritterGroundPivotPx = 8f;    // 落地类画布底 8px 对齐格心（主人切图口径）

    class CritterView
    {
        public Image img;
        public RectTransform rt;
        public int cellIndex;
        public Sprite[] frames;
        public float heightPx;
        public bool hover;
        public float fps = CritterDefs.IdleFps;
        public int frame;
        public float timer;
        public bool flipX;           // false = 图源朝左；true = 镜像朝右
        public bool fleeing;
        public float appear = 1f;    // 【2026-12-04】入图涟漪显现度 0~1，随所在格地块一起"出现"
        public Vector2[] fleePath;   // 屏幕坐标序列（含起点）；null = 无路可逃（原地缩没）
        public int fleeStep;
        public float stepT;
        public float noPathT;
    }

    class ChestView
    {
        public Image img;
        public RectTransform rt;
        public int cellIndex;
        public Sprite[] closedF;
        public Sprite[] shakeF;
        public Sprite[] openF;
        public float appear = 1f;    // 【2026-12-04】入图涟漪显现度 0~1，随所在格地块一起"出现"
        public int mode;            // 0 静立 / 1 摇晃 / 2 开启
        public int frame;
        public float timer;
        public float shakeCooldown;
    }

    readonly List<CritterView> _critterViews = new List<CritterView>();
    readonly List<ChestView> _chestViews = new List<ChestView>();

    // ─────────────────────────────────────────────────────────────
    // 重建（Show 尾部调，先清后建幂等）
    // ─────────────────────────────────────────────────────────────

    void RebuildCritterViews()
    {
        ClearCritterViews();
        if (_run == null || _critterLayer == null || _run.Data == null) return;
        GridMapData data = _run.Data;

        // 小生物：按 run 状态逐格取（回战斗再回来、换章重进都从这里恢复）
        for (int i = 0; i < data.cells.Length; i++)
        {
            string id = _run.CritterIdAt(i);
            if (id == null) continue;
            Sprite[] frames = CritterDefs.LoadIdle(id);
            if (frames == null || frames[0] == null) continue;

            var v = new CritterView
            {
                cellIndex = i,
                frames = frames,
                heightPx = CritterDefs.CritterHeightPx,
                hover = CritterDefs.IsHover(id),
                flipX = _run.CritterFlipAt(i),
            };
            if (!MakeCritterImage(i, out v.img, out v.rt)) continue;
            ApplyCritterFrame(v, frames[0]);
            _critterViews.Add(v);
        }

        // 宝箱实体（替代 tile 旧图标）：未开箱的 Chest 格都画
        for (int i = 0; i < data.cells.Length; i++)
        {
            int color = _run.ChestColorAt(i);
            if (color < 0 || color >= CritterDefs.ChestColors.Length) continue;
            string col = CritterDefs.ChestColors[color];
            var c = new ChestView
            {
                cellIndex = i,
                closedF = CritterDefs.LoadChestFrames(col, "closed"),
                shakeF = CritterDefs.LoadChestFrames(col, "shake"),
                openF = CritterDefs.LoadChestFrames(col, "open"),
            };
            if (c.closedF == null || c.closedF[0] == null) continue;
            if (!MakeCritterImage(i, out c.img, out c.rt)) continue;
            // 【2026-12-06 主人拍板】宝箱描边跟营地统一：与 GridMapTile.Create 的 _icon 同款黑 Outline
            // （黑 0.85、1.2px）。只给宝箱挂，小生物不加——MakeCritterImage 是两者共用出口。
            var chestOutline = c.img.gameObject.AddComponent<Outline>();
            chestOutline.effectColor = new Color(0f, 0f, 0f, 0.85f);
            chestOutline.effectDistance = new Vector2(1.2f, -1.2f);
            ApplyFramePivot(c.img, c.closedF[0], CritterDefs.ChestHeightPx, 0f, CritterDefs.ChestMaxWidthPx);   // 箱底落格心
            c.mode = 0;
            c.shakeCooldown = Random.Range(2.5f, 6.5f);   // 摇晃时机是纯表现，不入 seed
            _chestViews.Add(c);
        }
        SortCritterDepth();
    }

    /// <summary>清空全部实体节点（Show 重建前 / 状态异常时）。</summary>
    void ClearCritterViews()
    {
        for (int i = 0; i < _critterViews.Count; i++)
            if (_critterViews[i].img != null) Destroy(_critterViews[i].img.gameObject);
        _critterViews.Clear();
        for (int i = 0; i < _chestViews.Count; i++)
            if (_chestViews[i].img != null) Destroy(_chestViews[i].img.gameObject);
        _chestViews.Clear();
    }

    bool MakeCritterImage(int idx, out Image img, out RectTransform rt)
    {
        img = null;
        rt = null;
        int cols = _run.Data.cols;
        var go = new GameObject("Critter", typeof(RectTransform), typeof(Image));
        go.transform.SetParent(_critterLayer, false);
        rt = go.GetComponent<RectTransform>();
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.pivot = new Vector2(0.5f, 0f);                 // 占位，ApplyFrame 按悬浮/落地口径校正
        rt.anchoredPosition = TileCenter(idx % cols, idx / cols);
        rt.sizeDelta = new Vector2(64f, 64f);             // 占位，ApplyFrame 按帧图比例校正
        img = go.GetComponent<Image>();
        img.raycastTarget = false;                        // 点击走 tile 热区（点生物所在格照样命中）
        return true;
    }

    /// <summary>生物换帧：按比例定尺寸（超宽反缩）+ 悬浮/落地枢轴 + 镜像朝向。</summary>
    void ApplyCritterFrame(CritterView v, Sprite s)
    {
        float py = v.hover ? 0.5f : -1f;   // -1 = 落地类按画布底 8px 动态算
        ApplyFramePivot(v.img, s, v.heightPx, py);
        // 【2026-12-04】乘上入图涟漪显现度：换帧每帧重写 scale，这里必须带 appear 才不被冲掉
        v.rt.localScale = new Vector3((v.flipX ? -1f : 1f) * v.appear, v.appear, 1f);
    }

    /// <summary>
    /// 统一换帧出口：按帧图比例定显示尺寸（超宽按 CritterMaxWidthPx 反缩）并设枢轴。
    /// pivotY ≥ 0 直接用；pivotY < 0 = 落地类按画布底 8px 动态算（主人切图口径）。
    /// </summary>
    static void ApplyFramePivot(Image img, Sprite s, float heightPx, float pivotY, float maxWidthPx = 0f)
    {
        if (s == null) { img.enabled = false; return; }
        img.sprite = s;
        float w = s.rect.width * heightPx / Mathf.Max(1f, s.rect.height);
        // 【2026-12-06】宝箱传 ChestMaxWidthPx(142)，不再被小生物的 96 上限反缩；
        // 不传(0)的小生物保持 CritterMaxWidthPx=96 原样。
        float limit = maxWidthPx > 0f ? maxWidthPx : CritterDefs.CritterMaxWidthPx;
        if (w > limit)
        {
            w = limit;
            heightPx = s.rect.height * w / Mathf.Max(1f, s.rect.width);
        }
        img.rectTransform.sizeDelta = new Vector2(w, heightPx);
        float py = pivotY >= 0f
            ? pivotY
            : Mathf.Clamp01(CritterGroundPivotPx / Mathf.Max(1f, s.rect.height));
        img.rectTransform.pivot = new Vector2(0.5f, py);
        img.enabled = true;
    }

    /// <summary>
    /// 【2026-12-04 入图涟漪】按格坐标算生物/宝箱的显现度并写进 localScale，随地块一起"出现"。
    /// 由 GridMapUI.UpdateRipple 每帧调用；🐛 之前它们挂独立 Critter 层满显浮在空地上（地块还在从 0 长）。
    /// 🔴 critter 的 flipX 靠 localScale.x 取负实现，这里要保留符号；宝箱 scale 恒正。
    /// </summary>
    void ApplyCritterAppear(float t)
    {
        int cols = _run != null && _run.Data != null ? _run.Data.cols : 0;
        for (int i = 0; i < _critterViews.Count; i++)
        {
            var v = _critterViews[i];
            if (v.rt == null || v.fleeing) continue;   // 逃跑中的不参与（scale 由逃跑逻辑接管）
            int col = cols > 0 ? v.cellIndex % cols : 0;
            int row = cols > 0 ? v.cellIndex / cols : 0;
            v.appear = AppearAtDistance(RippleDistanceOf(col, row), t);
            float sign = v.flipX ? -1f : 1f;
            v.rt.localScale = new Vector3(sign * v.appear, v.appear, 1f);
        }
        for (int i = 0; i < _chestViews.Count; i++)
        {
            var c = _chestViews[i];
            if (c.rt == null) continue;
            int col = cols > 0 ? c.cellIndex % cols : 0;
            int row = cols > 0 ? c.cellIndex / cols : 0;
            c.appear = AppearAtDistance(RippleDistanceOf(col, row), t);
            c.rt.localScale = new Vector3(c.appear, c.appear, 1f);
        }
    }

    /// <summary>收波兜底：所有生物/宝箱显现度归 1（keep flipX 符号）。</summary>
    void ResetCritterAppear()
    {
        for (int i = 0; i < _critterViews.Count; i++)
        {
            var v = _critterViews[i];
            v.appear = 1f;
            if (v.rt != null && !v.fleeing)
                v.rt.localScale = new Vector3(v.flipX ? -1f : 1f, 1f, 1f);
        }
        for (int i = 0; i < _chestViews.Count; i++)
        {
            var c = _chestViews[i];
            c.appear = 1f;
            if (c.rt != null) c.rt.localScale = Vector3.one;
        }
    }

    void SortCritterDepth()
    {
        _critterViews.Sort((a, b) => a.cellIndex.CompareTo(b.cellIndex));
        for (int i = 0; i < _critterViews.Count; i++)
            if (_critterViews[i].rt != null) _critterViews[i].rt.SetAsLastSibling();
        _chestViews.Sort((a, b) => a.cellIndex.CompareTo(b.cellIndex));
        for (int i = 0; i < _chestViews.Count; i++)
            if (_chestViews[i].rt != null) _chestViews[i].rt.SetAsLastSibling();
    }

    // ─────────────────────────────────────────────────────────────
    // 每帧驱动（GridMapUI.Update 挂点）
    // ─────────────────────────────────────────────────────────────

    void TickCritters(float dt)
    {
        if (_critterViews.Count == 0 && _chestViews.Count == 0) return;
        if (_run == null || _run.Data == null) return;

        for (int i = _critterViews.Count - 1; i >= 0; i--)
        {
            var v = _critterViews[i];
            if (v.img == null) { _critterViews.RemoveAt(i); continue; }

            if (v.fleeing) { TickFleeing(v, dt, i); continue; }

            // 迷雾压暗：Hidden 直接藏（防剧透），Explored 压暗与 tile 同口径
            var fogState = _fog != null ? _fog.VisibilityOfIndex(v.cellIndex) : GridFogState.Visible;
            if (fogState == GridFogState.Hidden)
            {
                if (v.img.enabled) v.img.enabled = false;
                continue;
            }
            float mul = fogState == GridFogState.Explored ? FogTintMulExplored : 1f;
            v.img.color = new Color(mul, mul, mul, 1f);
            v.img.enabled = true;

            // 待机循环帧
            v.timer += dt;
            float step = 1f / Mathf.Max(0.01f, v.fps);
            bool dirty = false;
            while (v.timer >= step)
            {
                v.timer -= step;
                v.frame = (v.frame + 1) % v.frames.Length;
                dirty = true;
            }
            if (dirty) ApplyCritterFrame(v, v.frames[v.frame]);
        }

        for (int i = _chestViews.Count - 1; i >= 0; i--)
        {
            var c = _chestViews[i];
            if (c.img == null) { _chestViews.RemoveAt(i); continue; }

            var fogState = _fog != null ? _fog.VisibilityOfIndex(c.cellIndex) : GridFogState.Visible;
            if (fogState == GridFogState.Hidden)
            {
                if (c.img.enabled) c.img.enabled = false;
                continue;
            }
            float mul = fogState == GridFogState.Explored ? FogTintMulExplored : 1f;
            c.img.color = new Color(mul, mul, mul, 1f);
            c.img.enabled = true;

            switch (c.mode)
            {
                case 1:   // 摇晃 8 帧（慢）→ 回静立
                    if (TickChestOnce(c, c.shakeF, CritterDefs.ChestShakeFps))
                    {
                        c.mode = 0;
                        c.frame = 0;
                        ApplyFramePivot(c.img, c.closedF[0], CritterDefs.ChestHeightPx, 0f, CritterDefs.ChestMaxWidthPx);
                        c.shakeCooldown = Random.Range(4f, 8f);
                    }
                    break;
                case 2:   // 开启 8 帧 → 撤实体（奖励与 ConsumeCell 由 GrantChestReward 负责，不阻塞）
                    if (TickChestOnce(c, c.openF, CritterDefs.ChestOpenFps))
                        RemoveChestView(i);
                    break;
                default:  // 静立：冷却到了摇一下（只有看得见才摇）
                    c.shakeCooldown -= dt;
                    if (c.shakeCooldown <= 0f)
                    {
                        if (c.shakeF != null && fogState == GridFogState.Visible)
                        {
                            c.mode = 1;
                            c.frame = 0;
                            c.timer = 0f;
                        }
                        else
                        {
                            c.shakeCooldown = Random.Range(2f, 4f);   // 看不见就先不摇
                        }
                    }
                    break;
            }
        }
    }

    /// <summary>推进宝箱一次性动画（shake/open），返回 true = 播完（停在末帧）。</summary>
    bool TickChestOnce(ChestView c, Sprite[] frames, float fps)
    {
        if (frames == null || frames.Length == 0) return true;
        float dt = Time.unscaledDeltaTime;
        c.timer += dt;
        float step = 1f / Mathf.Max(0.01f, fps);
        bool done = false;
        while (c.timer >= step)
        {
            c.timer -= step;
            c.frame++;
            if (c.frame >= frames.Length)
            {
                c.frame = frames.Length - 1;
                done = true;
            }
        }
        ApplyFramePivot(c.img, frames[c.frame], CritterDefs.ChestHeightPx, 0f, CritterDefs.ChestMaxWidthPx);
        return done;
    }

    void RemoveChestView(int i)
    {
        if (_chestViews[i].img != null) Destroy(_chestViews[i].img.gameObject);
        _chestViews.RemoveAt(i);
    }

    // ─────────────────────────────────────────────────────────────
    // 吓跑（点击所在格 / 每步八邻）
    // ─────────────────────────────────────────────────────────────

    /// <summary>点击生物所在格：它先跑，玩家照常走过去扑空。返回是否有生物被吓跑。</summary>
    bool ScareCritterAt(int col, int row)
    {
        if (_run == null || _run.Data == null || _critterViews.Count == 0) return false;
        int idx = _run.Data.Index(col, row);
        for (int i = 0; i < _critterViews.Count; i++)
        {
            if (_critterViews[i].cellIndex == idx && !_critterViews[i].fleeing)
                return BeginFlee(_critterViews[i]);
        }
        return false;
    }

    /// <summary>每走一步调（OnRunCellEntered）：玩家周围一圈（八邻 ≤1）的生物都跑。</summary>
    void ScareNearbyCritters()
    {
        if (_run == null || _run.Data == null || _critterViews.Count == 0) return;
        int cols = _run.Data.cols;
        int pc = _run.CurCol, pr = _run.CurRow;
        for (int i = 0; i < _critterViews.Count; i++)
        {
            var v = _critterViews[i];
            if (v.fleeing) continue;
            int dc = Mathf.Abs(v.cellIndex % cols - pc);
            int dr = Mathf.Abs(v.cellIndex / cols - pr);
            if (dc <= 1 && dr <= 1) BeginFlee(v);   // 切比雪夫 ≤1：菱形地图上对角格屏幕距离也只隔一格
        }
    }

    /// <summary>
    /// 开跑：往远离玩家的方向贪心找 3 步可走链（八邻、不重复、离玩家越来越远），
    /// 每步 0.13s 插值 + 22fps 快速扑腾；无路可逃 → 原地 0.35s 缩没（被逼到角落的消失感）。
    /// 起跑前按链的位移方向转身（图源朝左：向右跑才镜像）。
    /// </summary>
    bool BeginFlee(CritterView v)
    {
        if (v.fleeing) return true;
        v.fleeing = true;
        v.fps = CritterDefs.FleeFps;
        v.img.enabled = true;
        v.img.color = Color.white;

        GridMapData data = _run.Data;
        int cols = data.cols;
        int playerIdx = _run.CurCellIndex;
        int cur = v.cellIndex;
        var used = new HashSet<int> { cur };
        var path = new List<Vector2> { TileCenter(cur % cols, cur / cols) };

        for (int step = 0; step < CritterFleeSteps; step++)
        {
            int best = -1, bestDist = GridChebyshev(cur, playerIdx, cols);
            int c0 = cur % cols, r0 = cur / cols;
            for (int dc = -1; dc <= 1; dc++)
            {
                for (int dr = -1; dr <= 1; dr++)
                {
                    if (dc == 0 && dr == 0) continue;
                    int nc = c0 + dc, nr = r0 + dr;
                    if (nc < 0 || nr < 0 || nc >= cols || nr >= data.rows) continue;
                    int n = nr * cols + nc;
                    if (used.Contains(n)) continue;
                    if (data.cells[n].kind != GridCellKind.Walkable) continue;
                    int d = GridChebyshev(n, playerIdx, cols);
                    if (d > bestDist) { bestDist = d; best = n; }
                }
            }
            if (best < 0) break;
            used.Add(best);
            cur = best;
            path.Add(TileCenter(cur % cols, cur / cols));
        }

        if (path.Count >= 2)
        {
            v.fleePath = path.ToArray();
            v.fleeStep = 0;
            v.stepT = 0f;
            // 转身：链整体往哪边跑就朝哪边（图源朝左 → flipX = 朝右）
            float dx = v.fleePath[v.fleePath.Length - 1].x - v.fleePath[0].x;
            if (dx > 2f) v.flipX = true;
            else if (dx < -2f) v.flipX = false;
            ApplyCritterFrame(v, v.frames[v.frame]);
        }
        else
        {
            v.fleePath = null;   // 无路可逃
            v.noPathT = 0f;
        }
        return true;
    }

    static int GridChebyshev(int a, int b, int cols)
    {
        int dc = Mathf.Abs(a % cols - b % cols);
        int dr = Mathf.Abs(a / cols - b / cols);
        return dc > dr ? dc : dr;
    }

    void TickFleeing(CritterView v, float dt, int listIndex)
    {
        if (v.fleePath == null)
        {
            // 无路可逃：原地缩没
            v.noPathT += dt;
            float k = Mathf.Clamp01(v.noPathT / CritterNoPathFadeSec);
            v.rt.localScale = new Vector3(v.flipX ? -Mathf.Max(0.001f, 1f - k) : Mathf.Max(0.001f, 1f - k), 1f - k, 1f);
            if (k >= 1f) FinishFlee(v, listIndex);
            return;
        }

        // 帧照常快速扑腾
        v.timer += dt;
        float frameStep = 1f / Mathf.Max(0.01f, v.fps);
        bool dirty = false;
        while (v.timer >= frameStep)
        {
            v.timer -= frameStep;
            v.frame = (v.frame + 1) % v.frames.Length;
            dirty = true;
        }
        if (dirty) ApplyCritterFrame(v, v.frames[v.frame]);

        // 位移插值
        v.stepT += dt / CritterFleeStepSec;
        while (v.stepT >= 1f)
        {
            v.stepT -= 1f;
            v.fleeStep++;
            if (v.fleeStep >= v.fleePath.Length - 1) { FinishFlee(v, listIndex); return; }
        }
        v.rt.anchoredPosition = Vector2.Lerp(v.fleePath[v.fleeStep], v.fleePath[v.fleeStep + 1], v.stepT);
    }

    void FinishFlee(CritterView v, int listIndex)
    {
        _run.MarkCritterGone(v.cellIndex);   // 状态真源在 run：本局不再出现，Show 重建也不会再画
        if (v.img != null) Destroy(v.img.gameObject);
        _critterViews.RemoveAt(listIndex);
    }

    // ─────────────────────────────────────────────────────────────
    // 开箱动画（GrantChestReward 挂点：奖励照发，动画并行播）
    // ─────────────────────────────────────────────────────────────

    void PlayChestOpen(int idx)
    {
        for (int i = 0; i < _chestViews.Count; i++)
        {
            if (_chestViews[i].cellIndex != idx || _chestViews[i].mode == 2) continue;
            if (_chestViews[i].openF == null || _chestViews[i].openF.Length == 0)
            {
                RemoveChestView(i);   // 缺 open 帧（已 LogError）→ 直接撤实体，不留静立箱子
                return;
            }
            _chestViews[i].mode = 2;
            _chestViews[i].frame = 0;
            _chestViews[i].timer = 0f;
            return;
        }
    }
}
