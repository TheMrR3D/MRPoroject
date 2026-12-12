using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR;

/// <summary>
/// One screw of the lesson. 2.6 keeps demo10's screw handling and adds the parts tray:
///
///  - the driver tip has to be within <see cref="contactMeters"/> of the screw, then the trigger
///    catches it; wrist twist lifts it straight up, <see cref="riseMetersPerTurn"/> per full turn;
///  - nothing moves unless the wrist is actually turning: sub-degree noise is ignored and a
///    per-frame jump (the tool being re-seated, the hand re-acquired) is discarded instead of
///    being read as a turn;
///  - it is NOT rotated, and it does not travel along the thread axis - that axis is neither
///    vertical nor through the screw's centre in this model, so both read as the screw swinging
///    around a point below itself and walking sideways out of the hole;
///  - after <see cref="maxRiseMeters"/> it leaves the seat, flies to its silhouette on the parts
///    tray (<see cref="boardSlot"/>) and stays there.
///
/// <see cref="lockedByCourse"/> and the hints are the lesson's own gating, not the screw's motion,
/// so they are kept as they were.
/// </summary>
[DisallowMultipleComponent]
public class ScrewBolt : MonoBehaviour
{
    [Header("Identity")]
    public string screwId = "A_Outer";

    [Header("Tool")]
    [Tooltip("Rack the driver comes from. Found at run time when left empty.")]
    public ToolRack rack;
    [Tooltip("Slot in ToolRack.tools that can turn this screw. 0 is the flat-blade driver.")]
    public int driverToolIndex = 0;
    public XRNode hand = XRNode.RightHand;

    [Header("Contact")]
    [Tooltip("The driver tip has to be this close to the screw before it can be turned.")]
    public float contactMeters = 0.02f;
    [Tooltip("Tip-to-screw distance that earns the wrong-tool hint.")]
    public float hintMeters = 0.16f;
    [Tooltip("How often the wrong-tool hint may fire, so it does not spam.")]
    public float hintSeconds = 2.5f;

    [Header("Twist -> rise")]
    [Tooltip("Degrees of wrist twist per full turn. Only used to label progress.")]
    public float turnDegrees = 360f;
    [Tooltip("How far the screw climbs (world up) per full 360 degrees of wrist twist.")]
    public float riseMetersPerTurn = 0.02f;
    [Tooltip("The screw leaves its seat once it is this far above it.")]
    public float maxRiseMeters = 0.01f;
    [Tooltip("Wrist turn, in degrees, that takes the screw out of its seat. Half a turn matches the " +
             "1 cm climb at the default 2 cm per turn, and unlike a height test it is the same for " +
             "every screw whatever axis that screw happens to lie on.")]
    public float turnDegreesToRelease = 180f;
    [Tooltip("Per-frame twist below this is hand noise, not a turn.")]
    public float twistDeadzoneDegrees = 0.5f;
    [Tooltip("A per-frame twist above this is a jump (tool re-seated, hand re-acquired), not a turn.")]
    public float twistJumpDegrees = 40f;

    [Header("Tray")]
    [Tooltip("Silhouette on the parts tray this screw belongs to. Leave empty for no tray: the " +
             "screw then just stays where it came out.")]
    public Transform boardSlot;

    [Header("Carrying")]
    [Tooltip("How close the carried screw must get to its silhouette before the trigger puts it down.")]
    public float carrySnapMeters = 0.06f;
    [Tooltip("How tightly the carried screw follows the driver tip. Higher is stiffer.")]
    public float carryFollowSpeed = 18f;
    [Tooltip("Inside this distance the hint changes from 'find the silhouette' to 'press the trigger'.")]
    public float carryHintMeters = 0.14f;

    [Header("Order")]
    [Tooltip("The course decides when this screw may be turned (B group waits for A).")]
    public bool lockedByCourse;

    [Header("Diagnostics")]
    public bool logDiagnostics = true;

    /// <summary>Seated -> carried on the driver tip -> pressed into its silhouette.</summary>
    enum State { InSeat, Carried, Boarded }

    static readonly List<ScrewBolt> All = new List<ScrewBolt>();

    readonly List<InputDevice> devices = new List<InputDevice>();

    MeshFilter filter;
    Transform homeParent;
    Vector3 homeLocalPosition;
    Quaternion homeLocalRotation = Quaternion.identity;

    // Taken the first moment the screw is worked on, not at Start: the engine copy is re-posed and
    // rescaled every time the lesson is entered, so anything read early is stale by then.
    Vector3 seatWorldPosition;
    Quaternion seatWorldRotation = Quaternion.identity;
    Vector3 seatCentre;
    Vector3 centreOffset;
    bool hasSeat;

    State state = State.InSeat;
    float twist;
    int lastLoggedStep = -10;
    Quaternion previousSocketRotation = Quaternion.identity;
    // World thread axis, read once when the seat is captured. Never taken from the live transform:
    // these parts are non-uniformly scaled, so reading it every frame made one screw answer to the
    // same wrist turn differently from the other three.
    Vector3 threadAxis = Vector3.forward;
    bool hasReference;
    bool engaged;
    bool wasTriggerDown;
    float nextHintAt;
    bool ready;
    // World point the carried screw hangs from: the driver tip, re-read every frame while a tool is
    // still in the hand, frozen otherwise so a put-down tool does not leave the screw dangling.
    Vector3 carryTip;
    Collider[] ownColliders;
    PartsBoard board;

    /// <summary>Held by the course for the guide panel: true once this screw is out of its hole.</summary>
    public bool IsRemoved => state != State.InSeat;

    /// <summary>0..1 of the climb out, for the guide panel.</summary>
    public float Progress => Mathf.Clamp01(Mathf.Abs(twist) / Mathf.Max(1f, turnDegreesToRelease));

    /// <summary>Metres climbed above the seat: wrist twist in, straight-up motion out.</summary>
    float Rise => Mathf.Clamp(twist / 360f * riseMetersPerTurn, 0f, maxRiseMeters);

    /// <summary>The seat centre, so contact stays measured from the hole as the head climbs.</summary>
    Vector3 ContactCentre => hasSeat ? seatCentre : CentreWorld;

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
    }

    void Start()
    {
        // Not in Awake: the engine copy is switched on and then scaled to the presentation size in
        // the same breath, and the screw's home pose has to be read after that.
        Recapture();
        ready = true;
    }

    void OnEnable()
    {
        if (!All.Contains(this)) All.Add(this);
    }

    void OnDisable()
    {
        All.Remove(this);
    }

    /// <summary>
    /// Re-reads the resting pose. Called when the high-detail engine is detached, turned and
    /// rescaled on entering the lesson - the seat pose is stored as a LOCAL pose so it follows the
    /// model however it is re-posed, and the world seat is dropped so the next grab re-reads it.
    /// </summary>
    public void Recapture()
    {
        if (state == State.InSeat && transform.parent != null)
        {
            homeParent = transform.parent;
            homeLocalPosition = transform.localPosition;
            homeLocalRotation = transform.localRotation;
        }

        hasSeat = false;
    }

    void Update()
    {
        if (!ready) return;

        bool pressed = TriggerDown();
        bool pressedEdge = pressed && !wasTriggerDown;
        wasTriggerDown = pressed;

        if (state == State.Carried) { UpdateCarry(pressedEdge); return; }
        if (state == State.Boarded) { ParkOnTray(); return; }

        if (rack == null)
        {
            rack = FindAnyObjectByType<ToolRack>();
            if (rack == null) return;
        }
        if (!rack.TryGetWorkingTip(out Vector3 tip)) return;

        // Four screws, and the two of a pair are barely a millimetre apart at presentation size: a
        // plain distance test would turn several of them at once. Only the screw closest to the tip
        // answers, so each one has its own progress as the lesson asks.
        float distance = Vector3.Distance(tip, ContactCentre);
        bool mine = NearestTo(tip) == this;

        if (lockedByCourse)
        {
            if (mine && pressed && distance <= hintMeters) Hint("这一步还没解锁，先完成前面的拆装");
            return;
        }

        if (!mine || distance > hintMeters)
        {
            Disengage();
            return;
        }

        if (rack.EquippedIndex != driverToolIndex)
        {
            Hint("需要用一字螺丝刀");
            Disengage();
            return;
        }

        UpdateInSeat(tip, pressed);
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
            if (Vector3.Distance(tip, ContactCentre) > contactMeters) { Disengage(); return; }
            engaged = true;
            hasReference = false;
            CaptureSeat();
        }

        AccumulateTwist();

        // Keyed on the turn, not on the climb: the climb is clamped, so a screw that answers the
        // wrist a little slower would otherwise sit at the top of its travel until it caught up.
        if (Mathf.Abs(twist) >= turnDegreesToRelease) BeginCarry();
    }

    /// <summary>
    /// Out of its hole: the screw stays on the driver tip and goes wherever the hand takes it. It
    /// cannot be dropped on the way - letting go means pressing the trigger over the silhouette,
    /// which is what makes the player look at the tray instead of watching the screw fly.
    /// </summary>
    void BeginCarry()
    {
        Disengage();
        state = State.Carried;

        if (rack != null && rack.TryGetWorkingTip(out Vector3 tip)) carryTip = tip;
        else carryTip = transform.position + centreOffset;

        // The screw is on the driver now; a second hand must not be able to pull it off the way.
        SetOwnColliders(false);

        board = boardSlot != null ? boardSlot.GetComponentInParent<PartsBoard>() : null;
        if (board != null) board.SetHighlight(transform, true);

        Log("out of its seat - carried on the driver tip, waiting for its silhouette");
        Hint("螺丝拧下来了：移到面板上对应的虚影处，按扳机放下");
    }

    /// <summary>Hangs off the driver tip; the trigger puts it down, but only over the right silhouette.</summary>
    void UpdateCarry(bool pressedEdge)
    {
        if (rack == null) rack = FindAnyObjectByType<ToolRack>();
        if (rack != null && rack.TryGetWorkingTip(out Vector3 tip)) carryTip = tip;

        Vector3 want = carryTip - centreOffset;
        float k = 1f - Mathf.Exp(-carryFollowSpeed * Time.deltaTime);
        transform.position = Vector3.Lerp(transform.position, want, k);

        if (boardSlot == null)
        {
            state = State.Boarded;
            SetOwnColliders(true);
            Log("out of its seat (no tray) - left where it was released");
            return;
        }

        float distance = Vector3.Distance(transform.position, boardSlot.position);

        if (pressedEdge)
        {
            if (distance <= carrySnapMeters)
            {
                SeatOnBoard();
                return;
            }

            Hint(distance <= carryHintMeters
                ? "再靠近一点虚影，然后按扳机"
                : "把螺丝移到面板上对应的虚影处");
            return;
        }

        if (distance <= carryHintMeters) Hint("对准虚影了：按扳机放下");
    }

    /// <summary>Pressed home: hands the pose to the tray, which hides the silhouette and snaps it in.</summary>
    void SeatOnBoard()
    {
        state = State.Boarded;
        SetOwnColliders(true);

        if (board == null && boardSlot != null)
            board = boardSlot.GetComponentInParent<PartsBoard>();

        if (board != null) board.PlaceAutomatic(transform);
        else if (boardSlot != null) transform.position = boardSlot.position - centreOffset;

        Log($"seated on the tray slot '{boardSlot.name}'");
    }

    /// <summary>The tray follows the head, so the parked pose is re-read every frame.</summary>
    void ParkOnTray()
    {
        if (boardSlot == null) return;
        transform.position = boardSlot.position - centreOffset;
    }

    void SetOwnColliders(bool on)
    {
        if (ownColliders == null || ownColliders.Length == 0)
            ownColliders = GetComponentsInChildren<Collider>(true);

        for (int i = 0; i < ownColliders.Length; i++)
            if (ownColliders[i] != null) ownColliders[i].enabled = on;
    }

    void Disengage()
    {
        engaged = false;
        hasReference = false;
    }

    void CaptureSeat()
    {
        seatWorldPosition = transform.position;
        seatWorldRotation = transform.rotation;
        threadAxis = (seatWorldRotation * Vector3.forward).normalized;
        seatCentre = CentreWorld;
        centreOffset = seatCentre - transform.position;
        hasSeat = true;
    }

    /// <summary>
    /// The screw the driver is actually on. Needed because the four heads are only a few millimetres
    /// apart once the model is scaled down for the lesson: without arbitration one wrist turn would
    /// drive several of them at once.
    /// </summary>
    static ScrewBolt NearestTo(Vector3 tip)
    {
        ScrewBolt best = null;
        float bestDistance = float.MaxValue;
        for (int i = 0; i < All.Count; i++)
        {
            var screw = All[i];
            if (screw == null || !screw.ready || screw.state != State.InSeat) continue;
            float d = Vector3.Distance(tip, screw.ContactCentre);
            if (d < bestDistance)
            {
                bestDistance = d;
                best = screw;
            }
        }
        return best;
    }

    /// <summary>
    /// Wrist turn measured on the tool's own grip, taken as the rotation of the grip ABOUT the
    /// screw's thread axis. The screw is deliberately not turned by it - only the height comes out
    /// of the angle.
    ///
    /// This used to project two grip vectors onto the plane perpendicular to the axis and measure
    /// the angle between the projections. When the grip happens to line up with the axis that
    /// projection keeps only a fraction of the real turn, and how much it keeps depends on how the
    /// screw lies - which is why the B-side outer screw needed several extra turns while the other
    /// three came out on half a turn. Decomposing the grip's own rotation keeps the same fraction of
    /// the wrist turn for every screw, so all four now behave alike.
    /// </summary>
    void AccumulateTwist()
    {
        if (rack == null || rack.socket == null) return;

        if (!hasReference)
        {
            previousSocketRotation = rack.socket.rotation;
            hasReference = true;
            CaptureSeat();
            return;
        }

        Quaternion currentRotation = rack.socket.rotation;
        Quaternion deltaRotation = Quaternion.Inverse(previousSocketRotation) * currentRotation;
        previousSocketRotation = currentRotation;

        float delta = TwistAbout(deltaRotation, threadAxis);

        if (Mathf.Abs(delta) < twistDeadzoneDegrees) return;   // hand noise
        if (Mathf.Abs(delta) > twistJumpDegrees) return;       // tool re-seated / hand re-acquired

        // Signed: twisting back lowers the screw again instead of accumulating on one side.
        twist += delta;

        // Rebuilt from the seat pose every frame instead of integrated in place: the screws are
        // non-uniformly scaled, so per-frame float error compounds into a tilt and a sideways drift.
        transform.rotation = seatWorldRotation;
        transform.position = seatWorldPosition + Vector3.up * Rise;

        if (logDiagnostics)
        {
            int step = Mathf.FloorToInt(Mathf.Abs(twist) / 30f);
            if (step != lastLoggedStep)
            {
                lastLoggedStep = step;
                Log($"twist={Mathf.Abs(twist):F0} deg rise={Rise:F3} m progress={Progress:F2}");
            }
        }
    }

    /// <summary>Signed rotation of <paramref name="rotation"/> about <paramref name="axis"/>, in degrees.</summary>
    static float TwistAbout(Quaternion rotation, Vector3 axis)
    {
        Vector3 vector = new Vector3(rotation.x, rotation.y, rotation.z);
        float along = Vector3.Dot(vector, axis);     // sin of the half angle carried by the axis
        return 2f * Mathf.Atan2(along, rotation.w) * Mathf.Rad2Deg;
    }

    void Hint(string message)
    {
        if (Time.unscaledTime < nextHintAt) return;
        nextHintAt = Time.unscaledTime + hintSeconds;
        EngineCourse.ShowHint(CentreWorld, message);
    }

    /// <summary>Puts the screw back in its hole: called when the step is left or restarted.</summary>
    public void ResetBolt()
    {
        if (homeParent != null)
        {
            // Local pose, not world: the engine copy is re-posed and rescaled between entries, and
            // a world pose cached in the previous entry parks the screw somewhere in mid-air.
            transform.SetParent(homeParent, false);
            transform.localPosition = homeLocalPosition;
            transform.localRotation = homeLocalRotation;
        }

        if (board == null && boardSlot != null)
            board = boardSlot.GetComponentInParent<PartsBoard>();
        if (board != null) board.ReleaseAutomatic(transform);

        SetOwnColliders(true);

        state = State.InSeat;
        twist = 0f;
        lastLoggedStep = -10;
        hasReference = false;
        engaged = false;
        wasTriggerDown = false;
        hasSeat = false;
        Log("reset");
    }

    void Log(string message)
    {
        if (!logDiagnostics) return;
        Debug.Log($"[ScrewBolt] {screwId}: {message}");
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
}
