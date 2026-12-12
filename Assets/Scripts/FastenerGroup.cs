using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR;

/// <summary>
/// All the pins that hold one panel on, treated as a single object.
///
/// Not one fastener at a time: the set is one thing, so pointing the tool at any of the pins and
/// pulling the trigger takes the whole set off in one movement - no per-pin turns to trace, one
/// gesture per panel. That also makes the panel a two-step job (undo the set, then lift it) instead
/// of a sixteen-step one, which is what this demo needs.
///
/// While the set is in, <see cref="IsLocked"/> keeps <see cref="PartToggleDrag"/> from lifting the
/// panel, which is the point of having tools at all.
/// </summary>
[DisallowMultipleComponent]
public class FastenerGroup : MonoBehaviour
{
    [Header("Members")]
    [Tooltip("Pins of this panel. Collected from the children when left empty.")]
    public FastenerBolt[] bolts;

    [Header("Tool")]
    [Tooltip("Rack the working tool comes from. Found at run time when left empty.")]
    public ToolRack rack;
    [Tooltip("Slots in ToolRack.tools that can undo this set. 0 is the flat-blade driver.")]
    public int[] driverToolIndices = { 0 };
    public XRNode hand = XRNode.RightHand;

    [Header("Contact")]
    [Tooltip("Distance from the tool's working end to the nearest pin that counts as contact.")]
    public float contactMeters = 0.09f;
    [Tooltip("Inside this radius the whole set lights up, so it is findable before the trigger.")]
    public float highlightMeters = 0.20f;

    [Header("Take-off")]
    [Tooltip("How long the set takes to come off. Short on purpose: one gesture, no threading.")]
    public float removalSeconds = 0.45f;
    [Tooltip("How far the set travels out of the panel before it is switched off.")]
    public float removalTravelMeters = 0.06f;

    [Header("Diagnostics")]
    public bool logDiagnostics = true;

    /// <summary>Raised once when the set has come off.</summary>
    public static event Action<FastenerGroup> Removed;

    static readonly Color InPlaceTint = Color.white;
    static readonly Color HighlightTint = new Color(1f, 0.86f, 0.30f);

    readonly List<FastenerBolt> buffer = new List<FastenerBolt>();
    readonly List<InputDevice> devices = new List<InputDevice>();

    bool collected;
    bool highlighted;
    bool taken;
    bool takingOff;
    bool wasPressed;
    Coroutine job;

    /// <summary>True while the set is still in the panel, i.e. the panel must not be lifted yet.</summary>
    public bool IsLocked => !taken && Total > 0;

    public int Total
    {
        get
        {
            Collect();
            return buffer.Count;
        }
    }

    /// <summary>Pins still holding the panel on: all of them, or none once the set is off.</summary>
    public int Remaining => IsLocked ? Total : 0;

    void Awake()
    {
        if (rack == null) rack = FindAnyObjectByType<ToolRack>();
        Collect();
    }

    void Collect()
    {
        if (collected) return;
        collected = true;

        buffer.Clear();
        if (bolts != null && bolts.Length > 0)
        {
            for (int i = 0; i < bolts.Length; i++)
                if (bolts[i] != null) buffer.Add(bolts[i]);
        }
        else
        {
            buffer.AddRange(GetComponentsInChildren<FastenerBolt>(true));
        }
    }

    void Update()
    {
        if (taken || takingOff) return;
        Collect();
        if (buffer.Count == 0) return;

        if (rack == null) rack = FindAnyObjectByType<ToolRack>();
        if (rack == null || !IsDriverEquipped(rack.EquippedIndex) ||
            !rack.TryGetWorkingTip(out Vector3 tip))
        {
            SetHighlight(false);
            wasPressed = false;
            return;
        }

        float distance = NearestPinDistance(tip);
        SetHighlight(distance <= highlightMeters);

        bool pressed = distance <= contactMeters && TriggerDown();
        if (pressed && !wasPressed) job = StartCoroutine(TakeOff());
        wasPressed = pressed;
    }

    bool IsDriverEquipped(int index)
    {
        if (index < 0) return false;
        if (driverToolIndices == null || driverToolIndices.Length == 0) return true;
        for (int i = 0; i < driverToolIndices.Length; i++)
            if (driverToolIndices[i] == index) return true;
        return false;
    }

    /// <summary>Closest pin to the tool's working end. Measured per pin, not against the set's box:
    /// a box around eight scattered pins covers the whole panel and would fire from anywhere.</summary>
    float NearestPinDistance(Vector3 tip)
    {
        float best = float.MaxValue;
        for (int i = 0; i < buffer.Count; i++)
        {
            var bolt = buffer[i];
            if (bolt == null || bolt.IsRemoved) continue;

            Vector3 centre = PinCentre(bolt);
            float d = Vector3.Distance(tip, centre);
            if (d < best) best = d;
        }
        return best;
    }

    static Vector3 PinCentre(FastenerBolt bolt)
    {
        var renderers = bolt.GetComponentsInChildren<Renderer>(true);
        bool started = false;
        Bounds b = default;
        for (int i = 0; i < renderers.Length; i++)
        {
            var r = renderers[i];
            if (r == null) continue;
            if (!started) { b = r.bounds; started = true; }
            else b.Encapsulate(r.bounds);
        }
        return started ? b.center : bolt.transform.position;
    }

    IEnumerator TakeOff()
    {
        takingOff = true;
        SetHighlight(false);

        Vector3 direction = ExitDirection();

        var from = new Vector3[buffer.Count];
        var scale = new Vector3[buffer.Count];
        for (int i = 0; i < buffer.Count; i++)
        {
            var bolt = buffer[i];
            if (bolt == null) continue;
            from[i] = bolt.transform.position;
            scale[i] = bolt.transform.localScale;
        }

        Log($"taking the set off: {buffer.Count} pin(s), {removalTravelMeters * 1000f:F0} mm out");

        float elapsed = 0f;
        while (elapsed < removalSeconds)
        {
            elapsed += Time.deltaTime;
            float t = Mathf.Clamp01(elapsed / Mathf.Max(removalSeconds, 0.01f));
            float eased = t * t;

            for (int i = 0; i < buffer.Count; i++)
            {
                var bolt = buffer[i];
                if (bolt == null) continue;
                bolt.transform.position = from[i] + direction * (removalTravelMeters * eased);
                bolt.transform.localScale = scale[i] * Mathf.Lerp(1f, 0.25f, eased);
            }
            yield return null;
        }

        for (int i = 0; i < buffer.Count; i++)
        {
            var bolt = buffer[i];
            if (bolt != null) bolt.SetRemoved(true);
        }

        taken = true;
        takingOff = false;
        job = null;
        Log("set is out - the panel can be lifted now");
        Removed?.Invoke(this);
    }

    /// <summary>Outward direction: from the panel's own centre to the set's centre.</summary>
    Vector3 ExitDirection()
    {
        Vector3 groupCentre = Vector3.zero;
        int counted = 0;
        for (int i = 0; i < buffer.Count; i++)
        {
            var bolt = buffer[i];
            if (bolt == null) continue;
            groupCentre += PinCentre(bolt);
            counted++;
        }
        if (counted == 0) return Vector3.up;
        groupCentre /= counted;

        Vector3 outward = groupCentre - transform.position;
        if (outward.sqrMagnitude > 1e-8f) return outward.normalized;

        // Panel pivot sitting on the set: fall back to the panel's own up axis.
        return transform.up;
    }

    void SetHighlight(bool on)
    {
        if (highlighted == on) return;
        highlighted = on;

        Color tint = on ? HighlightTint : InPlaceTint;
        for (int i = 0; i < buffer.Count; i++)
        {
            var bolt = buffer[i];
            if (bolt == null || bolt.IsRemoved) continue;
            bolt.SetTint(tint);
        }
    }

    /// <summary>Puts the whole set back, so returning to the overview restores a fastened panel.</summary>
    public void ResetAll()
    {
        if (job != null) StopCoroutine(job);
        job = null;

        takingOff = false;
        taken = false;
        wasPressed = false;
        highlighted = false;

        Collect();
        for (int i = 0; i < buffer.Count; i++)
        {
            var bolt = buffer[i];
            if (bolt != null) bolt.ResetBolt();
        }
    }

    /// <summary>Called by the panel when a grab was refused, so the log says why.</summary>
    public void LogLocked(string who)
    {
        if (!logDiagnostics) return;
        Debug.Log($"[FastenerGroup] {who}: {Remaining} pin(s) still in - panel is fastened");
    }

    bool TriggerDown()
    {
        devices.Clear();
        InputDevices.GetDevicesAtXRNode(hand, devices);

        for (int i = 0; i < devices.Count; i++)
        {
            var d = devices[i];
            if (d.TryGetFeatureValue(CommonUsages.triggerButton, out bool button) && button) return true;
            if (d.TryGetFeatureValue(CommonUsages.trigger, out float value) && value > 0.6f) return true;
        }
        return false;
    }

    void Log(string message)
    {
        if (!logDiagnostics) return;
        Debug.Log($"[FastenerGroup] {name}: {message}");
    }
}
