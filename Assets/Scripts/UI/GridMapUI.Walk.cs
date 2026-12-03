using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 格子地图「点击远处 → A* 连续走」的驱动（2026-12-02 主人要求）：
/// 点一下地块，先在目标格常驻战斗式指示器，再沿 A* 一步步走过去（每步 0.2s），
/// 走的时候镜头把玩家拉回屏幕中心；玩家不动时拖拽照常自由看地图。
/// <para>· 每一步都走 GridMapRun.TryWalk 正常结算（战斗/弹窗/迷雾都不是例外）；</para>
/// <para>· 中断条件：战斗请求 / 弹窗 / 再点别处 / 到达终点 / 被拖走时用新目标重算；</para>
/// <para>· A* 复用 GridMapUI.FindPath 的持久缓冲，不每步 new 大数组（八章 3456 格尤其要省）。</para>
/// </summary>
public partial class GridMapUI
{
    /// <summary>每步间隔：0.15~0.25s 区间取 0.2s（主人口径）。</summary>
    const float WalkStepInterval = 0.2f;

    GridMapPlayer _player;
    GridMapTargetMarker _marker;
    Coroutine _walkCo;
    readonly List<int> _walkPath = new List<int>();
    int _walkStep;
    bool _walking;

    /// <summary>Build 后调用：在 Actor 层建玩家棋子，在 Arrows 层建目标指示器（层已由 BuildLayerContainers 建好）。</summary>
    void BuildWalkActors()
    {
        _player = GridMapPlayer.Create(_actorLayer);
        _marker = GridMapTargetMarker.Create(_actorLayer);
    }

    /// <summary>Show / 传送 / 换章：棋子直接落位，不走插值。</summary>
    void ResetWalkActors()
    {
        StopWalk();
        if (_player != null) _player.SnapNextTick();
        if (_marker != null) _marker.Hide();
    }

    /// <summary>点击格子入口：任务格仍走选中逻辑；其余格沿 A* 连续走。</summary>
    public void OnTileClickedWalk(int col, int row, int idx)
    {
        if (_run == null || !_run.Data.InBounds(col, row)) return;

        // 点新目标：停掉旧路径，指示器挪到新目标格
        StopWalk();
        List<int> path = FindPath(_run.CurCellIndex, idx);
        if (path == null || path.Count < 2) return; // 不可达 / 就在这格：不走

        _walkPath.Clear();
        _walkPath.AddRange(path);
        _walkStep = 1;
        Vector2 goal = TileCenter(col, row);
        if (_marker != null)
        {
            _marker.MoveTo(goal);
            _marker.Show();
        }
        _walkCo = StartCoroutine(CoWalk());
    }

    IEnumerator CoWalk()
    {
        _walking = true;
        while (_walkStep < _walkPath.Count)
        {
            yield return new WaitForSecondsRealtime(WalkStepInterval);

            // 中途被拖走 / 状态失效：停（不硬拉玩家）
            if (_run == null || _player == null || gameObject == null) break;

            int idx = _walkPath[_walkStep];
            int cols = _run.Data.cols;
            int col = idx % cols;
            int row = idx / cols;

            // 每步都走领域逻辑；失败（锁区/体力/任务门）就停，指示器留在原地让玩家看见卡在哪
            if (!_run.TryWalk(col, row)) break;

            _walkStep++;
            if (_marker != null)
            {
                if (_walkStep < _walkPath.Count)
                {
                    int ni = _walkPath[_walkStep];
                    _marker.MoveTo(TileCenter(ni % cols, ni / cols));
                }
                else _marker.Hide();
            }
        }
        _walking = false;
        _walkCo = null;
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
        if (_marker != null) _marker.Hide();
    }

    /// <summary>Update 里调：棋子插值跟随；走路中把镜头平滑拉回玩家居中。</summary>
    void TickWalkActors(float dt)
    {
        if (_run == null || _player == null) return;
        Vector2 center = TileCenter(_run.CurCol, _run.CurRow);
        _player.Tick(center, dt);

        if (_walking && _content != null)
        {
            Vector2 want = -center;
            float t = 1f - Mathf.Exp(-10f * Mathf.Max(0f, dt));
            _content.anchoredPosition = Vector2.Lerp(_content.anchoredPosition, want, t);
            ClampContent();
            RefreshVisibleTiles();
        }
    }
}
