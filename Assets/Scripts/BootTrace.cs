using System.IO;
using UnityEngine;

/// <summary>
/// Writes boot milestones to a file next to the app's data, because the headset's logcat is far too
/// chatty to keep anything useful ("logMask" drops most tags) and the player prints nothing from
/// Unity itself. Pull it with:
///
///   adb shell run-as &lt;package&gt; cat files/boot.log      (or)
///   adb pull /sdcard/Android/data/&lt;package&gt;/files/boot.log
///
/// Only used while the test2.1 lesson is being brought up; harmless to leave in.
/// </summary>
public static class BootTrace
{
    static readonly object Gate = new object();
    static string path;

    public static void Write(string message)
    {
        try
        {
            if (string.IsNullOrEmpty(path))
                path = Path.Combine(Application.persistentDataPath, "boot.log");
            lock (Gate)
                File.AppendAllText(path, $"{Time.realtimeSinceStartup,7:F2}s  {message}\n");
        }
        catch
        {
            // Tracing must never be the reason something fails.
        }
    }
}
