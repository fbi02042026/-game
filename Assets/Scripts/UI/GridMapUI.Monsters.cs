using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// GridMapUI「地块小怪」渲染分片（2026-12-07 主人要求）：
/// <para>· 只画 run 里的**可见小怪**（隐形伏击没有实体，踩上直接播遭遇战横条）；</para>
/// <para>· 外观按 run 给的强度档取立绘（MonsterSpriteLoader 按章 + spriteIndex 取图）：越靠后/等级越高越强，
///   最深一档就是当前这关最厉害的那只怪（含 Boss 形象）；
///   站在地块中心、底边落地，图源统一朝左、生成时 run 掷 50% 镜像；</para>
/// <para>· 玩家走到周围一圈（八邻 ≤1）时，run 发 OnMonsterPounce → 这里播「向玩家扑一下再退回」，
///   然后照旧走遭遇战横条 → 进战斗（时间顺序见 GridMapUI.CoForwardBattle 的挂点）；</para>
/// <para>· 迷雾口径与小生物/地块一致：Hidden 不显示、Explored 压暗（雾层天然覆盖）；入图涟漪期间
///   随所在格一起从 0 放出来；</para>
/// <para>· 状态真源全在 run（GridMapRun.Monsters 分片），本文件只画：Show 重建、迷雾压暗、扑击插值。</para>
/// </summary>
public partial class GridMapUI
{
    const float MonsterHeightPx = 104f;     // 立绘显示高度（地块菱形高 200，怪物占约半格）
    const float MonsterMaxWidthPx = 120f;   // 超宽帧反缩上限（Boss 级立绘别糊到隔壁格）
    const float MonsterPounceSec = 0.28f;   // 扑击一次往返时长
    const float MonsterPounceDist = 34f;    // 朝玩家方向扑出的最远距离（px）

    class MonsterView
    {
        public Image img;
        public RectTransform rt;
        public int cellIndex;
        public bool flipX;
        public bool lunging;   // 扑击中：Tick 不抢位置/颜色/缩放
    }

    readonly List<MonsterView> _monsterViews = new List<MonsterView>();
    /// <summary>等待播放扑击的怪所在格（run 发事件时只记格号，等棋子走到格心、横条前再播）。</summary>
    int _pouncePendingCell = -1;

    // ─────────────────────────────────────────────────────────────
    // 重建（Show 尾部调，先清后建幂等）
    // ─────────────────────────────────────────────────────────────

    void RebuildMonsterViews()
    {
        ClearMonsterViews();
        if (_run == null || _run.Data == null || _monsterLayer == null) return;
        GridMapData data = _run.Data;
        var loader = MonsterSpriteLoader.Instance;

        for (int i = 0; i < data.cells.Length; i++)
        {
            string id = _run.MonsterIdAt(i);   // 隐形伏击 / 已打赢 → null，不画
            if (id == null) continue;
            int spriteIndex = _run.MonsterSpriteAt(i);
            Sprite sp = loader != null ? loader.LoadMonsterSprite(_run.ChapterId, spriteIndex) : null;
            if (sp == null)
            {
                Debug.LogWarning("[GridMapUI] 地块小怪缺立绘：chapter=" + _run.ChapterId
                                 + " spriteIndex=" + spriteIndex + "（MonsterSpriteRegistry 未配？）");
                continue;
            }

            var go = new GameObject("Monster", typeof(RectTransform), typeof(Image));
            go.transform.SetParent(_monsterLayer, false);
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = TileCenter(i % data.cols, i / data.cols);
            var img = go.GetComponent<Image>();
            img.raycastTarget = false;   // 点击走地块热区（点怪物所在格照样命中）
            ApplyFramePivot(img, sp, MonsterHeightPx, -1f, MonsterMaxWidthPx);   // 底边落格心

            var v = new MonsterView
            {
                img = img,
                rt = rt,
                cellIndex = i,
                flipX = _run.MonsterFlipAt(i),
            };
            ApplyMonsterScale(v, 1f);
            _monsterViews.Add(v);
        }
        SortMonsterDepth();
    }

    void ClearMonsterViews()
    {
        for (int i = 0; i < _monsterViews.Count; i++)
            if (_monsterViews[i].img != null) Destroy(_monsterViews[i].img.gameObject);
        _monsterViews.Clear();
        _pouncePendingCell = -1;
    }

    void SortMonsterDepth()
    {
        _monsterViews.Sort((a, b) => a.cellIndex.CompareTo(b.cellIndex));
        for (int i = 0; i < _monsterViews.Count; i++)
            if (_monsterViews[i].rt != null) _monsterViews[i].rt.SetAsLastSibling();
    }

    // ─────────────────────────────────────────────────────────────
    // 每帧驱动（GridMapUI.Update 挂点）
    // ─────────────────────────────────────────────────────────────

    void TickMonsterViews(float dt)
    {
        if (_monsterViews.Count == 0) return;
        if (_run == null || _run.Data == null) return;
        int cols = _run.Data.cols;

        for (int i = _monsterViews.Count - 1; i >= 0; i--)
        {
            var v = _monsterViews[i];
            if (v.img == null) { _monsterViews.RemoveAt(i); continue; }
            if (v.lunging) continue;   // 扑击协程接管位置/颜色/缩放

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

            // 入图涟漪：等遮罩期间先藏住，起波后随所在格一起出现，收波后满显
            float appear = 1f;
            if (_rippleWaitCo != null) appear = 0f;
            else if (_ripplePlaying)
                appear = Mathf.Clamp01(AppearAtDistance(
                    RippleDistanceOf(v.cellIndex % cols, v.cellIndex / cols), _rippleTime));
            ApplyMonsterScale(v, appear);
        }
    }

    /// <summary>按朝向 + 显现度写缩放（flipX 靠 x 取负实现；appear 0 = 藏到看不见）。</summary>
    void ApplyMonsterScale(MonsterView v, float appear)
    {
        if (v.rt == null) return;
        float sign = v.flipX ? -1f : 1f;
        v.rt.localScale = new Vector3(sign * appear, appear, 1f);
    }

    // ─────────────────────────────────────────────────────────────
    // 扑击（run.OnMonsterPounce → 进战斗前播一次）
    // ─────────────────────────────────────────────────────────────

    void OnMonsterPounceUi(int cellIndex)
    {
        _pouncePendingCell = cellIndex;
    }

    /// <summary>
    /// 【2026-12-07】遭遇战横条之前先播可见怪扑击（隐形伏击没有实体，直接跳过）：
    /// 朝玩家格方向冲一下（带红闪）再退回原位，然后照旧走进战斗。
    /// </summary>
    IEnumerator CoMonsterPounceIfAny(GridMapRun.BattleAsk ask)
    {
        int idx = _pouncePendingCell;
        _pouncePendingCell = -1;
        if (idx < 0 || idx != ask.cellIndex || _run == null) yield break;   // 不是小怪触发的战斗

        MonsterView v = null;
        for (int i = 0; i < _monsterViews.Count; i++)
            if (_monsterViews[i].cellIndex == idx) { v = _monsterViews[i]; break; }
        if (v == null || v.rt == null || v.img == null) yield break;   // 迷雾没建 / 已被清

        v.lunging = true;
        Vector2 from = v.rt.anchoredPosition;
        Vector2 dir = TileCenter(_run.CurCol, _run.CurRow) - from;
        if (dir.sqrMagnitude < 1f) dir = Vector2.down;
        dir.Normalize();
        Color red = new Color(1f, 0.45f, 0.45f, 1f);

        float t = 0f;
        while (t < MonsterPounceSec)
        {
            t += Time.unscaledDeltaTime;
            float k = Mathf.Clamp01(t / MonsterPounceSec);
            float f = Mathf.Sin(k * Mathf.PI);   // 0→1→0：冲出去再退回
            v.rt.anchoredPosition = from + dir * (MonsterPounceDist * f);
            v.img.color = Color.Lerp(Color.white, red, f);
            yield return null;
        }
        if (v.rt != null) v.rt.anchoredPosition = from;
        if (v.img != null) v.img.color = Color.white;
        v.lunging = false;
    }
}
