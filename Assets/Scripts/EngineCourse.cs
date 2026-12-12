using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// The test2.1 lesson behind the 发电机拆装 button.
///
/// Order is the whole lesson, so it is derived from the parts themselves every tick instead of being
/// a list of flags: a screw is out or it is not, a clamp is off its slot or it is not, a module is off
/// its slot or it is not. Steps cannot be skipped because the gate in front of each part is computed
/// from that same state - the B screws refuse to turn until A is off the model, and the two modules
/// refuse to move until their ring is gone.
///
///   A screws (2)  ->  A clamps (2)  ->  module 0.001+0.013
///                                            |
///                                            v
///                                B screws (2) -> B clamps (2) -> module 0.008  == course complete
///
/// Leaving the engine step puts everything back: screws in their holes, clamps and modules on their
/// slots, gates closed.
/// </summary>
[DisallowMultipleComponent]
public class EngineCourse : MonoBehaviour
{
    [Header("Wiring")]
    public AircraftViewMode view;
    public ScrewBolt[] screwsA = new ScrewBolt[0];
    public ScrewBolt[] screwsB = new ScrewBolt[0];
    [Tooltip("A-group clamps, same order as screwsA: entry i is the clamp screw i holds.")]
    public PartToggleDrag[] clampsA = new PartToggleDrag[0];
    [Tooltip("B-group clamps, same order as screwsB.")]
    public PartToggleDrag[] clampsB = new PartToggleDrag[0];
    public PartToggleDrag moduleP1;      // Mesh_0.001 with Mesh_0.013 folded in
    public PartToggleDrag moduleP2;      // Mesh_0.008

    [Header("Gates")]
    public CourseLock[] clampLocks = new CourseLock[0];
    public CourseLock moduleP1Lock;
    public CourseLock moduleP2Lock;

    [Header("Presentation")]
    [Tooltip("Build the guide and hint panels at run time. Off when the scene already provides them.")]
    public bool buildPanels = true;

    [Header("Diagnostics")]
    public bool logDiagnostics = true;

    static EngineCourse instance;

    /// <summary>Step one of the engine lesson: the casing is clicked to open the close-up, and none
    /// of the lesson parts can be touched before that. Shown while the close-up is not up yet.</summary>
    /// <summary>Step sentences now come from the level config sheet (group 0 text rows). The old
    /// strings are kept as fallbacks so a build without the CSV behaves identically.</summary>
    public static string FirstStepLine =>
        LevelText.Get("engine.step1", "第 1 步　找到发电机位置并扣动扳机进入特写");

    static string lessonLine;

    /// <summary>The current lesson step, shared by the floating panel and the course's own guide.
    /// One source of truth, so the two can never tell the user different things.</summary>
    public static string LessonLine =>
        string.IsNullOrEmpty(lessonLine)
            ? LevelText.Get("engine.step2.plain", "第 2 步　用一字螺丝刀拧下 A 组螺丝")
            : lessonLine;

    Text hintLabel;
    Transform hintRoot;
    float hintUntil;
    Vector3 hintAnchor;
    float nextTick;
    bool complete;
    bool wasInEngine;

    EngineInspect inspect;

    /// <summary>True once the casing has been clicked and the high-detail engine is in front of the
    /// user. EngineInspect owns that swap, so it is asked rather than guessed.</summary>
    bool CloseUpShowing
    {
        get
        {
            if (inspect == null) inspect = FindAnyObjectByType<EngineInspect>();
            return inspect != null && inspect.IsShowing;
        }
    }

    // Reused every tick so the outline pass does not allocate.
    readonly System.Collections.Generic.List<Transform> outlineTargets =
        new System.Collections.Generic.List<Transform>();
    readonly System.Collections.Generic.List<Transform> litTargets =
        new System.Collections.Generic.List<Transform>();
    readonly System.Collections.Generic.List<PartOutlineShell> litShells =
        new System.Collections.Generic.List<PartOutlineShell>();

    /// <summary>Small text that appears next to the thing the user just tried to touch too early.</summary>
    public static void ShowHint(Vector3 worldPosition, string message)
    {
        if (instance == null || instance.hintLabel == null)
        {
            Debug.Log("[EngineCourse] hint: " + message);
            return;
        }

        instance.hintAnchor = worldPosition;
        instance.hintLabel.text = message;
        instance.hintUntil = Time.unscaledTime + 2.2f;
        if (instance.hintRoot != null && !instance.hintRoot.gameObject.activeSelf)
            instance.hintRoot.gameObject.SetActive(true);
    }

    void Awake()
    {
        BootTrace.Write("EngineCourse.Awake");
        instance = this;
        if (view == null) view = FindAnyObjectByType<AircraftViewMode>();
        if (buildPanels) BuildPanels();
        BootTrace.Write("EngineCourse.Awake done");
    }

    void Start()
    {
        BootTrace.Write("EngineCourse.Start mode=" + (view != null ? view.Current.ToString() : "no view"));
    }

    void OnEnable()
    {
        if (view != null) view.ModeChanged += OnModeChanged;
    }

    void OnDisable()
    {
        if (view != null) view.ModeChanged -= OnModeChanged;
    }

    void OnModeChanged(AircraftMode mode)
    {
        bool inEngine = mode == AircraftMode.EngineDisassembly;
        if (!inEngine && wasInEngine) ResetCourse();
        wasInEngine = inEngine;
    }

    void Update()
    {
        TickHint();

        bool inEngine = view != null && view.Current == AircraftMode.EngineDisassembly;
        if (!inEngine && hintRoot != null && hintRoot.gameObject.activeSelf)
            hintRoot.gameObject.SetActive(false);

        // The state only has to be read a few times a second; the panels are not animation.
        if (Time.unscaledTime < nextTick) return;
        nextTick = Time.unscaledTime + 0.15f;

        bool p1Off = OffHome(moduleP1);
        bool p2Off = OffHome(moduleP2);
        int removedA = Removed(screwsA);
        int removedB = Removed(screwsB);
        int offA = OffHomeCount(clampsA);
        int offB = OffHomeCount(clampsB);

        bool aDone = screwsA.Length > 0 && removedA >= screwsA.Length && offA >= clampsA.Length;
        bool bDone = screwsB.Length > 0 && removedB >= screwsB.Length && offB >= clampsB.Length;

        ApplyGates(aDone, p1Off, bDone);
        SetGuide(removedA, offA, p1Off, removedB, offB, p2Off);
        UpdateOutline(inEngine, removedA, offA, p1Off, removedB, offB, p2Off);

        if (p2Off && !complete)
        {
            complete = true;
            Log("course complete");
        }
        else if (!p2Off)
        {
            complete = false;
        }
    }

    void ApplyGates(bool aDone, bool p1Off, bool bDone)
    {
        // Both screws of a group have to be out before either half-ring of that group may move.
        // Gating ring i on screw i alone let one screw free one ring, which is not the order the
        // lesson describes - the pair holds one ring together.
        bool aScrewsOut = screwsA.Length > 0 && Removed(screwsA) >= screwsA.Length;
        bool bScrewsOut = screwsB.Length > 0 && Removed(screwsB) >= screwsB.Length;

        for (int i = 0; i < clampsA.Length; i++)
            SetLock(GateAt(i), !aScrewsOut, "先把 A 组的两颗螺丝都拧下来");

        for (int i = 0; i < clampsB.Length; i++)
            SetLock(GateAt(clampsA.Length + i), !bScrewsOut, "先把 B 组的两颗螺丝都拧下来");

        SetLock(moduleP1Lock, !aDone, "先把 A 组的螺丝和两个半环拆掉");
        SetLock(moduleP2Lock, !bDone, "先把 B 组的螺丝和两个半环拆掉");

        // B group waits for the A ring AND the module underneath it.
        bool bOpen = aDone && p1Off;
        for (int i = 0; i < screwsB.Length; i++)
        {
            var screw = screwsB[i];
            if (screw != null && screw.lockedByCourse != !bOpen) screw.lockedByCourse = !bOpen;
        }
    }

    CourseLock GateAt(int index)
    {
        if (clampLocks != null && index < clampLocks.Length && clampLocks[index] != null)
            return clampLocks[index];

        // Fall back to whatever lock happens to sit on the clamp, so a scene wired without the
        // clampLocks array still works.
        PartToggleDrag part = index < clampsA.Length
            ? clampsA[index]
            : (index - clampsA.Length < clampsB.Length ? clampsB[index - clampsA.Length] : null);
        return part != null ? part.GetComponent<CourseLock>() : null;
    }

    void SetLock(CourseLock gate, bool locked, string reason)
    {
        if (gate == null) return;
        if (gate.locked != locked) gate.locked = locked;
        gate.reason = reason;
    }

    static bool OffHome(PartToggleDrag part)
    {
        if (part == null || part.interaction == null) return false;
        return part.interaction.IsOffHome;
    }

    static int OffHomeCount(PartToggleDrag[] parts)
    {
        int off = 0;
        for (int i = 0; i < parts.Length; i++)
            if (OffHome(parts[i])) off++;
        return off;
    }

    static int Removed(ScrewBolt[] screws)
    {
        int n = 0;
        for (int i = 0; i < screws.Length; i++)
            if (screws[i] != null && screws[i].IsRemoved) n++;
        return n;
    }

    void SetGuide(int removedA, int offA, bool p1Off, int removedB, int offB, bool p2Off)
    {
        // Until the close-up is up there is nothing on the engine to act on yet: the only thing to
        // do is click the casing, which is exactly what step one asks for.
        if (!CloseUpShowing)
        {
            lessonLine = FirstStepLine;
            return;
        }

        // The lesson's own steps start at 2, because step 1 is getting the close-up open.
        string text;
        if (screwsA.Length > 0 && removedA < screwsA.Length)
            text = LevelText.Format("engine.step2",
                "第 2 步　用一字螺丝刀拧下 A 组螺丝：刀尖贴住螺丝，按住扳机转动手腕约 90°　剩 {0}/{1}",
                screwsA.Length - removedA, screwsA.Length);
        else if (offA < clampsA.Length)
            text = LevelText.Format("engine.step3", "第 3 步　把 A 组的两个半环拖走　{0}/{1}",
                offA, clampsA.Length);
        else if (!p1Off)
            text = LevelText.Get("engine.step4", "第 4 步　拖走部件（0.001 + 0.013）");
        else if (screwsB.Length > 0 && removedB < screwsB.Length)
            text = LevelText.Format("engine.step5", "第 5 步　拧下 B 组螺丝　剩 {0}/{1}",
                screwsB.Length - removedB, screwsB.Length);
        else if (offB < clampsB.Length)
            text = LevelText.Format("engine.step6", "第 6 步　把 B 组的两个半环拖走　{0}/{1}",
                offB, clampsB.Length);
        else if (!p2Off)
            text = LevelText.Get("engine.step7", "第 7 步　拖走发电机主体，拆装完成");
        else
            text = LevelText.Get("engine.done", "课程完成　回概览可以复原");

        lessonLine = text;
    }

    /// <summary>
    /// Green rim on whatever the current step wants the user to touch: the screws still in their
    /// holes, then the clamps still on their slots, then the module that is still in place.
    /// </summary>
    void UpdateOutline(bool inEngine, int removedA, int offA, bool p1Off,
        int removedB, int offB, bool p2Off)
    {
        outlineTargets.Clear();

        if (inEngine)
        {
            if (!CloseUpShowing)
            {
                // Step one: the part to touch is the casing that opens the close-up.
                var casing = CasingPart();
                if (casing != null) outlineTargets.Add(casing);
            }
            else if (screwsA.Length > 0 && removedA < screwsA.Length)
                AddPendingScrews(screwsA);
            else if (offA < clampsA.Length)
                AddPendingClamps(clampsA);
            else if (!p1Off && moduleP1 != null)
                outlineTargets.Add(moduleP1.transform);
            else if (screwsB.Length > 0 && removedB < screwsB.Length)
                AddPendingScrews(screwsB);
            else if (offB < clampsB.Length)
                AddPendingClamps(clampsB);
            else if (!p2Off && moduleP2 != null)
                outlineTargets.Add(moduleP2.transform);
        }

        SyncOutline();
    }

    /// <summary>Green rim on exactly the parts this step is about, off everywhere else.</summary>
    void SyncOutline()
    {
        bool same = outlineTargets.Count == litTargets.Count;
        if (same)
        {
            for (int i = 0; i < outlineTargets.Count; i++)
                if (outlineTargets[i] != litTargets[i]) { same = false; break; }
        }
        if (same) return;

        for (int i = 0; i < litShells.Count; i++)
            if (litShells[i] != null) litShells[i].Set(false);

        litShells.Clear();
        litTargets.Clear();

        for (int i = 0; i < outlineTargets.Count; i++)
        {
            var target = outlineTargets[i];
            litTargets.Add(target);

            var shell = target.GetComponent<PartOutlineShell>();
            if (shell == null) shell = target.GetComponentInChildren<PartOutlineShell>(true);
            if (shell == null) continue;

            shell.Set(true);
            litShells.Add(shell);
        }
    }

    void AddPendingScrews(ScrewBolt[] screws)
    {
        for (int i = 0; i < screws.Length; i++)
            if (screws[i] != null && !screws[i].IsRemoved) outlineTargets.Add(screws[i].transform);
    }

    void AddPendingClamps(PartToggleDrag[] clamps)
    {
        for (int i = 0; i < clamps.Length; i++)
            if (clamps[i] != null && !OffHome(clamps[i])) outlineTargets.Add(clamps[i].transform);
    }

    /// <summary>The casing switch that opens the close-up: the first entry of the engine step's own
    /// draggable list.</summary>
    Transform CasingPart()
    {
        if (view == null || view.engineDraggables == null || view.engineDraggables.Length == 0) return null;
        var casing = view.engineDraggables[0];
        return casing != null ? casing.transform : null;
    }

    /// <summary>Puts the lesson back: screws in their holes, gates closed, panel at step one.</summary>
    public void ResetCourse()
    {
        for (int i = 0; i < screwsA.Length; i++) if (screwsA[i] != null) screwsA[i].ResetBolt();
        for (int i = 0; i < screwsB.Length; i++) if (screwsB[i] != null) screwsB[i].ResetBolt();

        complete = false;
        nextTick = 0f;
        Log("reset");
    }

    void TickHint()
    {
        if (hintRoot == null) return;
        bool live = Time.unscaledTime < hintUntil;
        if (hintRoot.gameObject.activeSelf != live) hintRoot.gameObject.SetActive(live);
        if (!live) return;

        var cam = Camera.main;
        if (cam == null) return;

        // 5.5 cm straight up put the text inside the casing, which is what read as clipping through
        // the model. Clear the part upwards and pull it toward the head as well, so the panel sits
        // in the gap between the user and the engine instead of inside it.
        Vector3 toHead = Vector3.ProjectOnPlane(cam.transform.position - hintAnchor, Vector3.up);
        Vector3 sideways = toHead.sqrMagnitude > 1e-4f ? toHead.normalized * 0.18f : Vector3.zero;
        hintRoot.position = hintAnchor + Vector3.up * 0.18f + sideways;

        Vector3 flat = Vector3.ProjectOnPlane(cam.transform.forward, Vector3.up);
        if (flat.sqrMagnitude < 1e-4f) return;
        hintRoot.rotation = Quaternion.LookRotation(flat.normalized, Vector3.up);
    }

    void BuildPanels()
    {
        var cam = Camera.main;
        Vector3 forward = cam != null ? Vector3.ProjectOnPlane(cam.transform.forward, Vector3.up).normalized : Vector3.forward;

        // No guide panel here on purpose: the lesson's steps are shown on the fixed panel that comes
        // with the scene (AircraftTutorial). This used to build a second one in front of the head at
        // load time, which drifted off to the side as soon as the user turned around - two panels
        // saying the same thing, one of them in the wrong place.
        hintLabel = MakePanel("CourseHint", new Vector2(640f, 110f), 0.00045f,
            Vector3.zero, forward, out Transform hintTransform);
        hintRoot = hintTransform;
        hintRoot.gameObject.SetActive(false);
    }

    Text MakePanel(string panelName, Vector2 size, float scale, Vector3 position,
        Vector3 facing, out Transform panelRoot)
    {
        var root = new GameObject(panelName);
        var canvas = root.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        canvas.worldCamera = Camera.main;

        var rect = root.GetComponent<RectTransform>();
        rect.sizeDelta = size;
        rect.position = position;
        rect.rotation = Quaternion.LookRotation(facing, Vector3.up);
        root.transform.localScale = Vector3.one * scale;

        var background = new GameObject("bg");
        background.transform.SetParent(root.transform, false);
        var backgroundImage = background.AddComponent<Image>();
        backgroundImage.color = new Color(0.02f, 0.03f, 0.05f, 0.72f);
        var backgroundRect = background.GetComponent<RectTransform>();
        backgroundRect.anchorMin = Vector2.zero;
        backgroundRect.anchorMax = Vector2.one;
        backgroundRect.offsetMin = Vector2.zero;
        backgroundRect.offsetMax = Vector2.zero;

        var labelObject = new GameObject("label");
        labelObject.transform.SetParent(root.transform, false);
        var text = labelObject.AddComponent<Text>();
        text.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        text.fontSize = 42;
        text.alignment = TextAnchor.MiddleCenter;
        text.color = Color.white;
        text.horizontalOverflow = HorizontalWrapMode.Overflow;
        var labelRect = text.rectTransform;
        labelRect.anchorMin = Vector2.zero;
        labelRect.anchorMax = Vector2.one;
        labelRect.offsetMin = new Vector2(18f, 8f);
        labelRect.offsetMax = new Vector2(-18f, -8f);

        panelRoot = root.transform;
        return text;
    }

    void Log(string message)
    {
        if (!logDiagnostics) return;
        Debug.Log("[EngineCourse] " + message);
    }
}
