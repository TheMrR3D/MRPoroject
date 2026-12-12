using UnityEngine;
using UnityEngine.XR;

/// <summary>
/// Input front-end for the level system: keyboard in the editor, controller buttons on the headset.
/// Kept separate from AircraftMenu on purpose - that menu owns the trigger for mode selection, so
/// the level controls use A/X (primaryButton) and B/Y (secondaryButton) instead of the trigger.
/// Keyboard: Space/Enter = install next step, N/P = next/previous level, R = reset, F5 = reload
/// the CSV, T = toggle auto play, 1-9 = jump to level. A UI menu can also call the public methods.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(LevelDirector))]
public class LevelSelector : MonoBehaviour
{
    [Tooltip("Also accept keyboard shortcuts when running on a headset (harmless, no keyboard there).")]
    public bool keyboardShortcuts = true;
    public bool logDiagnostics = false;

    LevelDirector director;
    bool wasPrimary, wasSecondary;

    void Awake()
    {
        director = GetComponent<LevelDirector>();
    }

    void Update()
    {
        if (director == null) return;
        if (keyboardShortcuts) ReadKeyboard();
        ReadController();
    }

    void ReadKeyboard()
    {
        if (Input.GetKeyDown(KeyCode.Space) || Input.GetKeyDown(KeyCode.Return))
            NextStep();
        if (Input.GetKeyDown(KeyCode.N)) NextLevel();
        if (Input.GetKeyDown(KeyCode.P)) PrevLevel();
        if (Input.GetKeyDown(KeyCode.R)) director.ResetLevel();
        if (Input.GetKeyDown(KeyCode.F5)) director.ReloadConfig();
        if (Input.GetKeyDown(KeyCode.T)) director.SetAutoPlay(!director.autoPlay);
        for (int i = 1; i <= 9; i++)
            if (Input.GetKeyDown((KeyCode)((int)KeyCode.Alpha1 + i - 1))) SelectByIndex(i - 1);
    }

    void ReadController()
    {
        var device = InputDevices.GetDeviceAtXRNode(XRNode.RightHand);
        bool primary = device.isValid && device.TryGetFeatureValue(CommonUsages.primaryButton, out bool p) && p;
        bool secondary = device.isValid && device.TryGetFeatureValue(CommonUsages.secondaryButton, out bool s) && s;

        if (primary && !wasPrimary) NextStep();
        if (secondary && !wasSecondary) NextLevel();
        wasPrimary = primary;
        wasSecondary = secondary;
    }

    public void NextStep()
    {
        director.InstallNext();
        Log("InstallNext");
    }

    public void NextLevel()
    {
        director.NextLevel();
        Log("NextLevel");
    }

    public void PrevLevel()
    {
        director.PreviousLevel();
        Log("PrevLevel");
    }

    /// <summary>Index is 0-based into the level list (sorted by 模型组).</summary>
    public void SelectByIndex(int index)
    {
        var set = LevelConfig.Current;
        if (index < 0 || index >= set.LevelCount) return;
        director.SelectLevel(set.levels[index].group);
        Log("Select group " + set.levels[index].group);
    }

    /// <summary>Group id (模型组) from the sheet, for wiring UI buttons in the inspector.</summary>
    public void SelectGroup(int group)
    {
        director.SelectLevel(group);
        Log("Select group " + group);
    }

    void Log(string message)
    {
        if (logDiagnostics) Debug.Log("[LevelSelector] " + message);
    }
}
