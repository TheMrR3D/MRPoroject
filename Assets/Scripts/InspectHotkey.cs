using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR;

/// <summary>
/// Cycle the close-up views from the controller.
///
/// Grabbing was the wrong trigger for the two parts the user has to take apart: Mesh_0.011 is
/// 7.7 x 8.7 x 8.4 mm and Mesh_0.013 is 15.4 x 6.8 x 2.7 mm in the source, which is ~35 screen
/// pixels once the airframe is normalised to 2.4 m. At that size they cannot be found after the
/// skin comes off, so they cannot be grabbed either - the inspect view has to be reachable without
/// first aiming at the part.
///
/// Right-hand B (secondary button): engine -> Mesh_0.011 -> Mesh_0.013 -> off.
/// </summary>
[DisallowMultipleComponent]
public class InspectHotkey : MonoBehaviour
{
    [Tooltip("Close-up views to cycle through, in order.")]
    public EngineInspect[] targets;

    [Tooltip("Which controller's B button drives the cycle.")]
    public XRNode hand = XRNode.RightHand;

    readonly List<InputDevice> devices = new List<InputDevice>();
    bool wasPressed;
    int index = -1;

    void Update()
    {
        if (targets == null || targets.Length == 0) return;

        bool pressed = false;
        InputDevices.GetDevicesAtXRNode(hand, devices);
        for (int i = 0; i < devices.Count; i++)
        {
            if (devices[i].TryGetFeatureValue(CommonUsages.secondaryButton, out bool v) && v)
            {
                pressed = true;
                break;
            }
        }

        if (pressed && !wasPressed) Cycle();
        wasPressed = pressed;

        // A part can also be grabbed out of the scene while a close-up is up; don't leave a stale
        // copy floating in front of the user in that case.
        if (index >= 0 && index < targets.Length)
        {
            var t = targets[index];
            if (t != null && !t.enabled) Close();
        }
    }

    void Cycle()
    {
        int next = index + 1;
        Close();
        if (next >= targets.Length) return;

        var target = targets[next];
        if (target == null) return;

        index = next;
        target.Enter(Camera.main);
        Debug.Log($"[InspectHotkey] close-up {index + 1}/{targets.Length}: {target.name}");
    }

    void Close()
    {
        if (index >= 0 && index < targets.Length && targets[index] != null)
            targets[index].Exit();
        index = -1;
    }
}
