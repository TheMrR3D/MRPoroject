using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// The one line of guidance under the settings panel: what to do next, derived entirely from the
/// state of the scene every tick instead of from a script of its own.
///
/// That is on purpose. A stored step index drifts the moment the user does something out of order
/// (picks a panel up before the last pin is out, switches mode mid-step, comes back later), and
/// then the panel tells them to do something they have already done. Reading the mode, the tool in
/// the hand, the pins left and the panels lifted gives the right sentence for whatever state the
/// user is actually in, including states they reach by going backwards.
///
/// The steps it walks: pick the tool, undo the pins, lift the panel off, done.
/// </summary>
[DisallowMultipleComponent]
public class AircraftTutorial : MonoBehaviour
{
    [Header("Wiring")]
    public AircraftViewMode view;
    [Tooltip("Whose hand the tools hang from. Read for which tool is equipped.")]
    public ToolRack rack;
    public Text label;
    public Image background;

    [Header("Content")]
    [Tooltip("Slot in ToolRack.tools that undoes the fasteners (0 = flat-blade driver).")]
    public int driverToolIndex = 0;
    [Tooltip("Word used for the take-apart being described, per mode.")]
    public string skinWord = "蒙皮";
    public string engineWord = "发电机";

    [Header("Look")]
    public Color workingColor = new Color(0.10f, 0.14f, 0.19f, 0.96f);
    public Color doneColor = new Color(0.10f, 0.24f, 0.14f, 0.96f);
    public Color textColor = Color.white;
    [Tooltip("How often the line is recomputed. Fast enough to follow a grab, slow enough to keep " +
             "the string allocations off the frame budget.")]
    public float refreshSeconds = 0.15f;

    [Header("Layout")]
    [Tooltip("Text lines the panel has to hold. The box that ships with the scene is two lines tall, " +
             "which clips the step sentences, so it is grown once at start-up.")]
    public int panelLines = 5;

    // Demo only: the look-around that the overview hints are written for. Looked up once, so a
    // build without it keeps the plain "aim at the panel" line.
    OverviewLookAround lookAround;
    bool lookAroundSearched;
    [Tooltip("Panel width in canvas units. Wider means a long step wraps into fewer lines.")]
    public float panelWidth = 780f;

    [Header("Diagnostics")]
    public bool logSteps = true;

    float nextRefresh;
    string shown = "";
    bool warned;

    void Awake()
    {
        if (label != null) label.color = textColor;
        if (background != null) background.color = workingColor;
        FitPanel();
    }

    /// <summary>
    /// Grows the panel to the configured number of lines. The box authored in the scene is 656x132
    /// with a single-line text setting, so the step sentences - which carry the counts on the end -
    /// were cut off. The bottom edge is kept where the designer placed it, so growing upwards cannot
    /// push the panel over the menu below it.
    /// </summary>
    void FitPanel()
    {
        if (label == null) return;

        label.horizontalOverflow = HorizontalWrapMode.Wrap;
        label.verticalOverflow = VerticalWrapMode.Overflow;
        label.alignment = TextAnchor.MiddleCenter;

        var panel = background != null
            ? background.rectTransform
            : label.rectTransform.parent as RectTransform;
        if (panel == null) return;

        float lineHeight = label.fontSize * 1.25f;
        float wantedHeight = lineHeight * Mathf.Max(1, panelLines) + label.fontSize * 0.6f;

        Vector2 size = panel.sizeDelta;
        size.x = Mathf.Max(size.x, panelWidth);
        if (wantedHeight > size.y)
        {
            float grow = wantedHeight - size.y;
            size.y = wantedHeight;
            // Grows DOWNWARDS. This strip hangs under the settings panel, and the panel above keeps
            // its 返回总览 button near its own bottom edge - growing up pushed the strip over that
            // button, which is exactly what it did.
            panel.anchoredPosition -= new Vector2(0f, grow * 0.5f);
        }
        panel.sizeDelta = size;

        // The text has to fill the box it now sits in, or the extra height goes unused.
        var textRect = label.rectTransform;
        textRect.anchorMin = Vector2.zero;
        textRect.anchorMax = Vector2.one;
        textRect.offsetMin = new Vector2(24f, 12f);
        textRect.offsetMax = new Vector2(-24f, -12f);

        Debug.Log($"[Tutorial] panel grown to {size.x:F0}x{size.y:F0} for {panelLines} line(s)");
    }

    void Update()
    {
        if (Time.realtimeSinceStartup < nextRefresh) return;
        nextRefresh = Time.realtimeSinceStartup + Mathf.Max(refreshSeconds, 0.02f);
        Refresh();
    }

    void Refresh()
    {
        if (view == null) view = FindAnyObjectByType<AircraftViewMode>();
        if (rack == null) rack = FindAnyObjectByType<ToolRack>();

        if (label == null)
        {
            if (!warned)
            {
                warned = true;
                Debug.LogWarning("[Tutorial] no label wired - no guidance shown");
            }
            return;
        }
        if (view == null) return;

        string text;
        bool done;

        switch (view.Current)
        {
            case AircraftMode.Overview:
                // The look-around only exists in the demo build, so the hints for it are only shown
                // when the component is actually in the scene - a 4.x build has none and must not
                // advertise controls that do nothing.
                if (!lookAroundSearched)
                {
                    lookAroundSearched = true;
                    lookAround = FindAnyObjectByType<OverviewLookAround>(FindObjectsInactive.Include);
                }
                text = lookAround != null
                    ? LevelText.Get("tutorial.overview",
                        "总览：右摇杆 旋转/俯仰｜左摇杆 拉近拉远｜A 键 复位\n" +
                        "瞄准上方浮空面板，按扳机选『发电机拆装』或『开始蒙皮拆装』")
                    : LevelText.Get("tutorial.overview.plain",
                        "总览：瞄准浮空面板，按扳机选『发电机拆装』或『开始蒙皮拆装』");
                done = false;
                break;
            case AircraftMode.SkinDisassembly:
                text = ComposeStep(view.skinTargets, skinWord, out done);
                break;
            case AircraftMode.EngineDisassembly:
                // The order of the lesson is owned by EngineCourse, which derives it from the parts
                // every tick; the panel only mirrors it, so both can never disagree.
                text = EngineCourse.LessonLine;
                done = text == LevelText.Get("engine.done", "课程完成　回概览可以复原") ||
                       text.StartsWith("课程完成");
                break;
            default:
                text = "";
                done = false;
                break;
        }

        if (background != null) background.color = done ? doneColor : workingColor;
        if (shown == text) return;

        shown = text;
        label.text = text;
        if (logSteps) Debug.Log("[Tutorial] " + text);
    }

    string ComposeStep(Transform[] targets, string word, out bool done)
    {
        done = true;
        if (targets == null || targets.Length == 0)
        {
            done = false;
            return LevelText.Format("tutorial.no.targets", "没有可拆的{0}部件", word);
        }

        int setsLeft = 0, setsTotal = 0, panelsOff = 0, panelsTotal = 0;
        Collect(targets, ref setsLeft, ref setsTotal, ref panelsOff, ref panelsTotal);

        bool driverReady = rack != null && rack.EquippedIndex == driverToolIndex;
        done = false;

        if (setsTotal > 0 && !driverReady)
            return LevelText.Get("tutorial.driver", "第1步 从右侧『工具』抽屉取 一字解刀");

        if (setsLeft > 0)
            return LevelText.Format("tutorial.pins",
                "第2步 刀尖顶住铆钉（会变黄），按扳机整组取下（剩 {0}/{1} 块面板）",
                setsLeft, setsTotal);

        if (panelsOff < panelsTotal)
            return LevelText.Format("tutorial.panels",
                "第3步 抓住{0}面板向外移开（{1}/{2} 块）",
                word, panelsOff, panelsTotal);

        done = true;
        return LevelText.Format("tutorial.done", "{0}拆装完成，按『返回总览』", word);
    }

    /// <summary>
    /// Walks the parts of the current take-apart. Fixed exhibits carry no PartToggleDrag and are
    /// left out on purpose: they are scenery, and counting them would make "all panels lifted"
    /// unreachable. Counted in fastener SETS, not pins: a panel's pins come off as one thing.
    /// </summary>
    static void Collect(Transform[] targets, ref int setsLeft, ref int setsTotal,
                        ref int panelsOff, ref int panelsTotal)
    {
        for (int i = 0; i < targets.Length; i++)
        {
            var t = targets[i];
            if (t == null) continue;
            if (t.GetComponent<PartToggleDrag>() == null) continue;

            panelsTotal++;

            var interaction = t.GetComponent<PartInteraction>();
            if (interaction != null && interaction.IsOffHome) panelsOff++;

            var fasteners = t.GetComponent<FastenerGroup>();
            if (fasteners == null || fasteners.Total == 0) continue;

            setsTotal++;
            if (fasteners.IsLocked) setsLeft++;
        }
    }
}
