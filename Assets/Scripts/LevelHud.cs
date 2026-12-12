using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Optional HUD for the level system. Shows "第 N 关 · 标题 / 步骤 i/N" and the 描述 line from the
/// config. Reuses an existing Text when one is wired (e.g. the tutorial strip), otherwise builds a
/// small world-space panel in front of the head at start-up.
/// </summary>
[DisallowMultipleComponent]
public class LevelHud : MonoBehaviour
{
    [Tooltip("Existing label to drive. Leave empty to build a panel automatically.")]
    public Text label;
    [Tooltip("Prefix written before the configured description.")]
    public string prefix = "";
    [Tooltip("Additional line shown when the level is finished.")]
    public string completeLine = "本关完成";
    [Tooltip("Show a 'flying: model NN%' line while a part travels to its final pose.")]
    public bool showFlightStatus = true;

    string shown = "";

    void OnEnable()
    {
        if (label == null) BuildPanel();
        LevelDirector.StateChanged += Refresh;
        Refresh(LevelDirector.Instance);
    }

    void OnDisable()
    {
        LevelDirector.StateChanged -= Refresh;
    }

    void Update()
    {
        // Cheap safety net for a director created after this component.
        if (LevelDirector.Instance != null) Refresh(LevelDirector.Instance);
    }

    void Refresh(LevelDirector director)
    {
        if (label == null) return;
        string text;
        if (director == null || director.LevelCount == 0)
            text = "关卡配置未加载（Resources/Config/levels.csv）";
        else
        {
            string head = "" + director.CurrentLevelTitle + "　" +
                          (director.LevelIndex + 1) + "/" + director.LevelCount +
                          "　步骤 " + Mathf.Min(director.StepIndex + 1, director.StepCount) + "/" + director.StepCount;
            string body = director.LevelComplete ? completeLine : director.CurrentDescription;
            text = head + "\n" + prefix + body;
            if (showFlightStatus && director.IsFlying)
                text += "\n飞行中：" + director.FlyingModel + " " +
                        Mathf.RoundToInt(director.FlightProgress * 100f) + "%";
        }
        if (text == shown) return;
        shown = text;
        label.text = text;
    }

    void BuildPanel()
    {
        var root = new GameObject("LevelHudPanel");
        root.transform.SetParent(transform, false);
        var canvas = root.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        canvas.worldCamera = Camera.main;

        var rect = root.GetComponent<RectTransform>();
        rect.sizeDelta = new Vector2(900f, 220f);
        root.transform.localScale = Vector3.one * 0.0005f;

        var cam = Camera.main;
        Vector3 forward = cam != null
            ? Vector3.ProjectOnPlane(cam.transform.forward, Vector3.up).normalized
            : Vector3.forward;
        Vector3 basePos = cam != null ? cam.transform.position : Vector3.zero;
        root.transform.position = basePos + forward * 1.2f + Vector3.down * 0.25f;
        root.transform.rotation = Quaternion.LookRotation(forward, Vector3.up);

        var bg = new GameObject("bg");
        bg.transform.SetParent(root.transform, false);
        var image = bg.AddComponent<Image>();
        image.color = new Color(0.02f, 0.03f, 0.05f, 0.72f);
        var bgRect = bg.GetComponent<RectTransform>();
        bgRect.anchorMin = Vector2.zero;
        bgRect.anchorMax = Vector2.one;
        bgRect.offsetMin = Vector2.zero;
        bgRect.offsetMax = Vector2.zero;

        var labelObject = new GameObject("label");
        labelObject.transform.SetParent(root.transform, false);
        label = labelObject.AddComponent<Text>();
        label.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        label.fontSize = 36;
        label.alignment = TextAnchor.MiddleCenter;
        label.color = Color.white;
        label.horizontalOverflow = HorizontalWrapMode.Wrap;
        label.verticalOverflow = VerticalWrapMode.Overflow;
        var labelRect = label.rectTransform;
        labelRect.anchorMin = Vector2.zero;
        labelRect.anchorMax = Vector2.one;
        labelRect.offsetMin = new Vector2(24f, 12f);
        labelRect.offsetMax = new Vector2(-24f, -12f);
    }
}
