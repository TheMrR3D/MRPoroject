using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR;

/// <summary>
/// Demo10 only: the smallest possible screw test.
///
/// No lesson, no gates, no following the driver - the screw answers the flat-blade driver at its
/// tip, turns about ONE explicit local axis and creeps out along that same axis. The axis is given
/// (<see cref="localAxis"/>, local Z by default) instead of being guessed from the mesh bounds, so
/// what the headset shows is exactly "rotate about local Z, translate along local Z".
///
/// For comparison it also logs the axis the lesson used to guess from the mesh bounds (the thinnest
/// side of the box), so the two can be compared on the same screw.
///
/// Reset: primary button (A / X) on the left controller puts every screw back.
/// </summary>
[DisallowMultipleComponent]
public class ScrewSpinTest : MonoBehaviour
{
    [Header("Tool")]
    public ToolRack rack;
    public int driverToolIndex = 0;

    [Header("Contact")]
    [Tooltip("The driver tip has to be this close to the screw before it can be turned.")]
    public float contactMeters = 0.02f;
    [Tooltip("Once it is out, the driver tip has to be this close to pick the loose screw up.")]
    public float grabMeters = 0.05f;

    [Header("Twist -> rise")]
    [Tooltip("The thread axis as measured in the model. Diagnostics only: the screw does not turn.")]
    public Vector3 localAxis = Vector3.forward;
    [Tooltip("Degrees of wrist twist per full turn. Only used to label progress.")]
    public float turnDegrees = 360f;
    [Tooltip("How far the screw climbs (world up) per full 360 degrees of wrist twist.")]
    public float riseMetersPerTurn = 0.02f;
    [Tooltip("The screw leaves its seat once it is this far above it, and starts floating.")]
    public float maxRiseMeters = 0.02f;

    [Header("Reset")]
    public bool resetOnLeftPrimary = true;

    [Header("Diagnostics")]
    public bool logDiagnostics = true;

    static readonly List<ScrewSpinTest> All = new List<ScrewSpinTest>();

    /// <summary>Seated -> twisted out and floating -> picked up and carried.</summary>
    enum State { InSeat, Floating, Held }

    State state = State.InSeat;
    Vector3 grabOffset;
    MeshFilter filter;
    Vector3 homeLocalPosition;
    Quaternion homeLocalRotation;
    Transform homeParent;

    float turned;
    float turnedSigned;
    int lastLoggedStep = -10;
    Vector3 previousReference;
    Vector3 homeWorldPosition;
    Quaternion homeWorldRotation = Quaternion.identity;
    Vector3 seatCentre;
    bool hasHomeWorld;
    bool engaged;
    bool hasReference;
    bool wasTriggerDown;
    bool wasPrimaryDown;
    bool loggedGeometry;

    public bool IsOut => Rise >= maxRiseMeters - 1e-4f;
    public float Progress => Mathf.Clamp01(Rise / Mathf.Max(0.0001f, maxRiseMeters));

    /// <summary>Metres climbed above the seat: wrist twist in, straight-up motion out.</summary>
    float Rise => Mathf.Clamp(turnedSigned / 360f * riseMetersPerTurn, 0f, maxRiseMeters);

    Vector3 AxisWorld => transform.TransformDirection(localAxis).normalized;

    /// <summary>The screw's seat centre, so contact stays measured from the hole as the head climbs.</summary>
    Vector3 ContactCentre => hasHomeWorld ? seatCentre : CentreWorld;

    Vector3 CentreWorld
    {
        get
        {
            if (filter == null) filter = GetComponent<MeshFilter>();
            return filter != null && filter.sharedMesh != null
                ? transform.TransformPoint(filter.sharedMesh.bounds.center)
                : transform.position;
        }
    }

    void Awake()
    {
        if (rack == null) rack = FindAnyObjectByType<ToolRack>();
        filter = GetComponent<MeshFilter>();
        homeParent = transform.parent;
        homeLocalPosition = transform.localPosition;
        homeLocalRotation = transform.localRotation;
    }

    void OnEnable() => All.Add(this);
    void OnDisable() => All.Remove(this);

    void Update()
    {
        if (rack == null) rack = FindAnyObjectByType<ToolRack>();

        LogGeometryOnce();

        if (resetOnLeftPrimary && PrimaryDown())
        {
            foreach (var screw in All) if (screw != null) screw.ResetScrew();
            Debug.Log("[ScrewSpinTest] all screws reset");
        }

        bool pressed = TriggerDown();
        bool edge = pressed && !wasTriggerDown;   // one grab / one place per press
        wasTriggerDown = pressed;

        if (rack == null || !rack.TryGetWorkingTip(out Vector3 tip)) return;
        if (rack.EquippedIndex != driverToolIndex)
        {
            Disengage();
            return;
        }

        switch (state)
        {
            case State.InSeat: UpdateInSeat(tip, pressed); break;
            case State.Floating: UpdateFloating(tip, edge); break;
            case State.Held: UpdateHeld(tip, edge); break;
        }
    }

    /// <summary>In its hole: tip within contactMeters, trigger held, wrist twist lifts it straight up.</summary>
    void UpdateInSeat(Vector3 tip, bool pressed)
    {
        if (!pressed)
        {
            Disengage();
            return;
        }

        // Contact only decides whether the driver catches the screw. Once it has been caught the
        // screw climbs away from the tool, so re-testing the distance would let go after a few
        // millimetres: hold the trigger and the screw stays caught until the trigger comes up.
        if (!engaged)
        {
            if (NearestTo(tip) != this) { Disengage(); return; }
            if (Vector3.Distance(tip, ContactCentre) > contactMeters) { Disengage(); return; }
            engaged = true;
            hasReference = false;
            CaptureHome();
        }

        Turn();

        if (Rise >= maxRiseMeters - 1e-5f) BecomeFloating();
    }

    /// <summary>
    /// Screwed out: it leaves the hole and hangs where it is - no gravity, no parenting, no
    /// rotation. The trigger has to be released and pressed again before it can be picked up,
    /// otherwise the press that was still turning it would grab it on the same frame.
    /// </summary>
    void BecomeFloating()
    {
        transform.position = homeWorldPosition + Vector3.up * maxRiseMeters;
        transform.rotation = homeWorldRotation;
        Disengage();
        state = State.Floating;
        Debug.Log($"[ScrewSpinTest] {name}: out of its seat, floating {maxRiseMeters:F3} m above it");
    }

    /// <summary>Loose in mid-air: a trigger press with the tip close enough picks it up.</summary>
    void UpdateFloating(Vector3 tip, bool edge)
    {
        if (!edge) return;
        if (NearestTo(tip) != this) return;
        if (Vector3.Distance(tip, CentreWorld) > grabMeters) return;

        grabOffset = transform.position - tip;
        state = State.Held;
        Debug.Log($"[ScrewSpinTest] {name}: picked up");
    }

    /// <summary>Carried: follows the driver tip exactly as it was held, until the next trigger press.</summary>
    void UpdateHeld(Vector3 tip, bool edge)
    {
        transform.position = tip + grabOffset;

        if (!edge) return;
        state = State.Floating;
        Debug.Log($"[ScrewSpinTest] {name}: placed mid-air at {transform.position.ToString("F3")}");
    }

    void Disengage()
    {
        engaged = false;
        hasReference = false;
    }

    /// <summary>
    /// Wrist twist in, straight-up motion out.
    ///
    /// The screw is deliberately NOT rotated: the thread axis in this model is nowhere near
    /// vertical and it does not pass through the screw's centre, so turning it read as the screw
    /// swinging around a point below itself. And it does not travel along that axis either, for
    /// the same reason - that walks it sideways out of the hole. The only motion left is a pure
    /// climb along world up, proportional to how far the wrist has been twisted.
    /// </summary>
    void Turn()
    {
        if (rack == null || rack.socket == null) return;
        Vector3 axis = AxisWorld;

        Vector3 reference = Vector3.ProjectOnPlane(rack.socket.up, axis);
        if (reference.sqrMagnitude < 1e-6f) reference = Vector3.ProjectOnPlane(rack.socket.right, axis);
        if (reference.sqrMagnitude < 1e-6f) return;
        reference.Normalize();

        if (!hasReference)
        {
            previousReference = reference;
            hasReference = true;
            CaptureHome();
            return;
        }

        // Signed: twisting back lowers the screw again instead of accumulating on one side.
        float delta = Vector3.SignedAngle(previousReference, reference, axis);
        previousReference = reference;
        if (Mathf.Abs(delta) < 0.01f) return;

        turnedSigned += delta;
        turned = Mathf.Abs(turnedSigned);
        ApplyRise();

        if (logDiagnostics)
        {
            int step = Mathf.FloorToInt(turned / 30f);
            if (step != lastLoggedStep)
            {
                lastLoggedStep = step;
                Debug.Log($"[ScrewSpinTest] {name}: twist={turned:F0} deg rise={Rise:F3} m " +
                          $"progress={Progress:F2}");
            }
        }
    }

    /// <summary>
    /// The seat pose, taken the first moment the screw is worked on - by then the engine has
    /// already been placed in front of the player, so this is its real world position.
    /// </summary>
    void CaptureHome()
    {
        homeWorldPosition = transform.position;
        homeWorldRotation = transform.rotation;
        seatCentre = CentreWorld;
        hasHomeWorld = true;
    }

    /// <summary>Rebuilt from the seat pose every frame: position climbs world up, rotation is frozen.</summary>
    void ApplyRise()
    {
        if (!hasHomeWorld) CaptureHome();
        transform.position = homeWorldPosition + Vector3.up * Rise;
        transform.rotation = homeWorldRotation;
    }

    Vector3 LocalCentre()
    {
        if (filter == null) filter = GetComponent<MeshFilter>();
        return filter != null && filter.sharedMesh != null
            ? filter.sharedMesh.bounds.center
            : Vector3.zero;
    }

    public void ResetScrew()
    {
        if (homeParent != null)
        {
            transform.SetParent(homeParent, false);
            transform.localPosition = homeLocalPosition;
            transform.localRotation = homeLocalRotation;
        }
        turned = 0f;
        turnedSigned = 0f;
        lastLoggedStep = -10;
        hasReference = false;
        wasTriggerDown = false;
        engaged = false;
        state = State.InSeat;
        hasHomeWorld = false;   // re-captured from the seat on the next grab
    }

    static ScrewSpinTest NearestTo(Vector3 tip)
    {
        ScrewSpinTest best = null;
        float bestDistance = float.MaxValue;
        for (int i = 0; i < All.Count; i++)
        {
            var screw = All[i];
            if (screw == null) continue;
            if (screw.state == State.Held) continue;        // already in the hand
            float d = Vector3.Distance(tip, screw.state == State.InSeat
                ? screw.ContactCentre
                : screw.CentreWorld);
            if (d < bestDistance) { bestDistance = d; best = screw; }
        }
        return best;
    }

    /// <summary>Logs the given axis next to the one the lesson derives from the mesh bounds.</summary>
    void LogGeometryOnce()
    {
        if (loggedGeometry || filter == null || filter.sharedMesh == null) return;
        loggedGeometry = true;

        Bounds bounds = filter.sharedMesh.bounds;
        Vector3 guessedLocal = Vector3.up;
        if (bounds.size.x <= bounds.size.y && bounds.size.x <= bounds.size.z) guessedLocal = Vector3.right;
        else if (bounds.size.z <= bounds.size.y && bounds.size.z <= bounds.size.x) guessedLocal = Vector3.forward;

        Debug.Log($"[ScrewSpinTest] {name}: giving={localAxis.ToString("F2")} -> world {AxisWorld.ToString("F3")} | " +
                  $"bounds-guess={guessedLocal.ToString("F2")} | meshSize={bounds.size.ToString("F4")} | " +
                  $"localScale={transform.lossyScale.ToString("F3")}");
    }

    static bool TriggerDown()
    {
        var devices = new List<InputDevice>();
        InputDevices.GetDevicesAtXRNode(XRNode.RightHand, devices);
        for (int i = 0; i < devices.Count; i++)
        {
            if (devices[i].TryGetFeatureValue(CommonUsages.triggerButton, out bool button) && button) return true;
            if (devices[i].TryGetFeatureValue(CommonUsages.trigger, out float value) && value > 0.6f) return true;
        }
        return false;
    }

    bool PrimaryDown()
    {
        var devices = new List<InputDevice>();
        InputDevices.GetDevicesAtXRNode(XRNode.LeftHand, devices);
        bool any = false;
        for (int i = 0; i < devices.Count; i++)
            if (devices[i].TryGetFeatureValue(CommonUsages.primaryButton, out bool v) && v) any = true;

        // Edge trigger: reset once per press, not every frame it is held.
        if (any && !wasPrimaryDown) { wasPrimaryDown = true; return true; }
        if (!any) wasPrimaryDown = false;
        return false;
    }
}
