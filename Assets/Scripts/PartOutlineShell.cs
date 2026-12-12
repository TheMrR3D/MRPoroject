using UnityEngine;

/// <summary>
/// Holds the silhouette shell that the lesson lights up on the part it is asking for.
///
/// The shell itself is built by the scene setup with the project's own <c>EngineDemo/PartOutline</c>
/// shader; this component only flips it on and off and keeps its object-space width matching a fixed
/// world thickness, the same way <see cref="PartInteraction"/> does for the hover highlight. Kept
/// separate from PartInteraction because screws are turned, not grabbed, and so carry no
/// PartInteraction at all.
/// </summary>
public class PartOutlineShell : MonoBehaviour
{
    [Tooltip("Shell built next to this part by the scene setup. Enabled while the lesson asks for it.")]
    public GameObject shell;

    [Tooltip("Outline thickness in world metres.")]
    public float worldWidth = 0.006f;

    Renderer[] renderers;
    MaterialPropertyBlock block;
    bool lit;

    public bool IsLit => lit;

    public void Set(bool on)
    {
        if (shell == null || lit == on) return;
        if (on) ApplyWidth();
        shell.SetActive(on);
        lit = on;
    }

    void ApplyWidth()
    {
        if (renderers == null)
        {
            renderers = shell.GetComponentsInChildren<Renderer>(true);
            block = new MaterialPropertyBlock();
        }

        for (int i = 0; i < renderers.Length; i++)
        {
            var r = renderers[i];
            if (r == null) continue;

            // The shader pushes vertices out in object space, so the world thickness has to be
            // divided by the part's own scale - these model nodes are not all scaled the same.
            float scale = Mathf.Abs(r.transform.lossyScale.x);
            if (scale < 1e-5f) scale = 1f;

            r.GetPropertyBlock(block);
            block.SetFloat("_OutlineWidth", worldWidth / scale);
            r.SetPropertyBlock(block);
        }
    }
}
