using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 格子地图页专属 HUD（2026-12-02 主人要求）：顶条玩家头像 + 等级 + 左侧任务条 + 设置按钮。
/// <para>· 不复用 QuestHudBar（它是单例、自带 Canvas sort 260，会跟主界面打架、被地图模态盖住）；</para>
/// <para>· 只读 QuestBarData.Build() 快照与 LevelSystem.CurrentLevel，纯显示不改存档；</para>
/// <para>· 挂在 GridMapUI 的 transform 下（不是 _content），拖拽地图时 HUD 不动。</para>
/// <para>· 【2026-12-03 主人拍板】金币/钻石/体力（含体力加号购买）不再在这里自画，
///   直接借主界面顶条 ResourceStrip（Mode.GoldDiaStamina 三列一排，见 GridMapUI.Show），
///   同图标同数值同加号；本 HUD 原先那份「体力 X/Y」文字随之删除，避免两处显示同一个数。</para>
/// <para>· 设置按钮 = 复用 SettingsPopupUI（城镇口径 SettingsHost.Town），DDOL 弹窗自会盖在地图之上。</para>
/// </summary>
public class GridMapHud : MonoBehaviour
{
    const float AvatarBox = 96f;      // 头像框边长（沿用头像节点 192×180 的量级，缩小到顶条）
    const float TopInset = 12f;
    const float LeftInset = 16f;
    const float BarW = 300f;
    const float BarH = 40f;
    const float RefreshInterval = 0.5f;
    /// <summary>设置按钮尺寸/落位：顶条（约 132 高）之下、地图视口之上，贴右缘。</summary>
    const float SettingsBtnW = 88f;
    const float SettingsBtnH = 44f;
    const float SettingsBtnRight = 16f;
    // 【2026-12-06 修「设置按钮压在体力资源条上」】旧值 80（按钮顶 80、底 124）整段落在资源条
    // （复用大厅 TopBar，底≈132）里，齿轮盖住体力数字。下移到资源条底之下；抽奖币行按此值跟随。
    const float SettingsBtnTop = 140f;
    /// <summary>【2026-12-06 主人拍板】罗盘/诱饵购买价（金币）与持续时间（秒）。</summary>
    const int CompassPrice = 100;
    const int BaitPrice = 100;
    const float ItemDuration = 600f;   // 10 分钟
    /// <summary>罗盘/诱饵图标边长（旧 80×28 扁条，preserveAspect 后可见很小；改 64×64 方形放大）。</summary>
    const float CompassBaitIcon = 64f;

    Text _keyCount;
    Text _gambleCoinText;
    Text _tileBuffText;
    Text _compassTimer;
    Text _baitTimer;
    GridMapNameplate _nameplate;
    GridMapQuestBar _questBar;
    GridMapExploreQuestBar _exploreQuestBar;
    GridMapChapterLabel _chapterLabel;
    GridMapSquadBar _squadBar;
    GridMapLegendBtn _legendBtn;
    float _nextRefresh;

    public static GridMapHud Create(Transform parent)
    {
        var go = new GameObject("GridMapHud", typeof(RectTransform));
        go.transform.SetParent(parent, false);
        var h = go.AddComponent<GridMapHud>();
        var root = go.GetComponent<RectTransform>();
        // 🔴 2026-12-03 修正：原来这里是「居中锚点 + 0 尺寸」，子节点用 (0,1) 锚点挂上去，
        // 结果头像/体力/任务条全挤在屏幕正中间，看起来就像"没有 HUD"。
        // HUD 必须先铺满整个 GridMapUI，子节点才能按屏幕左上角定位。
        root.anchorMin = Vector2.zero;
        root.anchorMax = Vector2.one;
        root.pivot = new Vector2(0.5f, 0.5f);
        root.offsetMin = Vector2.zero;
        root.offsetMax = Vector2.zero;

        // 【2026-12-06 主人拍板「主界面的玩家头像名称经验复制过来」】
        // 整块克隆主界面「玩家名牌」（金框 + 头像1 三件套 + Name + Level），取代原先自画的
        // 96×96 头像 + Lv 角标。外观、数据出口都与主界面同源；不另画一套。
        h._nameplate = GridMapNameplate.Create(go.transform);

        // 【2026-12-06 主人拍板「任务条从主界面复制过来」】用 GridMapQuestBar 克隆主界面完整三行任务栏，
        // 取代原先那行自画简易 QuestBar（外观/数据/美术与主界面同源，点行仍走罗盘指引）。
        h._questBar = GridMapQuestBar.Create(go.transform);

        // 【2026-12-09 主人拍板「探索地图里也统一任务条 名字改成探索」】探索任务条：独立于主线任务条，
        // 显示当前章探索任务（ExploreQuestSystem），点击铺指引圆点指向精英/Boss 格。
        h._exploreQuestBar = GridMapExploreQuestBar.Create(go.transform);

        // 【2026-12-05 钥匙制 / 12-06 换钥匙图标】钥匙计数：任务条下方，显示「钥匙图标 × N」
        var keyRow = new GameObject("KeyRow", typeof(RectTransform));
        keyRow.transform.SetParent(go.transform, false);
        var keyRowRt = keyRow.GetComponent<RectTransform>();
        keyRowRt.anchorMin = keyRowRt.anchorMax = new Vector2(0f, 1f);
        keyRowRt.pivot = new Vector2(0f, 1f);
        keyRowRt.anchoredPosition = new Vector2(LeftInset, -TopInset - AvatarBox - 8f - 60f - 4f);
        keyRowRt.sizeDelta = new Vector2(BarW, 28f);
        var keyIconGo = new GameObject("KeyIcon", typeof(RectTransform), typeof(Image));
        keyIconGo.transform.SetParent(keyRow.transform, false);
        var keyIconRt = keyIconGo.GetComponent<RectTransform>();
        keyIconRt.anchorMin = keyIconRt.anchorMax = new Vector2(0f, 0.5f);
        keyIconRt.pivot = new Vector2(0f, 0.5f);
        keyIconRt.anchoredPosition = Vector2.zero;
        keyIconRt.sizeDelta = new Vector2(30f, 30f);
        var keyIconImg = keyIconGo.GetComponent<Image>();
        keyIconImg.sprite = Resources.Load<Sprite>("UI/Art/设置/钥匙");
        if (keyIconImg.sprite == null) Debug.LogError("[GridMapHud] 缺图: UI/Art/设置/钥匙（不兜底）");
        keyIconImg.preserveAspect = true;
        keyIconImg.raycastTarget = false;
        h._keyCount = MakeText(keyRow.transform, "KeyCount", new Vector2(0f, 1f), new Vector2(0f, 1f),
            new Vector2(34f, 0f), new Vector2(BarW - 34f, 28f), 17, new Color(1f, 0.9f, 0.5f));

        // 【2026-12-06 主人拍板「抽奖币资源条放到地图顶部」】抽奖币计数：右上角设置按钮下方
        // （撤离石门 12-06 已移到左下角，这里的落位仍按设置按钮算，不受影响）
        var gcGo = new GameObject("GambleCoinRow", typeof(RectTransform));
        gcGo.transform.SetParent(go.transform, false);
        var gcRt = gcGo.GetComponent<RectTransform>();
        gcRt.anchorMin = gcRt.anchorMax = new Vector2(1f, 1f);
        gcRt.pivot = new Vector2(1f, 1f);
        gcRt.anchoredPosition = new Vector2(-SettingsBtnRight, -SettingsBtnTop - SettingsBtnH - 8f - 28f);
        gcRt.sizeDelta = new Vector2(120, 28f);
        var gcIconGo = new GameObject("Icon", typeof(RectTransform), typeof(Image));
        gcIconGo.transform.SetParent(gcGo.transform, false);
        var gcIconRt = gcIconGo.GetComponent<RectTransform>();
        gcIconRt.anchorMin = gcIconRt.anchorMax = new Vector2(0f, 0.5f);
        gcIconRt.pivot = new Vector2(0f, 0.5f);
        gcIconRt.anchoredPosition = Vector2.zero;
        gcIconRt.sizeDelta = new Vector2(24f, 24f);
        var gcIconImg = gcIconGo.GetComponent<Image>();
        gcIconImg.sprite = Resources.Load<Sprite>("UI/Art/格子地图/grid_icon_gamble");
        if (gcIconImg.sprite == null) Debug.LogError("[GridMapHud] 缺图: UI/Art/格子地图/grid_icon_gamble（不兜底）");
        gcIconImg.preserveAspect = true;
        gcIconImg.raycastTarget = false;
        h._gambleCoinText = MakeText(gcGo.transform, "GambleCoinText", new Vector2(0f, 1f), new Vector2(0f, 1f),
            new Vector2(28f, 0f), new Vector2(90f, 28f), 16, new Color(1f, 0.85f, 0.4f));
        h._gambleCoinText.alignment = TextAnchor.MiddleLeft;
        // 【2026-12-10 主人拍板「探索地图上只有钻石和探索币两个资源条」】
        // 探索币已并入顶部资源条（ResourceStrip.Mode.DiamondMileage），这行独立计数不再显示，避免同一个数两处双显。
        // 节点保留（不删美术/不改 prefab），只是藏起来；要恢复改回 true 即可。
        gcGo.SetActive(false);

        // 【2026-12-06 主人拍板】屏幕中下常驻一行「当前地块 buff」：站营地显示营地效果，
        // 离开/其它格隐藏。文案口径主人示例「营地恢复血量每秒1%」；效果数值后续再定，先只显示。
        var buffGo = new GameObject("TileBuffRow", typeof(RectTransform), typeof(Text));
        buffGo.transform.SetParent(go.transform, false);
        var buffRt = buffGo.GetComponent<RectTransform>();
        buffRt.anchorMin = buffRt.anchorMax = new Vector2(0.5f, 0f);
        buffRt.pivot = new Vector2(0.5f, 0f);
        buffRt.anchoredPosition = new Vector2(0f, 120f);
        buffRt.sizeDelta = new Vector2(420f, 30f);
        h._tileBuffText = buffGo.GetComponent<Text>();
        h._tileBuffText.font = GameFonts.GetChinese();
        h._tileBuffText.fontSize = 17;
        h._tileBuffText.alignment = TextAnchor.MiddleCenter;
        h._tileBuffText.color = new Color(1f, 0.9f, 0.5f);
        h._tileBuffText.raycastTarget = false;
        buffGo.SetActive(false);

        // 【2026-12-05 遭遇战概率道具 / 12-06 换图标】两个道具按钮：罗盘(×0.5) / 诱饵(×2.0)
        // 【12-06 修「罗盘诱饵和任务条重叠」】任务条已换成主界面三行克隆（主线/支线/日常，各 60 高），
        // 旧 y=-212 只按单行算 → 压在日常行上。按三行任务条高度(60×3)重算，落到任务条之下。
        // 【2026-12-06 主人拍板】点图标弹购买窗（金币购买限时生效），图标放大到 64×64，
        // 购买后在图标下方显示剩余倒计时（mm:ss）。
        const float CompassBaitTop = -TopInset - AvatarBox - 8f - 60f * 3 - 4f - 28f - 4f;
        var compassBtn = MakeIconButton(go.transform, "CompassBtn", "UI/Art/设置/罗盘",
            new Vector2(LeftInset, CompassBaitTop), h.OnCompassClick, false, CompassBaitIcon, CompassBaitIcon);
        var baitBtn = MakeIconButton(go.transform, "BaitBtn", "UI/Art/设置/诱饵",
            new Vector2(LeftInset + CompassBaitIcon + 8f, CompassBaitTop), h.OnBaitClick, false, CompassBaitIcon, CompassBaitIcon);
        h._compassTimer = MakeTimerText(compassBtn, "CompassTimer");
        h._baitTimer = MakeTimerText(baitBtn, "BaitTimer");

        // 章节名（2026-12-04 主人要求）：顶条居中，只显示「第X章」
        h._chapterLabel = GridMapChapterLabel.Create(go.transform);

        // 右侧佣兵队伍卡（2026-12-04 主人要求）：三张竖排，头像+名字+血条
        h._squadBar = GridMapSquadBar.Create(go.transform);

        // 左下角事件图标图例（2026-12-04 主人要求）：问号按钮 + 弹出面板
        h._legendBtn = GridMapLegendBtn.Create(go.transform);

        // 【2026-12-06 主人拍板「撤离按钮放到左下角、规则按钮下面、大一倍」】
        // 原在右上角：88×44 框里石门图 preserveAspect 后可见只有 44×44。现移到左下角贴底，
        // 改成 96×96 → 可见石门大一倍；规则按钮（GridMapLegendBtn）在其正上方 8px 处。
        // 点击仍走 AdventureUI.ExitGridMap() 唯一出口（落盘探索度 → 关地图 → 回城曲）。
        var exitGo = new GameObject("ExitGridButton", typeof(RectTransform), typeof(Image), typeof(Button));
        exitGo.transform.SetParent(go.transform, false);
        var exitRt = exitGo.GetComponent<RectTransform>();
        exitRt.anchorMin = exitRt.anchorMax = new Vector2(0f, 0f);
        exitRt.pivot = new Vector2(0f, 0f);
        exitRt.anchoredPosition = new Vector2(LeftInset, 16f);
        exitRt.sizeDelta = new Vector2(96f, 96f);
        var exitImg = exitGo.GetComponent<Image>();
        exitImg.sprite = Resources.Load<Sprite>("UI/Art/设置/撤离石门");
        if (exitImg.sprite == null) Debug.LogError("[GridMapHud] 缺图: UI/Art/设置/撤离石门（不兜底）");
        exitImg.type = Image.Type.Simple;
        exitImg.preserveAspect = true;
        exitGo.GetComponent<Button>().onClick.AddListener(h.OnExitGrid);

        // 【2026-12-06 主人拍板「最后一个设置按钮换到游戏里那个设置」】地图页新增一颗齿轮设置按钮，
        // 摆在撤离按钮左侧；打开的设置面板走 Town 口径（与游戏里那个设置同一出口 SettingsPopupUI），
        // 但地图页不放删档入口——Open 后清掉 clearDataButton，避免误触删本地存档。
        MakeIconButton(go.transform, "SettingsButton", "UI/Art/设置/齿轮设置",
            new Vector2(-SettingsBtnRight - SettingsBtnW - 8f, -SettingsBtnTop), h.OnOpenSettings, true);
        // 【12-06 主人「设置按钮先隐藏」】节点/点击链保留，只先不显示；以后要开只删这一行。
        go.transform.Find("SettingsButton").gameObject.SetActive(false);

        // 节日/活动入口（2026-12-04 主人要求）：资源条下方小图标，暂用文字按钮占位
        var festGo = new GameObject("FestivalBtn", typeof(RectTransform), typeof(Image), typeof(Button));
        festGo.transform.SetParent(go.transform, false);
        var festRt = festGo.GetComponent<RectTransform>();
        festRt.anchorMin = festRt.anchorMax = new Vector2(1f, 1f);
        festRt.pivot = new Vector2(1f, 1f);
        festRt.anchoredPosition = new Vector2(-SettingsBtnRight, -SettingsBtnTop - SettingsBtnH - 8f);
        festRt.sizeDelta = new Vector2(SettingsBtnW, SettingsBtnH);
        var festImg = festGo.GetComponent<Image>();
        festImg.color = new Color(0f, 0f, 0f, 0.5f);
        var festBtn = festGo.GetComponent<Button>();
        var festTxtGo = new GameObject("Text", typeof(RectTransform), typeof(Text));
        festTxtGo.transform.SetParent(festGo.transform, false);
        var festTxt = festTxtGo.GetComponent<Text>();
        var festTxtRt = festTxt.rectTransform;
        festTxtRt.anchorMin = Vector2.zero;
        festTxtRt.anchorMax = Vector2.one;
        festTxtRt.offsetMin = Vector2.zero;
        festTxtRt.offsetMax = Vector2.zero;
        festTxt.font = GameFonts.GetChinese();
        festTxt.fontSize = 18;
        festTxt.alignment = TextAnchor.MiddleCenter;
        festTxt.color = new Color(1f, 0.85f, 0.4f);
        festTxt.raycastTarget = false;
        festTxt.text = "活动";
        // 【2026-12-06 主人「那个活动图标先隐藏」】入口代码整段保留，只是先不显示；
        // 以后要开只把这一行去掉，不重建节点/接线。
        festGo.SetActive(false);

        go.SetActive(false);
        return h;
    }

    /// <summary>【2026-12-06 主人拍板】点罗盘图标：弹购买窗（金币购买，限时生效）。</summary>
    void OnCompassClick()
    {
        var run = GridMapBattleSession.CurrentRun;
        if (run == null) return;
        // 【2026-12-06 主人「加个倒计时，诱饵过期了能直接买罗盘」】诱饵生效中时拦下，
        // 但把剩余倒计时直接演给玩家看——到期即可购买，不用等 toast 猜。
        if (run.BaitRemain > 0f)
        {
            StaminaConfirmPopup.ShowNotice("诱饵生效中",
                "诱饵剩余 " + FormatRemain(run.BaitRemain) + "，到期后即可购买罗盘。", "知道了", null);
            return;
        }
        bool active = run.CompassRemain > 0f;
        string body = active
            ? "罗盘生效中，剩余 " + FormatRemain(run.CompassRemain) + "。续购延长 " + ItemDuration / 60f + " 分钟。"
            : "花费 " + CompassPrice + " 金币开启罗盘，" + ItemDuration / 60f + " 分钟内遭遇战概率减半。";
        StaminaConfirmPopup.ShowChoice("罗盘", body, active ? "续时 " + CompassPrice + " 金币" : "购买 " + CompassPrice + " 金币", "取消",
            () => BuyItem(run, true, CompassPrice),
            null);
    }

    /// <summary>【2026-12-06 主人拍板】点诱饵图标：弹购买窗（金币购买，限时生效）。</summary>
    void OnBaitClick()
    {
        var run = GridMapBattleSession.CurrentRun;
        if (run == null) return;
        // 同上：罗盘生效中时拦下并显示剩余倒计时。
        if (run.CompassRemain > 0f)
        {
            StaminaConfirmPopup.ShowNotice("罗盘生效中",
                "罗盘剩余 " + FormatRemain(run.CompassRemain) + "，到期后即可购买诱饵。", "知道了", null);
            return;
        }
        bool active = run.BaitRemain > 0f;
        string body = active
            ? "诱饵生效中，剩余 " + FormatRemain(run.BaitRemain) + "。续购延长 " + ItemDuration / 60f + " 分钟。"
            : "花费 " + BaitPrice + " 金币投放诱饵，" + ItemDuration / 60f + " 分钟内遭遇战概率翻倍。";
        StaminaConfirmPopup.ShowChoice("诱饵", body, active ? "续时 " + BaitPrice + " 金币" : "购买 " + BaitPrice + " 金币", "取消",
            () => BuyItem(run, false, BaitPrice),
            null);
    }

    /// <summary>购买唯一出口：金币不足提示不扣。互斥拦截在 OnCompassClick/OnBaitClick 入口（带倒计时提示）。</summary>
    void BuyItem(GridMapRun run, bool compass, int price)
    {
        if (!ResourceWallet.TrySpend(ResourceWallet.ResourceType.Gold, price, save: true, notify: true))
        {
            UIManager.Instance?.ShowToast("金币不够，先攒一攒。");
            return;
        }
        if (compass)
        {
            run.CompassRemain += ItemDuration;   // 续购叠加
            UIManager.Instance?.ShowToast("罗盘已开启：遭遇战概率减半");
        }
        else
        {
            run.BaitRemain += ItemDuration;
            UIManager.Instance?.ShowToast("诱饵已投放：遭遇战概率翻倍");
        }
        RefreshEncounterMultiplier(run);
    }

    /// <summary>按剩余时间刷新遇敌乘数：诱饵优先（×2），其次罗盘（×0.5），都无 = 1.0。</summary>
    static void RefreshEncounterMultiplier(GridMapRun run)
    {
        run.EncounterChanceMultiplier = run.BaitRemain > 0f ? 2.0f
                                     : run.CompassRemain > 0f ? 0.5f : 1.0f;
    }

    /// <summary>秒 → mm:ss（向上取整，最后一秒也看得见）。</summary>
    static string FormatRemain(float sec)
    {
        int total = Mathf.CeilToInt(Mathf.Max(0f, sec));
        int m = total / 60, s = total % 60;
        return m.ToString("00") + ":" + s.ToString("00");
    }

    void OnExitGrid()
    {
        // 唯一出口：AdventureUI.Instance.ExitGridMap() → GridMapUI.Instance.Hide()
        // ExitGridMap 是实例方法，必须走单例 Instance（静态调用会 CS0120）。
        AdventureUI.Instance?.ExitGridMap();
    }

    /// <summary>【2026-12-06 主人拍板】地图页设置：走游戏里同一个 SettingsPopupUI（Town 口径），
    /// 但清掉 clearDataButton，地图页不给删档入口。</summary>
    void OnOpenSettings()
    {
        var panel = SettingsPopupUI.Ensure();
        panel.Open(SettingsHost.Town);
        if (panel.clearDataButton != null) panel.clearDataButton.gameObject.SetActive(false);
    }

    /// <summary>纯图标按钮：一张图 + Button，无底框无文字（对齐主人给的图标组口径）。</summary>
    static RectTransform MakeIconButton(Transform parent, string name, string spritePath, Vector2 pos,
        UnityEngine.Events.UnityAction onClick, bool rightTop = false, float w = 80f, float h = 28f)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(Button));
        go.transform.SetParent(parent, false);
        var rt = go.GetComponent<RectTransform>();
        rt.anchorMin = rt.anchorMax = rightTop ? new Vector2(1f, 1f) : new Vector2(0f, 1f);
        rt.pivot = rightTop ? new Vector2(1f, 1f) : new Vector2(0f, 1f);
        rt.anchoredPosition = pos;
        rt.sizeDelta = new Vector2(rightTop ? SettingsBtnW : w, rightTop ? SettingsBtnH : h);
        var img = go.GetComponent<Image>();
        img.sprite = Resources.Load<Sprite>(spritePath);
        if (img.sprite == null) Debug.LogError("[GridMapHud] 缺图: " + spritePath + "（不兜底）");
        img.type = Image.Type.Simple;
        img.preserveAspect = true;
        go.GetComponent<Button>().onClick.AddListener(onClick);
        return rt;
    }

    /// <summary>【2026-12-06】道具图标下方的倒计时文字（购买后显示 mm:ss，未生效隐藏）。</summary>
    static Text MakeTimerText(RectTransform iconRt, string name)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Text));
        go.transform.SetParent(iconRt, false);
        var rt = go.GetComponent<RectTransform>();
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0f);
        rt.pivot = new Vector2(0.5f, 1f);
        rt.anchoredPosition = new Vector2(0f, -2f);
        rt.sizeDelta = new Vector2(CompassBaitIcon, 20f);
        var t = go.GetComponent<Text>();
        t.font = GameFonts.GetChinese();
        t.fontSize = 14;
        t.alignment = TextAnchor.MiddleCenter;
        t.color = new Color(1f, 0.92f, 0.55f);
        t.raycastTarget = false;
        go.SetActive(false);
        return t;
    }

    static Text MakeText(Transform parent, string name, Vector2 anchor, Vector2 pivot,
        Vector2 pos, Vector2 size, int fontSize, Color color)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Text));
        go.transform.SetParent(parent, false);
        var rt = go.GetComponent<RectTransform>();
        rt.anchorMin = rt.anchorMax = anchor;
        rt.pivot = pivot;
        rt.anchoredPosition = pos;
        rt.sizeDelta = size;
        var t = go.GetComponent<Text>();
        // 团结 2022.3 已移除内建 Arial（GetBuiltinResource 会抛 ArgumentException），
        // 走项目唯一字体出口 GameFonts（fusion-pixel，2026-11-10 主人拍板全项目统一）。
        t.font = GameFonts.GetChinese();
        t.fontSize = fontSize;
        t.color = color;
        t.alignment = TextAnchor.UpperLeft;
        t.horizontalOverflow = HorizontalWrapMode.Wrap;
        t.verticalOverflow = VerticalWrapMode.Truncate;
        t.raycastTarget = false;
        return t;
    }

    public void Show() { gameObject.SetActive(true); Refresh();
        if (_chapterLabel != null) _chapterLabel.Show();
        if (_squadBar != null) _squadBar.Show();
        if (_legendBtn != null) _legendBtn.Show();
        Debug.Log("[GridMapHud] Show active=" + gameObject.activeSelf + " nameplate=" + (_nameplate != null) + " questBar=" + (_questBar != null) + " chapter=" + (_chapterLabel != null) + " squad=" + (_squadBar != null) + " legend=" + (_legendBtn != null));
    }

    /// <summary>【2026-12-05 钥匙制】刷新钥匙计数显示。由 GridMapUI 在发钥匙/花钥匙后调用。</summary>
    public void RefreshKeyCount(int count)
    {
        if (_keyCount != null) _keyCount.text = "× " + count;
    }
    public void Hide()
    {
        if (_chapterLabel != null) _chapterLabel.Hide();
        if (_squadBar != null) _squadBar.Hide();
        if (_legendBtn != null) _legendBtn.Hide();
        gameObject.SetActive(false);
    }

    void Update()
    {
        if (!gameObject.activeSelf) return;
        if (Time.unscaledTime < _nextRefresh) return;
        _nextRefresh = Time.unscaledTime + RefreshInterval;
        Refresh();
    }

    void Refresh()
    {
        // 名牌（头像/名字/等级）由 GridMapNameplate 自管刷新，这里不再单刷 Lv 角标。
        // 【2026-12-06】抽奖币计数轮询
        if (_gambleCoinText != null)
            _gambleCoinText.text = "× " + GridMapUI.GambleCoins;

        // 【2026-12-06】当前地块 buff 行：站营地显示营地效果，其它格隐藏
        if (_tileBuffText != null)
        {
            var run = GridMapBattleSession.CurrentRun;
            bool onCamp = run != null && run.CurCellIndex >= 0
                && run.CurCellIndex < run.Data.cells.Length
                && run.Data.cells[run.CurCellIndex].kind == GridCellKind.Camp;
            _tileBuffText.gameObject.SetActive(onCamp);
            if (onCamp) _tileBuffText.text = "营地：恢复血量每秒1%";
        }

        // 【2026-12-06】罗盘/诱饵倒计时：每秒递减（轮询 0.5s 足够 mm:ss 显示），到期自动恢复乘数
        var r = GridMapBattleSession.CurrentRun;
        if (r != null)
        {
            bool expired = TickItemTimers(r);
            if (expired) RefreshEncounterMultiplier(r);
            RefreshItemTimers(r);
        }
    }

    /// <summary>倒计时递减（按真实时间差，不依赖帧率）；有道具到期返回 true。</summary>
    bool TickItemTimers(GridMapRun run)
    {
        bool expired = false;
        if (run.CompassRemain > 0f)
        {
            run.CompassRemain = Mathf.Max(0f, run.CompassRemain - Time.unscaledDeltaTime);
            if (run.CompassRemain <= 0f) expired = true;
        }
        if (run.BaitRemain > 0f)
        {
            run.BaitRemain = Mathf.Max(0f, run.BaitRemain - Time.unscaledDeltaTime);
            if (run.BaitRemain <= 0f) expired = true;
        }
        return expired;
    }

    /// <summary>倒计时文字：生效中显示 mm:ss，未生效隐藏。</summary>
    void RefreshItemTimers(GridMapRun run)
    {
        if (_compassTimer != null)
        {
            bool on = run.CompassRemain > 0f;
            _compassTimer.gameObject.SetActive(on);
            if (on) _compassTimer.text = FormatRemain(run.CompassRemain);
        }
        if (_baitTimer != null)
        {
            bool on = run.BaitRemain > 0f;
            _baitTimer.gameObject.SetActive(on);
            if (on) _baitTimer.text = FormatRemain(run.BaitRemain);
        }
    }
}
