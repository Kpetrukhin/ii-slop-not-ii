using UnityEngine;
using TMPro;

public class ai_test : MonoBehaviour
{
    [Header("4 окна вывода для каждого агента")]
    public TMP_Text directorOutputText; // 1. Главный Режиссёр (#LOC, *, @GOAL, ?)
    public TMP_Text sceneGenOutputText; // 2. Сценограф (ROOM|bg|floor|light|props)
    public TMP_Text writerOutputText;   // 3. Сценарист (4 реплики NAME|emo|anim|text)
    public TMP_Text poseOutputText;     // 4. Постановщик поз (POSE|head|larm|rarm|body)

    private string _lastDirector = "Ожидание Режиссёра...";
    private string _lastSceneGen = "Комната не менялась / ожидание...";
    private string _lastWriter = "Ожидание Сценариста...";
    private string _lastPose = "Кастомных поз (0:) пока не было...";

    private void Awake()
    {
        DirectLLMClient.OnDebugDirectorRaw += HandleDirector;
        DirectLLMClient.OnDebugSceneGenRaw += HandleSceneGen;
        DirectLLMClient.OnDebugWriterRaw += HandleWriter;
        DirectLLMClient.OnDebugPoseRaw += HandlePose;
    }

    private void OnDestroy()
    {
        DirectLLMClient.OnDebugDirectorRaw -= HandleDirector;
        DirectLLMClient.OnDebugSceneGenRaw -= HandleSceneGen;
        DirectLLMClient.OnDebugWriterRaw -= HandleWriter;
        DirectLLMClient.OnDebugPoseRaw -= HandlePose;
    }

    private void OnEnable()
    {
        RefreshAllPanels();
    }

    private void HandleDirector(string raw)
    {
        _lastDirector = "=== 1. РЕЖИССЁР ===\n" + raw;
        if (directorOutputText != null) directorOutputText.text = _lastDirector;
    }

    private void HandleSceneGen(string raw)
    {
        _lastSceneGen = "=== 2. СЦЕНОГРАФ ===\n" + raw;
        if (sceneGenOutputText != null) sceneGenOutputText.text = _lastSceneGen;
    }

    private void HandleWriter(string raw)
    {
        _lastWriter = "=== 3. СЦЕНАРИСТ ===\n" + raw;
        if (writerOutputText != null) writerOutputText.text = _lastWriter;
    }

    private void HandlePose(string raw)
    {
        _lastPose = "=== 4. ПОЗЫ (0:) ===\n" + raw;
        if (poseOutputText != null) poseOutputText.text = _lastPose;
    }

    private void RefreshAllPanels()
    {
        if (directorOutputText != null) directorOutputText.text = _lastDirector;
        if (sceneGenOutputText != null) sceneGenOutputText.text = _lastSceneGen;
        if (writerOutputText != null) writerOutputText.text = _lastWriter;
        if (poseOutputText != null) poseOutputText.text = _lastPose;
    }
}