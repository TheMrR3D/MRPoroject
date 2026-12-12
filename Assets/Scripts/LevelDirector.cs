using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Drives the level system at run time: reads levels.csv, groups rows by 模型组 (level), sorts by
/// 安装顺序 (step), then installs one part per step at the configured final position / rotation /
/// scale while exposing the matching 描述 sentence.
///
/// Each part also has an optional start pose and flight (起始位置 / 起始旋转 / 起始倍率 /
/// 飞行时长 / 飞行延迟 / 飞行曲线 / 飞行弧高 / 步骤间隔). On level load the parts can be staged at
/// their start pose; InstallNext() then flies the next part to its final pose. With those columns
/// empty the behaviour is the original instant snap, so an old 9-column sheet still works.
///
/// Deliberately independent of EngineCourse / AircraftViewMode: the legacy disassembly lesson keeps
/// working untouched, and this component can be dropped into any scene that wants the new level
/// flow. Hook a trigger / button / UI to InstallNext(), or call it from a script for a demo walk.
/// </summary>
[DisallowMultipleComponent]
public class LevelDirector : MonoBehaviour
{
    [Header("Behaviour")]
    [Tooltip("Move to the next level automatically when the last part of this one is installed.")]
    public bool autoAdvance = true;
    [Tooltip("Install the first part as soon as a level is opened. Off = wait for InstallNext().")]
    public bool installFirstOnLoad = false;
    [Tooltip("Loop back to level 1 after the last level.")]
    public bool loop = false;
    [Tooltip("Create a placeholder cube when a Resources model is missing, so a bad 模型路径 is visible instead of silent.")]
    public bool showMissingPlaceholder = true;
    [Tooltip("After a part lands, wait 步骤间隔(秒) and install the next one automatically.")]
    public bool autoPlay = false;
    [Tooltip("Queue InstallNext() calls that arrive while a part is flying, instead of dropping them.")]
    public bool queueStepsWhileFlying = true;
    [Tooltip("Instantiate all of this level's parts at their start pose when the level opens.")]
    public bool spawnAllAtStart = true;

    [Header("Flight defaults")]
    [Tooltip("Used when 起始位置 is empty: start = final + this offset, in partsRoot local space (metres).")]
    public Vector3 defaultStartOffset = new Vector3(0f, -0.25f, 0.55f);
    [Tooltip("Global multiplier for 飞行时长; 2 = twice as fast. Tune on device without editing the sheet.")]
    public float flightSpeed = 1f;

    [Header("Scene")]
    [Tooltip("Parent for instantiated parts. Created as 'LevelParts' when left empty.")]
    public Transform partsRoot;
    [Tooltip("Log every install / level change / flight.")]
    public bool logDiagnostics = true;

    public static LevelDirector Instance { get; private set; }

    /// <summary>Fired on level change, step change and config reload. UI reads the properties below.</summary>
    public static event Action<LevelDirector> StateChanged;

    /// <summary>One entry per configured part, in 安装顺序 order. Null when spawnAllAtStart is off.</summary>
    readonly List<GameObject> staged = new List<GameObject>();

    LevelConfig.Set config;
    LevelConfig.Level level;
    int levelIndex = -1;
    int stepIndex;              // number of parts already triggered (flying or installed)
    bool loaded;

    Coroutine flightRoutine;
    LevelConfig.Part flyingPart;
    float flightProgress;
    int queuedSteps;

    public int LevelCount => config != null ? config.LevelCount : 0;
    public int LevelIndex => levelIndex;
    public int CurrentGroup => level != null ? level.group : 0;
    public int StepIndex => stepIndex;
    public int StepCount => level != null ? level.parts.Count : 0;
    public bool LevelComplete => level != null && stepIndex >= level.parts.Count && !IsFlying;
    public bool IsLastLevel => levelIndex >= 0 && levelIndex >= LevelCount - 1;

    /// <summary>True while a part is travelling from its start pose to its final pose.</summary>
    public bool IsFlying => flightRoutine != null;
    public string FlyingModel => flyingPart != null ? flyingPart.model : "";
    public float FlightProgress => flightProgress;

    public string CurrentLevelTitle => level != null ? level.Title : "";
    public string CurrentDescription
    {
        get
        {
            if (level == null) return "";
            if (stepIndex < level.parts.Count)
                return level.parts[stepIndex].description;      // description of the NEXT part to install
            int last = level.parts.Count - 1;
            return last >= 0 ? level.parts[last].description : "";
        }
    }
    public string CurrentModel => level != null && stepIndex < level.parts.Count
        ? level.parts[stepIndex].model : "";

    void Awake()
    {
        Instance = this;
        if (partsRoot == null)
        {
            var go = new GameObject("LevelParts");
            partsRoot = go.transform;
        }
    }

    void Start()
    {
        ReloadConfig();
    }

    void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    /// <summary>Re-reads the CSV (external override included) and opens the first level.</summary>
    public void ReloadConfig()
    {
        LevelConfig.Reload();
        config = LevelConfig.Current;
        loaded = true;
        if (config.LevelCount > 0) LoadLevelByIndex(0);
        else
        {
            StopFlight();
            ClearParts();
            level = null;
            levelIndex = -1;
            stepIndex = 0;
            Notify();
        }
    }

    public void SelectLevel(int group)
    {
        if (!EnsureLoaded()) return;
        int index = config.IndexOf(group);
        if (index < 0)
        {
            Debug.LogWarning("[LevelDirector] no level with 模型组=" + group);
            return;
        }
        LoadLevelByIndex(index);
    }

    public void NextLevel()
    {
        if (!EnsureLoaded()) return;
        if (levelIndex + 1 >= config.LevelCount)
        {
            if (loop) LoadLevelByIndex(0);
            else Log("all levels complete");
            return;
        }
        LoadLevelByIndex(levelIndex + 1);
    }

    public void PreviousLevel()
    {
        if (!EnsureLoaded()) return;
        if (levelIndex <= 0) return;
        LoadLevelByIndex(levelIndex - 1);
    }

    public void ResetLevel()
    {
        if (!EnsureLoaded() || level == null) return;
        LoadLevelByIndex(levelIndex);
    }

    /// <summary>Turn auto play on/off at run time (e.g. from a UI button or a hotkey).</summary>
    public void SetAutoPlay(bool on)
    {
        autoPlay = on;
        if (on && !IsFlying && level != null && stepIndex < level.parts.Count)
            StartCoroutine(AutoPlayDelay(0f));
        Notify();
    }

    void LoadLevelByIndex(int index)
    {
        StopFlight();
        ClearParts();
        levelIndex = index;
        level = config.levels[index];
        stepIndex = 0;
        StageLevel();
        Log("level " + (index + 1) + "/" + config.LevelCount +
            " (group " + level.group + ", " + level.parts.Count + " parts): " + level.Title +
            (spawnAllAtStart ? " [staged at start poses]" : ""));

        if (installFirstOnLoad) BeginStep();
        else if (autoPlay) StartCoroutine(AutoPlayDelay(0f));
        else Notify();
    }

    /// <summary>Puts every part of this level at its start pose, ready to be installed one by one.</summary>
    void StageLevel()
    {
        for (int i = 0; i < level.parts.Count; i++)
        {
            var part = level.parts[i];
            GameObject go = spawnAllAtStart
                ? Spawn(part, part.StartPosition(defaultStartOffset), part.StartEuler, part.StartScale)
                : null;
            staged.Add(go);
        }
    }

    /// <summary>Triggers the next part in 安装顺序 order. Returns false when the level is finished
    /// or a flight is already running and queueing is off.</summary>
    public bool InstallNext()
    {
        if (!EnsureLoaded() || level == null) return false;
        if (IsFlying)
        {
            if (queueStepsWhileFlying)
            {
                queuedSteps++;
                Log("step queued while " + FlyingModel + " is flying (" + queuedSteps + " waiting)");
                return true;
            }
            Log("flight in progress (" + FlyingModel + ") - step ignored");
            return false;
        }
        return BeginStep();
    }

    bool BeginStep()
    {
        if (stepIndex >= level.parts.Count)
        {
            if (autoAdvance) NextLevel();
            else Notify();
            return false;
        }

        LevelConfig.Part part = level.parts[stepIndex];
        GameObject go = stepIndex < staged.Count ? staged[stepIndex] : null;
        if (go == null)
            go = Spawn(part, part.StartPosition(defaultStartOffset), part.StartEuler, part.StartScale);
        stepIndex++;

        Log("step " + stepIndex + "/" + level.parts.Count + " install " + part.model +
            " -> " + part.finalPosition + " rot " + part.finalEuler + " x" + part.scale +
            (part.flight.Animated
                ? " [flight " + part.flight.curve + " " + part.flight.duration + "s, delay " + part.flight.delay +
                  "s, arc " + part.flight.arcHeight + "m]"
                : " [instant]") +
            (go == null ? " [FAILED]" : ""));

        if (part.flight.Animated && go != null)
        {
            flightRoutine = StartCoroutine(Fly(part, go));
            Notify();
            return true;
        }

        if (go != null) ApplyFinal(part, go.transform);
        OnStepSettled(part);
        return true;
    }

    IEnumerator Fly(LevelConfig.Part part, GameObject go)
    {
        flyingPart = part;
        flightProgress = 0f;
        var t = go.transform;
        Vector3 p0 = t.localPosition;
        Quaternion q0 = t.localRotation;
        Vector3 s0 = t.localScale;
        float duration = part.flight.duration / Mathf.Max(0.01f, flightSpeed);

        if (part.flight.delay > 0f) yield return new WaitForSeconds(part.flight.delay);
        float elapsed = 0f;
        while (elapsed < duration && go != null)
        {
            elapsed += Time.deltaTime;
            float k = Mathf.Clamp01(elapsed / duration);
            ApplyPose(t, p0, q0, s0, part, k);
            flightProgress = k;
            yield return null;
        }
        if (go != null) ApplyPose(t, p0, q0, s0, part, 1f);
        Log("flight done: " + part.model);
        OnStepSettled(part);
    }

    static void ApplyPose(Transform t, Vector3 p0, Quaternion q0, Vector3 s0,
                          LevelConfig.Part part, float k)
    {
        float e = Ease(part.flight.curve, k);
        Vector3 pos = Vector3.Lerp(p0, part.finalPosition, e);
        if (part.flight.curve == LevelConfig.FlightCurve.Arc)
            pos += Vector3.up * part.flight.arcHeight * Mathf.Sin(Mathf.PI * k);
        t.localPosition = pos;
        t.localRotation = Quaternion.Slerp(q0, Quaternion.Euler(part.finalEuler), e);
        t.localScale = Vector3.Lerp(s0, part.scale, e);
    }

    static void ApplyFinal(LevelConfig.Part part, Transform t)
    {
        t.localPosition = part.finalPosition;
        t.localEulerAngles = part.finalEuler;
        t.localScale = part.scale;
    }

    static float Ease(LevelConfig.FlightCurve curve, float t)
    {
        switch (curve)
        {
            case LevelConfig.FlightCurve.Linear: return t;
            case LevelConfig.FlightCurve.EaseIn: return t * t;
            case LevelConfig.FlightCurve.EaseOut: return 1f - (1f - t) * (1f - t);
            case LevelConfig.FlightCurve.EaseInOut:
            case LevelConfig.FlightCurve.Arc: return t * t * (3f - 2f * t);
            default: return 1f;
        }
    }

    /// <summary>Called only after a part has actually reached its final pose (or snapped there).</summary>
    void OnStepSettled(LevelConfig.Part part)
    {
        flightRoutine = null;
        flyingPart = null;
        flightProgress = 0f;
        Notify();

        if (stepIndex >= level.parts.Count)
        {
            Log("level " + level.group + " complete");
            if (autoAdvance) { NextLevel(); return; }
            return;
        }

        if (autoPlay)
        {
            queuedSteps = 0;
            StartCoroutine(AutoPlayDelay(part.flight.stepInterval));
        }
        else if (queuedSteps > 0)
        {
            queuedSteps--;
            BeginStep();
        }
    }

    IEnumerator AutoPlayDelay(float seconds)
    {
        if (seconds > 0f) yield return new WaitForSeconds(seconds);
        if (autoPlay && !IsFlying && level != null && stepIndex < level.parts.Count) BeginStep();
    }

    void StopFlight()
    {
        StopAllCoroutines();       // also kills any pending auto-play delay
        flightRoutine = null;
        flyingPart = null;
        flightProgress = 0f;
        queuedSteps = 0;
    }

    GameObject Spawn(LevelConfig.Part part, Vector3 position, Vector3 euler, Vector3 scale)
    {
        string resource = LevelConfig.ToResourcePath(part.modelPath);
        GameObject prefab = string.IsNullOrEmpty(resource) ? null : Resources.Load<GameObject>(resource);

        GameObject go;
        if (prefab != null)
        {
            go = Instantiate(prefab, partsRoot);
        }
        else if (showMissingPlaceholder)
        {
            go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.transform.SetParent(partsRoot, false);
            Debug.LogWarning("[LevelDirector] missing Resources model '" + resource +
                             "' for " + part.model + " (row " + (part.rowIndex + 1) + ") - placeholder shown");
        }
        else
        {
            Debug.LogWarning("[LevelDirector] missing Resources model '" + resource + "' for " + part.model);
            return null;
        }

        go.name = string.IsNullOrEmpty(part.model) ? "Part_" + part.id : part.model;
        var t = go.transform;
        t.localPosition = position;
        t.localEulerAngles = euler;
        t.localScale = scale;
        return go;
    }

    void ClearParts()
    {
        for (int i = 0; i < staged.Count; i++)
            if (staged[i] != null) Destroy(staged[i]);
        staged.Clear();
        // Also clear anything a previous session left under the root.
        if (partsRoot != null)
            for (int i = partsRoot.childCount - 1; i >= 0; i--)
                Destroy(partsRoot.GetChild(i).gameObject);
    }

    bool EnsureLoaded()
    {
        if (loaded && config != null) return true;
        ReloadConfig();
        return config != null && config.LevelCount > 0;
    }

    void Notify()
    {
        if (StateChanged != null) StateChanged(this);
    }

    void Log(string message)
    {
        if (logDiagnostics) Debug.Log("[LevelDirector] " + message);
    }
}
