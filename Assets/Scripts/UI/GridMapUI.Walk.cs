using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 格子地图「点击远处 → A* 连续走」的驱动（2026-12-02 主人要求，12-03 改圆点）：
/// 点一下地块：① 目标格播一次落下缩小标记（GridMapTargetMarker，短暂后消失）；
/// ② 沿 A* 铺一条均匀圆点路径；③ 玩家每走一步消一个点。镜头走路时把玩家拉回屏幕中心。
/// <para>· 每一步都走 GridMapRun.TryWalk 正常结算（战斗/弹窗/迷雾都不是例外）；</para>
/// <para>· 中断条件：战斗请求 / 弹窗 / 再点别处 / 到达终点 / 被拖走时用新目标重算；</para>
/// <para>· A* 复用 GridMapUI.FindPath 的持久缓冲，不每步 new 大数组（八章 3456 格尤其要省）。</para>
/// </summary>
public partial class GridMapUI
{
    /// <summary>
    /// 每步间隔：2026-12-04 主人定稿「一格走到另一格约 1.5 秒」，0.48s → 1.5s。
    /// internal 供 GridMapPlayer 取同一真源算匀速速度（135/间隔≈90px/s），避免两处数字对不上。
    /// </summary>
    internal const float WalkStepInterval = 1.5f;

    GridMapPlayer _player;
    GridMapTargetMarker _marker;
    Coroutine _walkCo;
    readonly List<int> _walkPath = new List<int>();
    int _walkStep;
    bool _walking;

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

        // 点新目标：停掉旧路径；点击落点标记已在 OnTileClicked 播过，这里只铺圆点
        StopWalk();
        List<int> path = FindPath(_run.CurCellIndex, idx);
        if (path == null || path.Count < 2)
        {
            Debug.Log("[GridMapUI] OnTileClickedWalk: 路径不可达 start=" + _run.CurCellIndex + " goal=" + idx + " pathCount=" + (path == null ? 0 : path.Count));
            ClearPath();   // 不可达 / 就在这格：不走，但把上一次的圆点清掉
            return;
        }
        Debug.Log("[GridMapUI] OnTileClickedWalk: 找到路径 start=" + _run.CurCellIndex + " goal=" + idx + " 长度=" + path.Count);

        _walkPath.Clear();
        _walkPath.AddRange(path);
        _walkStep = 1;
        DrawPathDots(path);   // 从玩家到目的地一条均匀圆点，走一步由 OnRunCellEntered 消一个
        _walkCo = StartCoroutine(CoWalk());
    }

    IEnumerator CoWalk()
    {
        _walking = true;
        // 【2026-12-05 主人反馈「点击格子后玩家得呆半天才开始走，应该立即走」】
        // 第一步立即走，不等间隔；1.5s/步只用于步与步之间（主人定稿的步频，不动）。
        if (!StepOnce())
        {
            _walking = false;
            _walkCo = null;
            yield break;
        }
        while (_walkStep < _walkPath.Count)
        {
            yield return new WaitForSecondsRealtime(WalkStepInterval);

            // 中途被拖走 / 状态失效：停（不硬拉玩家）
            if (_run == null || _player == null || gameObject == null) break;
            if (!StepOnce()) break;
        }
        _walking = false;
        _walkCo = null;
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
        // 不在这里 Hide 点击标记：OnTileClicked 刚播的落点动画要让它自己播完。
    }

    /// <summary>Update 里调：棋子插值跟随；走路中把镜头平滑拉回玩家居中。</summary>
    void TickWalkActors(float dt)
    {
        if (_run == null || _player == null) return;
        Vector2 center = TileCenter(_run.CurCol, _run.CurRow);
        _player.Tick(center, dt, _walking);

        if (_walking && _content != null)
        {
            // 屏幕位置 = ap + 格心×scale；走路跟随也要按同一 scale 反算，放大后玩家才真在屏幕中心
            Vector2 want = -center * ContentScale();
            float t = 1f - Mathf.Exp(-10f * Mathf.Max(0f, dt));
            Vector2 prev = _content.anchoredPosition;
            _content.anchoredPosition = Vector2.Lerp(_content.anchoredPosition, want, t);
            ClampContent();
            // 【2026-12-05 修闪烁】content 位置几乎没变时跳过 RefreshVisibleTiles：
            // 每帧都回收/重绑视口边缘格子会导致空地块一闪一闪。
            // 位移 < 0.5px 视为没动，不刷。
            if ((_content.anchoredPosition - prev).sqrMagnitude > 0.25f)
                RefreshVisibleTiles();
        }
    }
}
