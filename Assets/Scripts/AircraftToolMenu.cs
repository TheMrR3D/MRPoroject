using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.XR;

/// <summary>
/// The tool drawer that hangs to the right of the settings panel: one header button that opens and
/// closes it, and the seven toolbox tools listed underneath. Picking a row hands that tool to
/// <see cref="ToolRack"/>, so the right controller ends up holding it.
///
/// Same input design as <see cref="AircraftMenu"/> on purpose - the controller pose is the ray, the
/// trigger is the click, and every row is a plain <see cref="Collider"/> instead of a UGUI raycast
/// target. That keeps the panel working without an EventSystem or XRUIInputModule, and because this
/// object lives under the settings panel, <see cref="ToggleGrabController"/> already treats its
/// colliders as "panel, do not grab what is behind it".
/// </summary>
[DisallowMultipleComponent]
public class AircraftToolMenu : MonoBehaviour
{
    [Serializable]
    public class Row
    {
        [Tooltip("Index into the ToolRack's tool list.")]
        public int toolIndex;
        public Collider hitBox;
        public Image background;
        public Text label;

        [NonSerialized] public Color idleColor;
        [NonSerialized] public Color hoverColor;
    }

    [Header("Wiring")]
    [Tooltip("Right controller transform - its pose is the aim ray.")]
    public Transform rayOrigin;
    [Tooltip("XR Origin. Only used if rayOrigin is missing.")]
    public Transform trackingOrigin;
    public XRNode hand = XRNode.RightHand;
    [Tooltip("The rack the chosen tool is handed to.")]
    public ToolRack rack;

    [Header("Aim")]
    public float rayLengthMeters = 4f;
    [Tooltip("Optional visual aim ray, only shown while something on this panel is hovered.")]
    public LineRenderer pointer;

    [Header("Panel")]
    public Collider toggleHitBox;
    public Image toggleBackground;
    public Text toggleLabel;
    [Tooltip("Parent of the seven rows. Switched off while the drawer is closed.")]
    public GameObject listRoot;
    public Row[] rows;
    [Tooltip("Open the drawer as soon as the scene starts.")]
    public bool startOpen;

    [Header("Drop Tool")]
    [Tooltip("Button beside the header: empties the hand without opening the drawer.")]
    public Collider dropHitBox;
    public Image dropBackground;
    public Text dropLabel;

    [Header("Labels")]
    public string title = "工具";
    public string openHint = "收起";
    public string closedHint = "展开";
    public string dropText = "放下工具";

    readonly List<InputDevice> devices = new List<InputDevice>();

    bool open;
    bool wasPressed;
    Row hoveredRow;
    bool hoveredToggle;
    bool hoveredDrop;
    bool hoverHasPoint;
    Vector3 hoverPoint;
    int shownEquipped = int.MinValue;

    Color toggleIdleColor = new Color(0.24f, 0.42f, 0.58f, 0.98f);
    Color toggleHoverColor = Color.white;
    Color dropIdleColor = new Color(0.52f, 0.30f, 0.16f, 0.98f);
    Color dropHoverColor = Color.white;

    // The settings panel keeps its canvas switched off until it has been placed in front of the
    // user. The rows are still there and their colliders still work, so the drawer has to stay
    // quiet for that first moment - otherwise a trigger pull at the rig origin could pick a tool
    // off a panel nobody can see yet.
    Canvas canvas;

    public bool IsOpen => open;

    void Awake()
    {
        canvas = GetComponentInParent<Canvas>();

        if (rows != null)
        {
            foreach (var row in rows)
            {
                if (row == null || row.background == null) continue;
                row.idleColor = row.background.color;
                row.hoverColor = Color.Lerp(row.idleColor, Color.white, 0.35f);
                row.hoverColor.a = row.idleColor.a;
            }
        }

        if (toggleBackground != null)
        {
            toggleIdleColor = toggleBackground.color;
            toggleHoverColor = Color.Lerp(toggleIdleColor, Color.white, 0.35f);
            toggleHoverColor.a = toggleIdleColor.a;
        }

        if (dropBackground != null)
        {
            dropIdleColor = dropBackground.color;
            dropHoverColor = Color.Lerp(dropIdleColor, Color.white, 0.35f);
            dropHoverColor.a = dropIdleColor.a;
        }

        open = startOpen;
        if (listRoot != null) listRoot.SetActive(open);
        RefreshLabel();

        if (pointer != null) pointer.enabled = false;

        // Logged because "the drawer is there but not where you looked" is the whole failure mode
        // of a panel that hangs off another panel: this line says where it ended up.
        Debug.Log($"[ToolPanel] drawer at {transform.position.ToString("F3")} " +
                  $"(local {transform.localPosition.ToString("F3")} inside the settings panel), " +
                  $"open={open}, rows={(rows != null ? rows.Length : 0)}, " +
                  $"rack={(rack != null ? "wired" : "MISSING")}");
    }

    void Update()
    {
        // Hidden with the settings panel (it is placed a moment after launch): no hover, no clicks.
        if (canvas != null && !canvas.enabled)
        {
            hoveredRow = null;
            hoveredToggle = false;
            hoveredDrop = false;
            hoverHasPoint = false;
            if (pointer != null && pointer.enabled) pointer.enabled = false;
            wasPressed = ReadTrigger();
            return;
        }

        hoveredRow = null;
        hoveredToggle = false;
        hoveredDrop = false;
        hoverHasPoint = false;

        var ray = new Ray(Vector3.zero, Vector3.forward);
        bool hasRay = TryGetRayPose(out Vector3 rayPosition, out Vector3 rayForward);
        if (hasRay) ray = new Ray(rayPosition, rayForward);

        if (hasRay) FindHover(ray);

        bool pressed = ReadTrigger();
        if (pressed && !wasPressed)
        {
            if (hoveredToggle) ToggleDrawer();
            else if (hoveredDrop) DropTool();
            else if (hoveredRow != null) SelectTool(hoveredRow.toolIndex);
        }
        wasPressed = pressed;

        // The rack can also be changed from the Inspector or by its own startup pick, so the header
        // label follows it instead of only being written when a row is pressed.
        int equipped = rack != null ? rack.EquippedIndex : -1;
        if (equipped != shownEquipped)
        {
            shownEquipped = equipped;
            RefreshLabel();
        }

        ApplyHighlight();
        UpdatePointer(hasRay, rayPosition);
    }

    /// <summary>Closest thing on this panel under the ray. The header wins ties because it is drawn on top.</summary>
    void FindHover(Ray ray)
    {
        float best = float.MaxValue;

        if (toggleHitBox != null && toggleHitBox.Raycast(ray, out RaycastHit toggleHit, rayLengthMeters))
        {
            hoveredToggle = true;
            best = toggleHit.distance;
            hoverPoint = toggleHit.point;
            hoverHasPoint = true;
        }

        if (dropHitBox != null && dropHitBox.Raycast(ray, out RaycastHit dropHit, rayLengthMeters)
            && dropHit.distance < best)
        {
            hoveredToggle = false;
            hoveredDrop = true;
            best = dropHit.distance;
            hoverPoint = dropHit.point;
            hoverHasPoint = true;
        }

        // A closed drawer has no rows to hit: only the header is live, which is also why the list
        // object is switched off instead of moved away.
        if (!open || rows == null) return;

        foreach (var row in rows)
        {
            if (row == null || row.hitBox == null) continue;
            if (!row.hitBox.Raycast(ray, out RaycastHit hit, rayLengthMeters)) continue;
            if (hit.distance >= best) continue;

            best = hit.distance;
            hoveredRow = row;
            hoveredToggle = false;
            hoverPoint = hit.point;
            hoverHasPoint = true;
        }
    }

    void ToggleDrawer()
    {
        open = !open;
        if (listRoot != null) listRoot.SetActive(open);
        RefreshLabel();
        Debug.Log($"[ToolPanel] drawer {(open ? "opened" : "closed")}");
    }

    void SelectTool(int toolIndex)
    {
        if (rack == null)
        {
            Debug.LogWarning("[ToolPanel] no ToolRack wired - the tool cannot be handed over.");
            return;
        }

        // Pressing the tool that is already in the hand puts it away again, which is the only way
        // to get an empty hand back without a dedicated button.
        bool same = rack.EquippedIndex == toolIndex;
        rack.Equip(same ? -1 : toolIndex);

        open = false;
        if (listRoot != null) listRoot.SetActive(false);
        RefreshLabel();

        string held = rack.EquippedLabel;
        Debug.Log(same
            ? $"[ToolPanel] put tool {toolIndex + 1} back"
            : $"[ToolPanel] selected tool {toolIndex + 1} -> right hand holds '{held}'");
    }

    /// <summary>
    /// Empties the hand without opening the drawer. Picking the held tool again from the list still
    /// does the same thing; this is the one-click version, because the lesson now asks for an empty
    /// hand before anything may be carried.
    /// </summary>
    void DropTool()
    {
        if (rack == null)
        {
            Debug.LogWarning("[ToolPanel] no ToolRack wired - there is nothing to put down.");
            return;
        }

        bool had = rack.EquippedIndex >= 0;
        rack.Clear();
        RefreshLabel();
        Debug.Log(had
            ? "[ToolPanel] drop button: hand emptied"
            : "[ToolPanel] drop button: the hand was already empty");
    }

    void RefreshLabel()
    {
        if (toggleLabel == null) return;

        string held = rack != null && !string.IsNullOrEmpty(rack.EquippedLabel)
            ? "：" + rack.EquippedLabel
            : string.Empty;
        toggleLabel.text = $"{title}{held} ({(open ? openHint : closedHint)})";
    }

    void ApplyHighlight()
    {
        if (rows != null)
        {
            foreach (var row in rows)
            {
                if (row == null || row.background == null) continue;
                row.background.color = ReferenceEquals(row, hoveredRow) ? row.hoverColor : row.idleColor;
            }
        }

        if (toggleBackground != null)
            toggleBackground.color = hoveredToggle ? toggleHoverColor : toggleIdleColor;

        if (dropBackground != null)
            dropBackground.color = hoveredDrop ? dropHoverColor : dropIdleColor;
    }

    void UpdatePointer(bool hasRay, Vector3 rayPosition)
    {
        if (pointer == null) return;

        bool show = hasRay && hoverHasPoint && (hoveredToggle || hoveredDrop || hoveredRow != null);
        if (pointer.enabled != show) pointer.enabled = show;
        if (!show) return;

        pointer.positionCount = 2;
        pointer.SetPosition(0, rayPosition);
        pointer.SetPosition(1, hoverPoint);
    }

    /// <summary>Same two-source lookup as the settings panel: wired hand transform first, device pose as a fallback.</summary>
    bool TryGetRayPose(out Vector3 position, out Vector3 forward)
    {
        if (rayOrigin != null)
        {
            position = rayOrigin.position;
            forward = rayOrigin.forward;
            return true;
        }

        devices.Clear();
        InputDevices.GetDevicesAtXRNode(hand, devices);

        for (int i = 0; i < devices.Count; i++)
        {
            var d = devices[i];
            if (!d.TryGetFeatureValue(CommonUsages.devicePosition, out Vector3 p)) continue;
            if (!d.TryGetFeatureValue(CommonUsages.deviceRotation, out Quaternion q)) continue;

            if (trackingOrigin != null)
            {
                position = trackingOrigin.TransformPoint(p);
                forward = trackingOrigin.rotation * (q * Vector3.forward);
            }
            else
            {
                position = p;
                forward = q * Vector3.forward;
            }
            return true;
        }

        position = Vector3.zero;
        forward = Vector3.forward;
        return false;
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
        return false;
    }
}
