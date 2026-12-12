using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR;

/// <summary>
/// One per hand: turns the trigger into "hold this part and move it around".
///
/// demo6 style by default (<see cref="toggleGrab"/>): press the trigger once and whatever the aim
/// ray is on (or, if the ray misses, whatever part is right under the hand) is grabbed and glued to
/// the hand; press it again and the part is dropped exactly where it is and hangs there. Turning
/// the toggle off gives hold-to-drag instead, where the part follows the hand only while the trigger
/// stays down. Nothing else in the scene has to be an XR interactable for this to work, so the parts
/// no longer carry XRGrabInteractable at all; see <see cref="PartToggleDrag"/> for why.
///
/// Input is read straight from the XR device, the same way <see cref="AircraftMenu"/> reads it: the
/// XRI action assets on this rig are only set up for locomotion and UI, and wiring a third source of
/// trigger truth into them was one more thing that could silently stop responding on device. Both
/// hands run their own instance, so two triggers can be held at once, each with its own part.
///
/// Picking is two-stage, which is what makes a 9 mm rivet-sized panel aim-able:
///   1. a ray from the controller, first hit that belongs to a part wins;
///   2. if the ray hits nothing, a small sphere around the hand - poke a part to grab it.
/// Colliders that belong to the settings panel are ignored, so pressing the trigger on a button can
/// never grab a panel that happens to sit behind it.
/// </summary>
[DisallowMultipleComponent]
public class ToggleGrabController : MonoBehaviour
{
    [Header("Aim")]
    [Tooltip("Controller transform the aim ray starts from. Defaults to this transform.")]
    public Transform rayOrigin;
    [Tooltip("Which tracked device is this hand.")]
    public XRNode hand = XRNode.RightHand;
    public float rayLengthMeters = 4f;
    [Tooltip("Pick-up radius around the hand, used when the ray hits nothing at all. Small on " +
             "purpose: it is the 'poke the part' fallback, not a magnet.")]
    public float snapRadiusMeters = 0.12f;
    [Tooltip("Layers the pick ray and the hand sphere may see.")]
    public LayerMask pickMask = ~0;

    [Header("Style")]
    [Tooltip("demo6 style: press the trigger once to pick a part up, press it again to let go. Off is " +
             "hold-to-drag, where the part follows the hand only while the trigger stays down.")]
    public bool toggleGrab = true;

    [Header("Feedback")]
    [Tooltip("Optional aim ray, shown while a part is hovered or held.")]
    public LineRenderer pointer;
    [Tooltip("Light up the outline of the part under the ray before the trigger is pulled.")]
    public bool highlightHovered = true;

    [Header("Diagnostics")]
    public bool logDiagnostics = true;

    readonly List<InputDevice> devices = new List<InputDevice>();
    readonly RaycastHit[] hitBuffer = new RaycastHit[24];
    readonly Collider[] overlapBuffer = new Collider[24];

    PartToggleDrag hovered;
    PartToggleDrag held;
    bool wasPressed;
    bool warnedNoDevice;
    Vector3 pointerEnd;
    bool pointerHasEnd;

    public PartToggleDrag Held => held;
    public PartToggleDrag Hovered => hovered;

    void Awake()
    {
        if (rayOrigin == null) rayOrigin = transform;
        if (pointer != null) pointer.enabled = false;
    }

    void Update()
    {
        bool pressed = ReadTrigger();

        if (pressed && !wasPressed)
        {
            // Toggle: the same press that picked the part up puts it back down. Hold: only the
            // press matters here, the release is handled below.
            if (toggleGrab && held != null) Release();
            else Press();
        }
        else if (!toggleGrab && !pressed && wasPressed)
        {
            Release();
        }

        // While a part is in this hand the highlight belongs to that part, not to whatever the ray
        // happens to cross on the way there.
        SetHovered(held != null || pressed ? null : FindUnderRay());
        wasPressed = pressed;

        // A mode switch can take a held part out of play; PartToggleDrag ends the drag itself, so
        // all that is left here is dropping the stale reference.
        if (held != null && !held.IsDragging) held = null;

        UpdatePointer();
    }

    void Press()
    {
        var target = hovered;
        if (target != null && target.BeginDrag(rayOrigin))
        {
            held = target;
            SetHovered(null);
            Log($"grab '{target.name}' from ray");
            return;
        }

        var near = FindUnderHand();
        if (near != null && near.BeginDrag(rayOrigin))
        {
            held = near;
            SetHovered(null);
            Log($"grab '{near.name}' from hand proximity");
            return;
        }

        Log("trigger pressed - nothing within reach");
    }

    void Release()
    {
        if (held == null) return;
        Log($"release '{held.name}'");
        held.EndDrag();
        held = null;
    }

    void SetHovered(PartToggleDrag part)
    {
        if (ReferenceEquals(hovered, part)) return;

        if (hovered != null && hovered.IsInteractable) hovered.SetHovered(false);
        hovered = part;
        if (hovered != null && highlightHovered) hovered.SetHovered(true);
    }

    /// <summary>
    /// Part under the aim ray. All hits are collected instead of taking Physics.Raycast's single
    /// result, because not every collider on the way is a part: the settings panel floats right
    /// where the airframe is, and a dense in-place copy may sit on top of the decimated one. The
    /// panel wins when it is the closest thing - pressing the trigger on a button must not also
    /// grab the panel that happens to be behind it.
    /// </summary>
    PartToggleDrag FindUnderRay()
    {
        if (rayOrigin == null) return null;

        pointerEnd = rayOrigin.position + rayOrigin.forward * rayLengthMeters;
        pointerHasEnd = false;

        int count = Physics.RaycastNonAlloc(rayOrigin.position, rayOrigin.forward, hitBuffer,
                                            rayLengthMeters, pickMask, QueryTriggerInteraction.Ignore);

        PartToggleDrag best = null;
        float bestDistance = float.MaxValue;
        float menuDistance = float.MaxValue;

        for (int i = 0; i < count; i++)
        {
            var hit = hitBuffer[i];
            var col = hit.collider;
            if (col == null) continue;

            if (col.GetComponentInParent<AircraftMenu>() != null)
            {
                if (hit.distance < menuDistance) menuDistance = hit.distance;
                continue;
            }

            var part = col.GetComponentInParent<PartToggleDrag>();
            if (part == null || !part.IsInteractable) continue;
            if (hit.distance >= bestDistance) continue;

            best = part;
            bestDistance = hit.distance;
            pointerEnd = hit.point;
            pointerHasEnd = true;
        }

        // The panel is solid: it blocks whatever is behind it.
        if (best != null && menuDistance < bestDistance) return null;

        return best;
    }

    /// <summary>Nearest part whose collider is within the hand's pick sphere. Raycast misses happen
    /// constantly on a 2 cm panel seen edge-on, and reaching out to touch the part is the gesture
    /// the user makes anyway.</summary>
    PartToggleDrag FindUnderHand()
    {
        if (rayOrigin == null) return null;

        int count = Physics.OverlapSphereNonAlloc(rayOrigin.position, snapRadiusMeters, overlapBuffer,
                                                  pickMask, QueryTriggerInteraction.Ignore);

        PartToggleDrag best = null;
        float bestDistance = float.MaxValue;

        for (int i = 0; i < count; i++)
        {
            var col = overlapBuffer[i];
            if (col == null) continue;
            if (col.GetComponentInParent<AircraftMenu>() != null) continue;

            var part = col.GetComponentInParent<PartToggleDrag>();
            if (part == null || !part.IsInteractable) continue;

            float d = (col.ClosestPoint(rayOrigin.position) - rayOrigin.position).sqrMagnitude;
            if (d >= bestDistance) continue;

            best = part;
            bestDistance = d;
        }
        return best;
    }

    void UpdatePointer()
    {
        if (pointer == null) return;

        // Only while aiming: once the part is in the hand the ray has nothing left to say.
        bool show = hovered != null && held == null;
        if (pointer.enabled != show) pointer.enabled = show;
        if (!show) return;

        pointer.positionCount = 2;
        pointer.SetPosition(0, rayOrigin.position);
        pointer.SetPosition(1, pointerHasEnd ? pointerEnd
                                             : rayOrigin.position + rayOrigin.forward * rayLengthMeters);
    }

    bool ReadTrigger()
    {
        devices.Clear();
        InputDevices.GetDevicesAtXRNode(hand, devices);

        for (int i = 0; i < devices.Count; i++)
        {
            var d = devices[i];
            if (d.TryGetFeatureValue(CommonUsages.triggerButton, out bool button) && button) return true;
            if (d.TryGetFeatureValue(CommonUsages.trigger, out float value) && value > 0.6f) return true;
        }

        if (devices.Count == 0 && !warnedNoDevice)
        {
            warnedNoDevice = true;
            Debug.LogWarning($"[ToggleGrabController] {name}: no XR device for {hand} yet - " +
                             "trigger reads 0 until the headset is tracking.");
        }
        return false;
    }

    void Log(string message)
    {
        if (!logDiagnostics) return;
        Debug.Log("[ToggleGrabController] " + message);
        try
        {
            System.IO.File.AppendAllText(DiagPath, $"{Time.realtimeSinceStartup,8:F2}  {hand}: {message}\n");
        }
        catch { /* diagnostics must never break the demo */ }
    }

    static string DiagPath
    {
        get
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            return "/data/user/0/" + Application.identifier + "/files/drag.log";
#else
            return System.IO.Path.Combine(Application.persistentDataPath, "drag.log");
#endif
        }
    }
}
