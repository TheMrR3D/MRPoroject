using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// The seven hand tools from the toolbox package (Mesh_0.001 .. Mesh_0.007), carried by the right
/// controller. Exactly one tool is visible at a time, and it is the one <see cref="AircraftToolMenu"/>
/// last picked.
///
/// The tools come straight out of the Blender toolbox, where they sit in their own drawer with
/// whatever offset and orientation the box gave them - 19 to 35 cm long, pivot nowhere near the
/// handle. So each tool is measured in the grip's own axes and then moved by one rigid transform:
/// scale unchanged, longest side aimed along the controller's forward axis, bounding-box centre
/// pushed just ahead of the grip point. Doing it as a wrapper means the FBX pose inside is never
/// touched and the whole fit can be re-run from the Inspector (<see cref="FitAll"/>) without a
/// rebuild.
/// </summary>
[DisallowMultipleComponent]
public class ToolRack : MonoBehaviour
{
    [Serializable]
    public class Tool
    {
        public string label = "工具";
        [Tooltip("Wrapper under the grip that holds this tool's mesh. Shown/hidden by Equip().")]
        public Transform root;
    }

    [Header("Tools")]
    public Tool[] tools;

    [Header("Grip")]
    [Tooltip("Hand transform the tools hang from. Defaults to this transform.")]
    public Transform socket;

    [Tooltip("Controller model switched off while a tool is in the hand. With a tool in the fist " +
             "the controller sticking out of it reads as a bug, so the model steps aside until the " +
             "hand is emptied again.")]
    public GameObject controllerModel;

    [Tooltip("Uniform scale on top of the model size. The Blender tools are already 19-35 cm, so " +
             "1 is life size; raise it if a tool reads too small in the headset.")]
    public float uniformScale = 1f;

    [Tooltip("Aim each tool's longest side along the controller's forward axis, which is what a " +
             "held screwdriver or wrench looks like. Turn it off to keep the pose the FBX gave it.")]
    public bool alignLongestAxis = true;

    [Tooltip("Extra rotation on top of that alignment, in degrees. This is the knob to turn when a " +
             "tool ends up edge-on or upside down in the hand.")]
    public Vector3 gripEuler;

    [Tooltip("Turn every tool end for end, so the end that faces away from the hand is the one the " +
             "model points along its own +Z. On by default: the toolbox models carry their working " +
             "end backwards, which is why the first pass handed everyone every tool by its blade.")]
    public bool flipAlongLength = true;

    [Tooltip("How far ahead of the grip point the tool's bounding-box centre sits, in metres. " +
             "Only used when autoGripPush is off.")]
    public float gripPushMeters = 0.10f;

    [Tooltip("Push each tool forward by half its own length, so the fist ends up around the back " +
             "end of the handle instead of around the middle of the tool. This is what makes a " +
             "19 cm screwdriver and a 35 cm wrench both look held.")]
    public bool autoGripPush = true;

    [Tooltip("How much of the tool's back end stays behind the grip point when autoGripPush is on.")]
    public float handleInsetMeters = 0.05f;

    [Tooltip("Tool shown on startup. -1 starts with an empty hand.")]
    public int startIndex = -1;

    [Header("Diagnostics")]
    public bool logFitting = true;

    public int EquippedIndex { get; private set; } = -1;
    public string EquippedLabel { get; private set; }

    int tipFrame = -1;
    Vector3 tipCache;
    bool tipValid;

    // Shared scratch list for the measurement pass. Static so the bounds helper can stay static.
    static readonly List<MeshRenderer> RendererBuffer = new List<MeshRenderer>();

    void Awake()
    {
        if (socket == null) socket = transform;
        if (EquippedIndex < 0) EquippedLabel = null;
    }

    void Start()
    {
        FitAll();
        Equip(startIndex);
    }

    /// <summary>
    /// Re-measures and re-poses every tool. Safe to call at any time: the pose is recomputed from
    /// the meshes, not accumulated, so running it twice gives the same result.
    /// </summary>
    [ContextMenu("Fit All Tools")]
    public void FitAll()
    {
        if (tools == null) return;
        foreach (var tool in tools) Fit(tool);
        if (Application.isPlaying) Equip(EquippedIndex);
    }

    void Fit(Tool tool)
    {
        if (tool == null || tool.root == null) return;

        Transform space = socket != null ? socket : transform;
        Transform wrapper = tool.root;

        // Measure from a clean pose: with the wrapper at identity its local axes ARE the grip's,
        // so the box measured below is the box that has to be aimed. Renderers of an inactive
        // object still report their mesh bounds, but they are switched on anyway to keep the
        // world-space matrices in sync with what the player will see.
        bool wasActive = wrapper.gameObject.activeSelf;
        wrapper.gameObject.SetActive(true);
        wrapper.localPosition = Vector3.zero;
        wrapper.localRotation = Quaternion.identity;
        wrapper.localScale = Vector3.one * Mathf.Max(uniformScale, 1e-4f);

        bool ok = TryLocalBounds(space, wrapper, out Bounds box);
        wrapper.gameObject.SetActive(false);        // Equip() turns the chosen one back on

        if (!ok)
        {
            Debug.LogWarning($"[ToolRack] {wrapper.name}: no mesh renderer with bounds - " +
                             "left where the model put it.");
            if (wasActive) wrapper.gameObject.SetActive(true);
            return;
        }

        int axis = LongestAxis(box.size);

        Quaternion q = Quaternion.Euler(gripEuler);
        if (alignLongestAxis) q = q * Quaternion.FromToRotation(AxisVector(axis), Vector3.forward);

        // End for end, about the grip's up axis: the tool keeps lying along the hand's forward axis,
        // only the end that points away from the fist changes. The box centre is put in place after
        // this, so the geometry lands in the same slice of space either way.
        if (flipAlongLength) q = Quaternion.AngleAxis(180f, Vector3.up) * q;

        // The rigid transform that maps the box centre onto the grip point pushed forward:
        // every point c of the grip space ends up at q * c + p, so p follows from the target.
        float push = gripPushMeters;
        if (autoGripPush)
        {
            // Half the length puts the middle of the tool in front of the fist; the inset leaves
            // the butt end of the handle inside it.
            float longest = Mathf.Max(box.size.x, Mathf.Max(box.size.y, box.size.z));
            push = longest * 0.5f - handleInsetMeters;
        }

        Vector3 target = Vector3.forward * push;
        wrapper.localRotation = q;
        wrapper.localPosition = target - q * box.center;

        if (logFitting)
        {
            Debug.Log($"[ToolRack] {tool.label} ({wrapper.name}): box " +
                      $"{box.size.x:F3} x {box.size.y:F3} x {box.size.z:F3} m in grip axes, " +
                      $"longest axis {AxisName(axis)}, centre -> {target.ToString("F3")}");
        }
    }

    /// <summary>
    /// Bounding box of everything under <paramref name="root"/>, expressed in
    /// <paramref name="space"/>'s local axes. Each mesh contributes the eight corners of its own
    /// local bounds, so a tool that the FBX stored rotated still measures as itself instead of as
    /// its world-aligned shadow.
    /// </summary>
    static bool TryLocalBounds(Transform space, Transform root, out Bounds box)
    {
        box = default;
        if (space == null || root == null) return false;

        RendererBuffer.Clear();
        root.GetComponentsInChildren(true, RendererBuffer);

        bool any = false;
        for (int i = 0; i < RendererBuffer.Count; i++)
        {
            var r = RendererBuffer[i];
            if (r == null) continue;

            Bounds local = r.localBounds;
            Matrix4x4 m = space.worldToLocalMatrix * r.localToWorldMatrix;

            for (int c = 0; c < 8; c++)
            {
                Vector3 corner = m.MultiplyPoint3x4(Corner(local, c));
                if (!any) { box = new Bounds(corner, Vector3.zero); any = true; }
                else box.Encapsulate(corner);
            }
        }
        return any;
    }

    static Vector3 Corner(Bounds b, int index)
    {
        Vector3 c = b.center;
        Vector3 e = b.extents;
        return new Vector3(
            c.x + ((index & 1) != 0 ? e.x : -e.x),
            c.y + ((index & 2) != 0 ? e.y : -e.y),
            c.z + ((index & 4) != 0 ? e.z : -e.z));
    }

    static int LongestAxis(Vector3 size)
    {
        if (size.x >= size.y && size.x >= size.z) return 0;
        if (size.y >= size.z) return 1;
        return 2;
    }

    static Vector3 AxisVector(int axis)
    {
        if (axis == 0) return Vector3.right;
        if (axis == 1) return Vector3.up;
        return Vector3.forward;
    }

    static string AxisName(int axis) => axis == 0 ? "X" : axis == 1 ? "Y" : "Z";

    /// <summary>Shows one tool and hides the rest. <paramref name="index"/> below zero empties the hand.</summary>
    public void Equip(int index)
    {
        // Controller model first, and before any early return: it has to come back even on a rack
        // with nothing mounted. Held tool -> model off, empty hand -> model on.
        if (controllerModel != null)
        {
            bool showController = index < 0;
            if (controllerModel.activeSelf != showController)
                controllerModel.SetActive(showController);
        }

        if (tools == null || tools.Length == 0) return;
        if (index < 0 || index >= tools.Length || tools[index] == null) index = -1;

        for (int i = 0; i < tools.Length; i++)
        {
            var root = tools[i] != null ? tools[i].root : null;
            if (root == null) continue;
            bool want = i == index;
            if (root.gameObject.activeSelf != want) root.gameObject.SetActive(want);
        }

        EquippedIndex = index;
        EquippedLabel = index >= 0 ? tools[index].label : null;

        Debug.Log(index < 0
            ? "[ToolRack] hand empty"
            : $"[ToolRack] now holding '{tools[index].label}' " +
              $"({(tools[index].root != null ? tools[index].root.name : "?")})");
    }

    /// <summary>Puts the held tool back into the box.</summary>
    public void Clear() => Equip(-1);

    /// <summary>
    /// World position of the working end of the tool in the hand: the point of the equipped model
    /// that sits furthest along the grip's forward axis. Cached per frame, because every fastener in
    /// the scene asks for it on the same frame and the measurement walks the meshes.
    /// </summary>
    public bool TryGetWorkingTip(out Vector3 tip)
    {
        if (tipFrame == Time.frameCount)
        {
            tip = tipCache;
            return tipValid;
        }

        tipFrame = Time.frameCount;
        tipValid = false;
        tipCache = Vector3.zero;
        tip = tipCache;

        if (tools == null || EquippedIndex < 0 || EquippedIndex >= tools.Length) return false;
        var tool = tools[EquippedIndex];
        if (tool == null || tool.root == null) return false;

        Transform space = socket != null ? socket : transform;
        Vector3 origin = space.position;
        Vector3 forward = space.forward;

        bool any = false;
        float best = float.MinValue;
        foreach (var r in tool.root.GetComponentsInChildren<Renderer>(true))
        {
            if (r == null) continue;
            Bounds b = r.bounds;
            for (int c = 0; c < 8; c++)
            {
                Vector3 corner = b.center + new Vector3(
                    ((c & 1) != 0 ? b.extents.x : -b.extents.x),
                    ((c & 2) != 0 ? b.extents.y : -b.extents.y),
                    ((c & 4) != 0 ? b.extents.z : -b.extents.z));
                float p = Vector3.Dot(corner - origin, forward);
                if (!any || p > best) { best = p; any = true; }
            }
        }

        if (!any) return false;

        tipCache = origin + forward * best;
        tip = tipCache;
        tipValid = true;
        return true;
    }
}
