using UnityEngine;

/// <summary>
/// One pin of a panel's fastener set.
///
/// The pins on a panel are treated as a SINGLE object: <see cref="FastenerGroup"/> takes the whole
/// set off in one go, so nothing here decides anything - no per-pin threading, no per-pin turns.
/// This component only remembers where the pin sits, what it looked like, and whether its set has
/// been taken off, which is what the panel's lock and the tutorial read.
/// </summary>
[DisallowMultipleComponent]
public class FastenerBolt : MonoBehaviour
{
    public bool IsRemoved { get; private set; }

    Vector3 homeLocalPosition;
    Quaternion homeLocalRotation;
    Vector3 homeLocalScale;
    bool homeCaptured;

    MaterialPropertyBlock block;

    void Awake() => CaptureHome();

    void CaptureHome()
    {
        if (homeCaptured) return;
        homeLocalPosition = transform.localPosition;
        homeLocalRotation = transform.localRotation;
        homeLocalScale = transform.localScale;
        homeCaptured = true;
    }

    public void SetRemoved(bool on)
    {
        IsRemoved = on;
        if (!on) return;
        gameObject.SetActive(false);
    }

    /// <summary>Puts the pin back in its hole, ready for the next run through the take-apart.</summary>
    public void ResetBolt()
    {
        CaptureHome();
        transform.localPosition = homeLocalPosition;
        transform.localRotation = homeLocalRotation;
        transform.localScale = homeLocalScale;
        IsRemoved = false;
        SetTint(Color.white);
        gameObject.SetActive(true);
    }

    /// <summary>
    /// Colours every renderer under the pin. Property blocks instead of material edits, because the
    /// pins share one imported material and recolouring it would light up the whole aircraft.
    /// </summary>
    public void SetTint(Color tint)
    {
        var renderers = GetComponentsInChildren<Renderer>(true);
        if (renderers == null || renderers.Length == 0) return;

        if (block == null) block = new MaterialPropertyBlock();
        for (int i = 0; i < renderers.Length; i++)
        {
            var r = renderers[i];
            if (r == null) continue;
            r.GetPropertyBlock(block);
            // Both names on purpose: the project has URP Lit and leftover built-in materials.
            block.SetColor("_BaseColor", tint);
            block.SetColor("_Color", tint);
            r.SetPropertyBlock(block);
        }
    }
}
