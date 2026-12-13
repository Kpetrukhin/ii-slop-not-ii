using System.Text;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.InputSystem;
using TMPro;

public class ai_test : MonoBehaviour
{
    [Header("Ссылки на модули")]
    public DirectLLMClient llmClient;
    public DSLParser dslParser;
    public BatchTranslator translator;
    public TMP_Text outputText;

    [Header("Тестовый запрос")]
    [TextArea(2, 4)]
    public string testPrompt = "State: Vault alarm active. Action: Player hacked the main terminal.";

    private bool isGenerating = false;

    void Update()
    {
        if (llmClient == null || !llmClient.IsReady) return;

        if (!isGenerating && outputText.text == "New Text")
        {
            outputText.text = "Весь пайплайн готов! Нажми [SPACE] для полного теста.";
        }

        if (Keyboard.current != null && Keyboard.current.spaceKey.wasPressedThisFrame && !isGenerating)
        {
            _ = RunFullPipelineTest();
        }
    }

    private async Task RunFullPipelineTest()
    {
        isGenerating = true;
        float startTime = Time.realtimeSinceStartup;

        // 1. Генерация сцены режиссёром
        outputText.text = "1/3 Генерация сюжета и DSL...";
        string rawDsl = await llmClient.AskDirectorAsync(testPrompt);

        // 2. Парсинг строк, расчёт тиков + пауз и генерация поз 0:
        outputText.text = "2/3 Парсинг таймлайна и генерация кастомных поз...";
        SceneData scene = await dslParser.ParseSceneAsync(rawDsl, llmClient);

        // 3. Пакетный перевод реплик и выборов на русский
        outputText.text = "3/3 Перевод диалогов и кнопок на русский...";
        await translator.TranslateSceneAsync(scene);

        float elapsed = Time.realtimeSinceStartup - startTime;

        // 4. Красивый вывод итоговой структуры сцены на экран
        StringBuilder sb = new StringBuilder();
        sb.AppendLine($"=== СЦЕНА ГОТОВА за {elapsed:F1} сек | Всего тиков: {scene.totalTicks} ({scene.totalTicks / 10f:F1} сек) ===");
        sb.AppendLine($"Локация: @{scene.locationId} | Память мира: {scene.worldState}\n");

        foreach (var act in scene.timeline)
        {
            string animInfo = act.animId == 0
                ? $"ПОЗА [H:{act.customPose.head}, L:{act.customPose.leftArm}, R:{act.customPose.rightArm}, B:{act.customPose.body}]"
                : $"Аним #{act.animId}";

            sb.AppendLine($"[{act.startTick}-{act.endTick}] {act.characterName} (Эмо:{act.emotionId} | {animInfo}):");
            sb.AppendLine($"   «{act.text}»");
        }

        sb.AppendLine($"\n=== КРУГ СУДЬБЫ (Выбор игрока) ===");
        sb.AppendLine($"1) {scene.choices[0]}");
        sb.AppendLine($"2) {scene.choices[1]}");
        sb.AppendLine("\n[Нажми SPACE для следующего хода]");

        outputText.text = sb.ToString();
        isGenerating = false;
    }
}