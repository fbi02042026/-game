using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 格子地图玩家名牌（2026-12-06 主人拍板「主界面的玩家头像名称经验复制过来」）。
/// <para>· 直接克隆主界面 GuildHallUI 下的「玩家名牌」现成子树（金框 + 头像1 三件套 + Name + Level），
///   外观与主界面 1:1，不另画一套；主界面节点名是 Unicode 转义（\u73A9\u5BB6\u540D\u724C），按名字查即可。</para>
/// <para>· 数据出口同 GuildHallUI.RefreshNameplate：名字 = StoryProgress.GetPlayerName()、
///   等级 = LevelSystem.CurrentLevel、头像 = AvatarDefs.HireIdOf(CurrentSlot()) 交给 AvatarNodeUI.BindPrefabNode。</para>
/// <para>· 挂在 GridMapHud 下（不是 _content），拖图时不动；地图 Hide 随 HUD 一起收掉，无需归还。</para>
/// </summary>
public class GridMapNameplate : MonoBehaviour
{
    const string PlateNode = "玩家名牌";
    const float RefreshInterval = 0.5f;

    Text _name;
    Text _level;
    Transform _avatarRoot;
    string _lastHireId;
    float _timer;

    static readonly Vector3[] _corners = new Vector3[4];

    /// <summary>从主界面实例克隆一棵名牌到 parent，按主界面世界矩形落位。</summary>
    public static GridMapNameplate Create(Transform parent)
    {
        var hall = GuildHallUI.Instance;
        if (hall == null)
        {
            Debug.LogError("[GridMapNameplate] 主界面实例不存在，名牌无法克隆（不兜底）");
            return null;
        }
        var src = FindDeep(hall.transform, PlateNode) as RectTransform;
        if (src == null)
        {
            Debug.LogError("[GridMapNameplate] 主界面下找不到「玩家名牌」节点（不兜底）");
            return null;
        }

        var go = Instantiate(src.gameObject, parent, false);
        go.name = "GridMapNameplate";
        var rt = go.GetComponent<RectTransform>();
        var host = parent as RectTransform;
        if (host == null)
        {
            Debug.LogError("[GridMapNameplate] 宿主不是 RectTransform，名牌落位失败（不兜底）");
            return null;
        }

        src.GetWorldCorners(_corners);
        Vector3 worldTopLeft = _corners[1];
        float sx = Mathf.Abs(host.lossyScale.x); if (sx < 1e-4f) sx = 1e-4f;
        float sy = Mathf.Abs(host.lossyScale.y); if (sy < 1e-4f) sy = 1e-4f;
        // src.lossyScale 已含名牌自身 scale（主人手摆的 1.1），克隆后 rt.localScale 沿用同一值，
        // 换算尺寸时必须把它除掉，否则 1.1 会被乘两次、名牌放大一圈。
        float ownX = Mathf.Abs(src.localScale.x); if (ownX < 1e-4f) ownX = 1e-4f;
        float ownY = Mathf.Abs(src.localScale.y); if (ownY < 1e-4f) ownY = 1e-4f;
        float kx = Mathf.Abs(src.lossyScale.x) / (sx * ownX);
        float ky = Mathf.Abs(src.lossyScale.y) / (sy * ownY);

        // 保留名牌根节点自身 scale（主人手摆的 1.1），只按两 Canvas 的世界缩放差换算尺寸；
        // 子节点局部坐标原样跟随，外观与主界面一致。
        rt.anchorMin = rt.anchorMax = new Vector2(0f, 1f);
        rt.pivot = new Vector2(0f, 1f);
        rt.localScale = src.localScale;
        rt.sizeDelta = new Vector2(src.rect.width * kx, src.rect.height * ky);

        var hostRect = host.rect;
        Vector2 anchorOrigin = new Vector2(
            hostRect.width * (0f - host.pivot.x),
            hostRect.height * (1f - host.pivot.y));
        rt.anchoredPosition = (Vector2)host.InverseTransformPoint(worldTopLeft) - anchorOrigin;

        var plate = go.AddComponent<GridMapNameplate>();
        plate.Bind(rt);
        return plate;
    }

    void Bind(Transform plate)
    {
        var nameT = FindDeep(plate, "Name");
        var levelT = FindDeep(plate, "Level");
        if (nameT != null) _name = nameT.GetComponent<Text>();
        if (levelT != null) _level = levelT.GetComponent<Text>();
        if (_name == null || _level == null)
            Debug.LogError("[GridMapNameplate] 克隆的名牌缺 Name/Level 文本（不兜底）");

        _avatarRoot = FindDeep(plate, "头像1");
        if (_avatarRoot == null)
            Debug.LogError("[GridMapNameplate] 克隆的名牌缺「头像1」节点（不兜底）");

        _timer = RefreshInterval;   // 首刷延半拍，等存档与任务系统就绪
        Refresh();
    }

    void Update()
    {
        _timer -= Time.unscaledDeltaTime;
        if (_timer > 0f) return;
        _timer = RefreshInterval;
        Refresh();
    }

    void Refresh()
    {
        if (_name != null) _name.text = StoryProgress.GetPlayerName();
        // 【2026-12-11 主人改口径】等级不再外显，改显冒险执照（F级/E级…）；执照靠考核，不随等级自动变
        if (_level != null) _level.text = LicenceSystem.Name;

        if (_avatarRoot == null) return;
        string hireId = AvatarDefs.HireIdOf(AvatarDefs.CurrentSlot());
        if (_lastHireId == hireId) return;   // 三件套只在换头像时重绑，避免每 0.5s 重刷图
        _lastHireId = hireId;
        AvatarNodeUI.BindPrefabNode(_avatarRoot, hireId);
    }

    static Transform FindDeep(Transform root, string name)
    {
        if (root.name == name) return root;
        for (int i = 0; i < root.childCount; i++)
        {
            var r = FindDeep(root.GetChild(i), name);
            if (r != null) return r;
        }
        return null;
    }
}
