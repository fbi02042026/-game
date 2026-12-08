using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 格子地图「点击远处 → A* 连续走」的驱动（2026-12-02 主人要求，12-03 改圆点）：
/// 点一下地块：① 目标格播一次落下缩小标记（GridMapTargetMarker，短暂后消失）；
/// ② 沿 A* 铺一条均匀圆点路径（整条常驻，走完统一清）；③ 镜头走路时不强制回中。
/// <para>· 每一步都走 GridMapRun.TryWalk 正常结算（战斗/弹窗/迷雾都不是例外）；</para>
/// <para>· 中断条件：战斗请求 / 弹窗 / 再点别处 / 到达终点 / 被拖走时用新目标重算；</para>
/// <para>· A* 复用 GridMapUI.FindPath 的持久缓冲，不每步 new 大数组（八章 3456 格尤其要省）。</para>
/// </summary>
public partial class GridMapUI
{
    /// <summary>
    /// 【2026-12-04 主人定稿「一格走到另一格约 1.5 秒」】历史步频常量。
    /// 【2026-12-06 主人拍板「不要分步感 连续走不停顿」】不再用于步进——CoWalk 改为
    /// 棋子到达格心后立即走下一步，速度由 GridMapPlayer.WalkSpeed(60px/s) 决定。
    /// 常量保留供 GridMapPlayer 注释引用，不删（铁律 18）。
    /// </summary>
    internal const float WalkStepInterval = 1.5f;

    GridMapPlayer _player;
    GridMapTargetMarker _marker;
    Coroutine _walkCo;
    readonly List<int> _walkPath = new List<int>();
    int _walkStep;
    bool _walking;
    /// <summary>走路期间触发的战斗请求先缓存：棋子走到触发格（动画到位）后再转发给桥接。</summary>
    GridMapRun.BattleAsk _deferredBattleAsk;
    bool _hasDeferredBattle;
    /// <summary>【2026-12-07 主人「到了任务点的地块再触发弹窗」】走路中踩到的告知格延后到棋子走到格心再弹：
    /// OnRunCellEntered 只记格号，CoWalk 到达该格格心后调 FlushPendingNotice 真弹。</summary>
    int _pendingNoticeIdx = -1;
    GridCell _pendingNoticeCell;
    bool _hasPendingNotice;

    /// <summary>Build 后调用：在 Actor 层建玩家棋子和点击落点标记（层已由 BuildLayerContainers 建好）。</summary>
    void BuildWalkActors()
    {
        _player = GridMapPlayer.Create(_actorLayer);
        _marker = GridMapTargetMarker.Create(_actorLayer);
    }

    /// <summary>Show / 传送 / 换章：棋子直接落位，不走插值。</summary>
    void ResetWalkActors(GridMapCostumeSnapshot costume = null)
    {
        StopWalk();
        if (_player != null)
        {
            // 【2026-12-03】Create 时默认隐藏，Show/传送/换章在这里统一显示并落位
            // （此前全项目无人调 Show()，棋子从来没显示过 —— 走路动画也因此看不见）。
            _player.SetCostumeOverride(costume);   // 回城用战斗快照；新章传 null 读当前背包
            _player.Show();
            _player.SnapNextTick();
        }
        if (_marker != null) _marker.Hide();
    }

    /// <summary>点击格子入口：任务格仍走选中逻辑；其余格沿 A* 连续走。</summary>
    public void OnTileClickedWalk(int col, int row, int idx)
    {
        if (_run == null || !_run.Data.InBounds(col, row)) return;

        // 【2026-12-06 主人拍板「不用切换路线弹窗，直接改路线」】走路中点击新地点：
        // 立即按玩家点击的新地点重铺 A*，点哪走哪，不再弹「是否切换」确认。
        StartWalkTo(idx);
    }

    /// <summary>铺 A* 路径并启动连续走（不停顿，到格心立即走下一步）。</summary>
    void StartWalkTo(int idx)
    {
        StopWalk();
        // 【2026-12-06 修「待机滑步」】StopWalk 把 _walking 置 false，但新 CoWalk 要下一帧才跑：
        // 这一帧 TickWalkActors 拿到 walking=false → 棋子切 IDLE 动画，位置却还在朝旧目标滑 → 看着就是待机滑步。
        // 这里立刻拉回 true，CoWalk 首行再写一次也无妨，保证重启期间动画不闪 IDLE。
        _walking = true;
        // 【2026-12-06 主人报「点击地块还是没有出现路线」】闲置 3 秒自动指引(_autoGuide 未手动触发)
        // 会在玩家走第一步时 ClearPath，把点击刚铺的整条圆点清掉（路线只闪一帧）。
        // 手动点格 = 接管指引：作废闲置指引，路线保留到走完（手动指引走 ApplyQuestGuide 那条路，不从这里进）。
        _autoGuide = false;
        _guideManuallyTriggered = false;
        ClearPath();
        List<int> path = FindPath(_run.CurCellIndex, idx);
        if (path == null || path.Count < 2)
        {
            // 【2026-12-08 主人「走到一半点当前格会一直在当前格走」】这条分支不会启动 CoWalk，
            // 上面第 78 行为防 IDLE 闪烁先置的 _walking=true 必须在这里还原，否则没有协程在跑，
            // TickWalkActors 却一直拿 walking=true → 棋子原地播 MOVE 动画 + 踩地抖，看着像卡住一直走。
            _walking = false;
            Debug.Log("[GridMapUI] OnTileClickedWalk: 路径不可达 start=" + _run.CurCellIndex + " goal=" + idx + " pathCount=" + (path == null ? 0 : path.Count));
            ClearPath();   // 不可达 / 就在这格：不走，但把上一次的圆点清掉
            _questCardRequestIdx = -1;   // 【2026-12-07】走不过去：作废「到达强制弹任务卡」请求
            // 【2026-12-06 主人报「点了没反应」】点自己脚下那格＝静默（pathCount=1 这类），不弹「走不过去」；
            // 真不可达（隔着山/堵死）才给玩家一句反馈，别让点击看起来像失灵。
            if (idx == _run.CurCellIndex) return;
            NotifyUnreachable();
            return;
        }
        Debug.Log("[GridMapUI] OnTileClickedWalk: 找到路径 start=" + _run.CurCellIndex + " goal=" + idx + " 长度=" + path.Count);

        _walkPath.Clear();
        _walkPath.AddRange(path);
        _walkStep = 1;
        DrawPathDots(path);   // 从玩家到目的地一条均匀圆点，整条常驻，由 EndWalk 收尾统一清
        _walkCo = StartCoroutine(CoWalk());
    }

    /// <summary>
    /// 【2026-12-06 主人报「点了没反应」】点了一个走不过去的格子 → 弹一条普通 toast 告知。
    /// 单一出口：Walk.cs 与 Confirm.cs 两处不可达分支都走这里，不各拼一遍文案。
    /// 口吻走 Plain 普通提示（与 GridMapUI.RouteHints 现有提示同款），不带看板娘傲娇尾巴。
    /// </summary>
    void NotifyUnreachable()
    {
        UIManager.Instance?.ShowToast("那边过不去，换条路试试。");
    }

    IEnumerator CoWalk()
    {
        _walking = true;
        // 先让圆点渲染一帧再起步，短路径也能看清整条路线（路线不再边走边消）。
        yield return null;
        // 【2026-12-06 修「待机滑步 / 坐标偏移」】走路中途点新地块时，棋子视觉还卡在两格之间：
        // 先等它走到当前逻辑格心，再走第一步，避免从半路直接斜滑到新路线第一格（看着像滑步 + 落点偏移）。
        // 站定起步时 HasReachedTarget 已 true，不进循环，不影响原"立即走第一步"手感。
        if (_player != null)
        {
            while (!_player.HasReachedTarget())
            {
                if (_run == null || _player == null || gameObject == null) { EndWalk(false); yield break; }
                yield return null;
            }
        }
        // 第一步立即走，不等间隔
        if (!StepOnce())
        {
            EndWalk(false);   // 失败：保留整条圆点，让玩家看见卡在哪
            yield break;
        }
        yield return null;   // 让 TickWalkActors 更新棋子目标到新格心

        // 【2026-12-06 主人拍板「不要分步感 连续走不停顿」】
        // 不再 yield 1.5s 等间隔——棋子到达当前格心后立即走下一步，连续不停顿。
        while (_walkStep < _walkPath.Count)
        {
            // 等棋子走到当前格心
            while (_player != null && !_player.HasReachedTarget())
                yield return null;

            // 中途被拖走 / 状态失效：停（不硬拉玩家）
            if (_run == null || _player == null || gameObject == null) break;
            // 【2026-12-06】这一步踩到战斗格：不再往后走，等棋子走到该格格心再开战（见 EndWalk）。
            if (_hasDeferredBattle) break;
            // 【2026-12-07】棋子已走到上一格格心 → 该格的告知窗此时才真弹；
            // 弹了模态窗就停在原地，不再继续走（与「到达地块再触发」一致）。
            if (FlushPendingNotice()) { EndWalk(true); yield break; }
            if (!StepOnce()) break;
            yield return null;   // 让 TickWalkActors 更新棋子目标到新格心
        }
        // 【2026-12-06 主人反馈「走到一半后又开始停住滑过去的」】
        // 最后一步 StepOnce 后棋子还没走到最终格心就 _walking=false → 动画停但位置还在滑。
        // 等棋子真正到达最终目标格心再收尾。
        if (_player != null)
        {
            while (!_player.HasReachedTarget())
                yield return null;
        }
        FlushPendingNotice();   // 【2026-12-07】终点格的告知窗在走到格心后才弹
        EndWalk(true);
    }

    /// <summary>【2026-12-07】棋子到达当前格心后，弹这一格的告知窗。返回 true = 弹了模态窗，调用方应停步。</summary>
    bool FlushPendingNotice()
    {
        if (!_hasPendingNotice) return false;
        int idx = _pendingNoticeIdx;
        GridCell cell = _pendingNoticeCell;
        _hasPendingNotice = false;
        _pendingNoticeIdx = -1;
        return MaybeShowCellNotice(idx, cell);
    }

    /// <summary>走路收尾 + 转发路上缓存的战斗（此时棋子已到格心，切战斗不会再看到人还在滑）。</summary>
    void EndWalk(bool clearDots)
    {
        _walking = false;
        _walkCo = null;
        if (clearDots && !_autoGuide) ClearPath();
        if (_hasDeferredBattle)
        {
            GridMapRun.BattleAsk ask = _deferredBattleAsk;
            _hasDeferredBattle = false;
            _deferredBattleAsk = default(GridMapRun.BattleAsk);
            ForwardBattle(ask);
        }
    }

    /// <summary>走一步（领域逻辑 TryWalk）；失败（锁区/体力/任务门）返回 false，调用方停。</summary>
    bool StepOnce()
    {
        int idx = _walkPath[_walkStep];
        int cols = _run.Data.cols;
        int col = idx % cols;
        int row = idx / cols;

        // 每步都走领域逻辑；失败就停，剩余圆点留在原地让玩家看见卡在哪
        if (!_run.TryWalk(col, row))
        {
            Debug.Log("[GridMapUI] CoWalk: TryWalk失败 col=" + col + " row=" + row + " curCol=" + _run.CurCol + " curRow=" + _run.CurRow);
            return false;
        }

        // 【2026-12-06 主人拍板「只有点击地块后出现的箭头有地块下沉，玩家踩到地块不要有下沉」】
        // 走路踩到格不再 PlayStepSink；点击反馈的下沉只在 OnTileClicked / ShowWalkConfirm 回调里触发。

        _walkStep++;
        return true;
    }

    void StopWalk()
    {
        if (_walkCo != null)
        {
            StopCoroutine(_walkCo);
            _walkCo = null;
        }
        _walking = false;
        _walkPath.Clear();
        // 【2026-12-03 主人拍板】走 路 中途改目标/被重置：点过「过去打」的自动迎战作废，
        // 之后踩上可选战斗格回到「迎战 / 绕开」弹窗老流程，不会误开打。
        _autoAcceptOptionalIdx = -1;
        // 【2026-12-06】换路线/重置：路上缓存但未转发的战斗请求一并作废，免得下一趟走完冒出旧战斗。
        _hasDeferredBattle = false;
        _deferredBattleAsk = default(GridMapRun.BattleAsk);
        // 【2026-12-07】改道/重置：还没弹的到达告知作废（格子已经走过，不再补弹）
        _hasPendingNotice = false;
        _pendingNoticeIdx = -1;
        // 不在这里 Hide 点击标记：OnTileClicked 刚播的落点动画要让它自己播完。
    }

    /// <summary>Update 里调：只做棋子插值跟随；镜头不自动回中（2026-12-06 主人拍板）。</summary>
    void TickWalkActors(float dt)
    {
        if (_run == null || _player == null) return;
        Vector2 center = TileCenter(_run.CurCol, _run.CurRow);
        _player.Tick(center, dt, _walking);

        // 【2026-12-06 主人「玩家走的时候不要强制镜头居中」】删掉走路时的 Lerp 回中：
        // 旧实现只在大拖拽(_dragging)时暂停，一松手就 Lerp 回玩家 —— 看着就是「拖了没用、强制居中」。
        // 现在镜头完全由拖拽(OnBeginDrag/OnDrag/OnEndDrag)与进图/传送的 CenterOnPlayer 决定，走路过程不抢镜头。
    }
}
