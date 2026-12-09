using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 【2026-12-09 新挂机界面·任务栏】主人把旧三行（主线/支线/日常）合成一行，
/// 本组件只负责这一行：从 QuestBarData 唯一出口取「当前该做的那条任务」，
/// 文案口径照抄主界面 QuestBarBinder（去括号尾巴、20 字截断、统一 18 号），
/// 点「前往」按任务类型走 QuestJumpRouter 既有路由，不复制任何跳转逻辑。
/// 节点（主人已摆）：任务栏/panl/{Dim,折叠,Tile,主线/{Icon,Name,Info,前往}}。
/// </summary>
public class AdventureQuestBar : MonoBehaviour
{
    const string BarPanel = "panl";
    const string RowMain = "panl/主线";
    const string PathName = "panl/主线/Name";
    const string PathInfo = "panl/主线/Info";
    const string PathGo = "panl/主线/前往";
    const string PathFold = "panl/折叠";
    const float RefreshInterval = 0.5f;
    const int InfoFontSize = 18;
    const int InfoMaxChars = 20;

    enum QuestKind { None, Main, Side, Daily }

    Transform _panel, _foldTf;
    Text _name, _info;
    Button _go, _fold;
    QuestKind _kind;
    MainQuestDef _mainDef;
    DailyQuestView _daily;
    float _timer;
    bool _collapsed;

    void Awake()
    {
        _panel = transform.Find(BarPanel);
        var row = transform.Find(RowMain);
        var nameTf = transform.Find(PathName);
        var infoTf = transform.Find(PathInfo);
        var goTf = transform.Find(PathGo);
        _foldTf = transform.Find(PathFold);
        if (_panel == null || row == null || nameTf == null || infoTf == null || goTf == null || _foldTf == null)
        {
            Debug.LogError("[AdventureQuestBar] 任务栏节点缺失（panl/主线/Name/Info/前往/折叠），本栏不渲染（不兜底）");
            enabled = false;
            return;
        }

        _name = nameTf.GetComponent<Text>();
        _info = infoTf.GetComponent<Text>();
        _fold = _foldTf.GetComponent<Button>();
        // 「前往」预制体只摆了 Image，按钮在代码里补（同 GridMapQuestBar.BindRow 口径）。
        var goGraphic = goTf.GetComponent<Graphic>();
        if (goGraphic != null) goGraphic.raycastTarget = true;
        _go = goTf.GetComponent<Button>() ?? goTf.gameObject.AddComponent<Button>();
        if (_name == null || _info == null || _fold == null)
        {
            Debug.LogError("[AdventureQuestBar] 任务栏组件缺失（Text/Button），本栏不渲染（不兜底）");
            enabled = false;
            return;
        }

        _go.onClick.AddListener(OnGoClicked);
        _fold.onClick.AddListener(OnFoldClicked);
        _timer = RefreshInterval;
    }

    void Update()
    {
        _timer -= Time.unscaledDeltaTime;
        if (_timer > 0f) return;
        _timer = RefreshInterval;
        Refresh();
    }

    /// <summary>按任务设定挑「当前该做的那一条」：主线优先，其次支线、日常，都没有给完成态。</summary>
    void Refresh()
    {
        if (SaveSystem.Instance == null || SaveSystem.Instance.Data == null) return;
        var snap = QuestBarData.Build();   // 唯一数据出口；支线补掷由 QuestBarBinder 的轮询负责，这里只读不写

        if (snap.main != null)
        {
            _kind = QuestKind.Main;
            _mainDef = snap.main.def;
            _name.text = _mainDef.title;
            SetInfo(snap.main.Desc);
        }
        else if (snap.side != null)
        {
            _kind = QuestKind.Side;
            _name.text = snap.side.Value.name;
            SetInfo(snap.side.Value.desc);
        }
        else if (snap.daily.HasValue)
        {
            _kind = QuestKind.Daily;
            _daily = snap.daily.Value;
            _name.text = _daily.title;
            SetInfo(_daily.desc);
        }
        else
        {
            _kind = QuestKind.None;
            _name.text = "当前任务";
            SetInfo("本章任务已完成");
        }
    }

    /// <summary>照抄主界面口径：超长截断 + 统一字号，不按字数分档。</summary>
    void SetInfo(string desc)
    {
        string s = desc ?? "";
        if (s.Length > InfoMaxChars) s = s.Substring(0, InfoMaxChars - 1) + "…";
        _info.text = s;
        _info.fontSize = InfoFontSize;
    }

    /// <summary>「前往」按当前任务类型走既有路由；路由失败给一条 toast，绝不让点击没反应。</summary>
    void OnGoClicked()
    {
        bool ok;
        switch (_kind)
        {
            case QuestKind.Main:
                ok = QuestJumpRouter.GoMain(_mainDef);
                break;
            case QuestKind.Side:
                ok = QuestJumpRouter.GoChapter(0);   // 支线岛槽在冒险页，切过去按当前章定位
                break;
            case QuestKind.Daily:
                ok = QuestJumpRouter.GoDaily(_daily);
                break;
            default:
                ok = QuestJumpRouter.GoChapter(0);
                break;
        }
        if (!ok) UIManager.Instance?.ShowToast("目标界面暂不可用");
    }

    /// <summary>折叠只藏内容，保留折叠按钮本身可再次点开。</summary>
    void OnFoldClicked()
    {
        _collapsed = !_collapsed;
        for (int i = 0; i < _panel.childCount; i++)
        {
            var child = _panel.GetChild(i);
            if (child == _foldTf) continue;
            child.gameObject.SetActive(!_collapsed);
        }
    }
}
