using System.Text;
using UnityEngine;
using TMPro;

public class ai_test : MonoBehaviour
{
    [Header("Ссылки для отладки")]
    public GameStoryLoop storyLoop;
    public TMP_Text outputText;

    private void OnEnable()
    {
        if (storyLoop != null)
        {
            storyLoop.OnSceneUpdatedForDebug += RenderSceneDebug;

            // Если сцена уже идёт в момент нажатия кнопки '~', сразу выводим её текст
            if (storyLoop.CurrentScene != null)
            {
                RenderSceneDebug(storyLoop.CurrentScene, "ТЕКУЩАЯ СЦЕНА");
            }
        }
    }

    private void OnDisable()
    {
        if (storyLoop != null)
        {
            storyLoop.OnSceneUpdatedForDebug -= RenderSceneDebug;
        }
    }

    private void RenderSceneDebug(SceneData scene, string debugNote)
    {
        if (outputText == null || scene == null) return;

        StringBuilder sb = new StringBuilder();
        sb.AppendLine($"=== {debugNote} | Тиков: {scene.totalTicks} ({scene.totalTicks / 10f:F1} сек) ===");
        sb.AppendLine($"Локация: @{scene.locationId} | Память мира: {scene.worldState}\n");

        foreach (var act in scene.timeline)
        {
            string animInfo = act.animId == 0
                ? $"ПОЗА [H:{act.customPose.head}, L:{act.customPose.leftArm}, R:{act.customPose.rightArm}, B:{act.customPose.body}]"
                : $"Аним #{act.animId}";

            sb.AppendLine($"[{act.startTick}-{act.endTick}] {act.characterName} (Эмо:{act.emotionId} | {animInfo}):");
            sb.AppendLine($"   «{act.text}»");
        }

        sb.AppendLine($"\n=== КРУГ СУДЬБЫ (Текущие кнопки) ===");
        sb.AppendLine($"1) {scene.choices[0]}");
        sb.AppendLine($"2) {scene.choices[1]}");

        outputText.text = sb.ToString();
    }
}