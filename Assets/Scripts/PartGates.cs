/// <summary>
/// Anything that can refuse a grab. <see cref="PartToggleDrag"/> asks every gate on the part before
/// it starts dragging, so a part held by pins and a part held by the course's own order can share one
/// refusal path and one log line.
/// </summary>
public interface IPartGate
{
    bool IsLocked { get; }
    void LogLocked(string who);
}

/// <summary>
/// Order lock: the course decides when a clamp or a module may come off. Separate from
/// <see cref="FastenerGroup"/> on purpose - that one is about pins, this one is about the lesson.
/// </summary>
public class CourseLock : UnityEngine.MonoBehaviour, IPartGate
{
    [UnityEngine.Tooltip("Set by the course every tick; do not hand-edit while playing.")]
    public bool locked = true;

    [UnityEngine.Tooltip("Said when the user tries to take this part too early.")]
    public string reason = "还没到这一步";

    [UnityEngine.Tooltip("Shown next to the part as well as logged.")]
    public bool showHint = true;

    public bool IsLocked => locked;

    public void LogLocked(string who)
    {
        if (!locked) return;
        UnityEngine.Debug.Log($"[CourseLock] {who}: {reason}");
        if (showHint) EngineCourse.ShowHint(transform.position, reason);
    }
}
