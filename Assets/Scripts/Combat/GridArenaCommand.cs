using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;

/// <summary>
/// 俯视竞技场指挥系统（2026-12-03 主人拍板）：
/// - 按住拖动 = 拖拽镜头看场地别的位置（镜头不锁玩家、不自动跟随）；
/// - 轻点地面 = 玩家和佣兵整队一起移动到指定地点（走位段不索敌不攻击，到位交还自动战斗）；
/// - 点在 UI 上不生效。仅 <see cref="GridArena.Active"/> 时工作，由 presenter 挂载、退出销毁。
/// </summary>
public sealed class GridArenaCommand : MonoBehaviour
{
    /// <summary>移动指令目标（世界坐标）；null = 无指令。</summary>
    public static Vector3? MoveTarget;
    /// <summary>指令代次：每下发一次 +1，单位按代次认领新指令。</summary>
    public static int MoveOrderGen;
    /// <summary>镜头中心可移动范围（世界坐标 X/Y 上下限）。</summary>
    public static Vector2 CamMin = new Vector2(-999f, -999f);
    public static Vector2 CamMax = new Vector2(999f, 999f);

    const float DragThresholdPx = 14f;   // 位移超过该像素数视为拖拽镜头
    const float WorldZFallback = 0f;

    Camera _cam;
    Transform _zRef;             // 取战斗世界 z（unitRoot）
    bool _pressing;
    bool _dragConfirmed;
    Vector2 _pressScreen;
    Vector3 _camPosAtPress;
    float _worldZ;

    public static void ResetAll()
    {
        MoveTarget = null;
        MoveOrderGen = 0;
        CamMin = new Vector2(-999f, -999f);
        CamMax = new Vector2(999f, 999f);
    }

    void Update()
    {
        if (!GridArena.Active) return;
        if (_cam == null)
        {
            _cam = Camera.main;
            if (_cam == null) return;
        }
        if (_zRef == null)
        {
            var bm = BattleManager.Instance;
            _zRef = bm != null ? bm.unitRoot : null;
        }
        _worldZ = _zRef != null ? _zRef.position.z : WorldZFallback;

        bool pressed, released;
        Vector2 screenPos;
        if (Input.touchCount > 0)
        {
            var t = Input.GetTouch(0);
            pressed = t.phase == TouchPhase.Began;
            released = t.phase == TouchPhase.Ended || t.phase == TouchPhase.Canceled;
            screenPos = t.position;
        }
        else
        {
            pressed = Input.GetMouseButtonDown(0);
            released = Input.GetMouseButtonUp(0);
            screenPos = Input.mousePosition;
        }

        if (pressed)
        {
            _pressing = !IsOverUi(screenPos);
            _dragConfirmed = false;
            _pressScreen = screenPos;
            _camPosAtPress = _cam.transform.position;
        }
        else if (_pressing && !released)
        {
            if (!_dragConfirmed && Vector2.Distance(screenPos, _pressScreen) > DragThresholdPx)
                _dragConfirmed = true;
            if (_dragConfirmed)
            {
                // 拖拽平移镜头：屏幕像素位移 → 世界位移（正交，屏高像素对应 2×ortho 世界单位）
                float worldPerPx = (_cam.orthographicSize * 2f) / Mathf.Max(1f, Screen.height);
                Vector3 target = _camPosAtPress + new Vector3(
                    -(screenPos.x - _pressScreen.x) * worldPerPx,
                    -(screenPos.y - _pressScreen.y) * worldPerPx, 0f);
                target.x = Mathf.Clamp(target.x, CamMin.x, CamMax.x);
                target.y = Mathf.Clamp(target.y, CamMin.y, CamMax.y);
                _cam.transform.position = new Vector3(target.x, target.y, _cam.transform.position.z);
            }
        }
        else if (released && _pressing)
        {
            _pressing = false;
            if (!_dragConfirmed && !IsOverUi(screenPos))
            {
                // 轻点地面 = 整队走位指令
                Vector3 wp = _cam.ScreenToWorldPoint(new Vector3(screenPos.x, screenPos.y, -_cam.transform.position.z + _worldZ));
                // 落点钳到可行走场地（车道半宽 + 前进上下界），不跟镜头拖拽余量混用
                float halfX = Mathf.Max(0.5f, GridArena.LaneHalf - 0.4f);
                wp.x = Mathf.Clamp(wp.x, GridArena.CenterX - halfX, GridArena.CenterX + halfX);
                wp.y = Mathf.Clamp(wp.y, GridArena.MinForward + 0.4f, GridArena.MaxForward - 0.4f);
                wp.z = _worldZ;
                MoveTarget = wp;
                MoveOrderGen++;
            }
        }
    }

    /// <summary>指针是否悬在 UI 上（按住 UI 按钮/面板时不抢镜头、不下指令）。</summary>
    static bool IsOverUi(Vector2 screenPos)
    {
        if (EventSystem.current == null) return false;
        var ped = new PointerEventData(EventSystem.current) { position = screenPos };
        var results = new List<RaycastResult>();
        EventSystem.current.RaycastAll(ped, results);
        return results.Count > 0;
    }
}
