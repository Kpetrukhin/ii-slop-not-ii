using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;

#region Структуры данных сцены

[Serializable]
public class SceneData
{
    public string locationId;
    public string worldState;
    public List<DialogueAction> timeline = new List<DialogueAction>();
    public string[] choices = new string[2];
    public string[] rawEnglishChoices = new string[2];
    public string[] choiceTones = new string[2];
    public int totalTicks;
}

[Serializable]
public class DialogueAction
{
    public int startTick;
    public int endTick;
    public string characterName;
    public int emotionId;
    public int animId; // 1-8 для стандартных, 0 для кастомной позы
    public CustomPoseData customPose; // Заполнено, если animId == 0
    public string text;
}

[Serializable]
public struct CustomPoseData
{
    public string head;
    public string leftArm;
    public string rightArm;
    public string body;

    public static CustomPoseData Default => new CustomPoseData
    {
        head = "center",
        leftArm = "center",
        rightArm = "center",
        body = "straight"
    };
}

#endregion

public class DSLParser : MonoBehaviour
{
    [Header("Настройки таймингов (10 тиков = 1 сек)")]
    public int initialDelayTicks = 5;       // Пауза в начале сцены
    public float ticksPerWord = 3.5f;       // Время на 1 английское слово (с запасом под перевод)
    public int minLineDurationTicks = 20;   // Минимум 2 сек на короткую фразу
    public int minPauseTicks = 5;           // Минимальная случайная пауза между фразами
    public int maxPauseTicks = 10;          // Максимальная случайная пауза между фразами

    // Оперативный кэш уже сгенерированных поз (экономит время и токены)
    private readonly Dictionary<string, CustomPoseData> poseCache = new Dictionary<string, CustomPoseData>();

    /// <summary>
    /// Главный метод: разбирает сырой DSL от режиссёра и при необходимости догенерирует кастомные позы.
    /// </summary>
    public async Task<SceneData> ParseSceneAsync(string rawDsl, DirectLLMClient llmClient)
    {
        SceneData scene = new SceneData();
        if (string.IsNullOrWhiteSpace(rawDsl)) return scene;

        int currentTick = initialDelayTicks;

        // Режем строго по строкам, чтобы внутренние ';' не ломали реплики
        string[] rawLines = rawDsl.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);

        foreach (string rawLine in rawLines)
        {
            string line = rawLine.Trim().TrimEnd(';').Trim();
            if (string.IsNullOrEmpty(line)) continue;

            // 1. Локация (@location_id)
            if (line.StartsWith("@"))
            {
                scene.locationId = line.Substring(1).Trim();
            }
            // 2. Сжатое состояние мира (*world state)
            else if (line.StartsWith("*"))
            {
                scene.worldState = line.Substring(1).Trim();
            }
            // 3. Варианты выбора (?[tone]Choice 1|[tone]Choice 2)
            else if (line.StartsWith("?"))
            {
                string rawChoices = line.Substring(1);
                string[] splitChoices = rawChoices.Split('|');

                for (int c = 0; c < 2; c++)
                {
                    string rawOpt = c < splitChoices.Length ? splitChoices[c].Trim() : "[tac]Continue";
                    scene.rawEnglishChoices[c] = rawOpt;

                    // Отделяем тег цвета [agg]/[kind]/[tac] в choiceTones ДО перевода
                    if (rawOpt.StartsWith("[") && rawOpt.IndexOf(']') > 1)
                    {
                        int closeIdx = rawOpt.IndexOf(']');
                        scene.choiceTones[c] = rawOpt.Substring(1, closeIdx - 1).Trim().ToLowerInvariant();
                        scene.choices[c] = rawOpt.Substring(closeIdx + 1).Trim();
                    }
                    else
                    {
                        scene.choiceTones[c] = "tac";
                        scene.choices[c] = rawOpt;
                    }
                }
            }
            // 4. Реплика персонажа (NAME|emotion_id|anim_id|Dialogue)
            else if (line.Contains("|"))
            {
                DialogueAction action = await ParseDialogueLineAsync(line, currentTick, llmClient);
                if (action != null)
                {
                    scene.timeline.Add(action);
                    // Сдвигаем счётчик тиков + добавляем случайную паузу 5-10 тиков
                    int randomPause = UnityEngine.Random.Range(minPauseTicks, maxPauseTicks + 1);
                    currentTick = action.endTick + randomPause;
                }
            }
        }

        scene.totalTicks = currentTick;
        return scene;
    }

    private async Task<DialogueAction> ParseDialogueLineAsync(string line, int startTick, DirectLLMClient llmClient)
    {
        // Ограничиваем Split на 4 части, чтобы случайный символ '|' внутри диалога не отрезал конец фразы
        string[] parts = line.Split(new[] { '|' }, 4);
        if (parts.Length < 4)
        {
            Debug.LogWarning($"[DSLParser] Пропущена битая строка: {line}");
            return null;
        }

        DialogueAction action = new DialogueAction
        {
            startTick = startTick,
            characterName = parts[0].Trim(),
            emotionId = int.TryParse(parts[1].Trim(), out int em) ? em : 3, // 3 = calm по умолчанию
            text = parts[3].Trim()
        };

        // Расчёт длительности фразы в тиках по количеству слов
        int wordCount = action.text.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).Length;
        int duration = Mathf.Max(minLineDurationTicks, Mathf.RoundToInt(wordCount * ticksPerWord));
        action.endTick = startTick + duration;

        // Разбор анимации или кастомной позы "0:описание"
        string animToken = parts[2].Trim();
        if (animToken.StartsWith("0:"))
        {
            action.animId = 0;
            string poseDesc = animToken.Substring(2).Trim();
            action.customPose = await GetOrGeneratePoseAsync(poseDesc, action.text, llmClient);
        }
        else
        {
            action.animId = int.TryParse(animToken, out int an) ? an : 1; // 1 = idle по умолчанию
        }

        return action;
    }

    private async Task<CustomPoseData> GetOrGeneratePoseAsync(string poseDesc, string dialogue, DirectLLMClient llmClient)
    {
        string cacheKey = poseDesc.ToLowerInvariant();

        // Проверяем кэш: если поза уже генерировалась ранее, отдаём мгновенно
        if (poseCache.TryGetValue(cacheKey, out CustomPoseData cachedPose))
        {
            return cachedPose;
        }

        // Если в кэше нет — спрашиваем второго агента (PoseAgent)
        if (llmClient == null) return CustomPoseData.Default;

        string rawPose = await llmClient.AskPoseAsync($"{poseDesc}|{dialogue}");
        CustomPoseData parsedPose = ParsePoseResponse(rawPose);

        // Сохраняем в кэш на будущее
        poseCache[cacheKey] = parsedPose;
        return parsedPose;
    }

    private CustomPoseData ParsePoseResponse(string rawPose)
    {
        CustomPoseData pose = CustomPoseData.Default;
        if (string.IsNullOrWhiteSpace(rawPose)) return pose;

        // Берём первую строку и чистим от ';'
        string cleanLine = rawPose.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)[0]
                                  .Trim().TrimEnd(';');

        // Ожидаем формат: POSE|head|larm|rarm|body
        string[] parts = cleanLine.Split('|');
        if (parts.Length >= 5 && parts[0].Trim().Equals("POSE", StringComparison.OrdinalIgnoreCase))
        {
            pose.head = parts[1].Trim().ToLowerInvariant();
            pose.leftArm = parts[2].Trim().ToLowerInvariant();
            pose.rightArm = parts[3].Trim().ToLowerInvariant();
            pose.body = parts[4].Trim().ToLowerInvariant();
        }
        else
        {
            Debug.LogWarning($"[DSLParser] Нестандартный ответ позы, применён Default: {rawPose}");
        }

        if (parts.Length >= 5 && parts[0].Trim().Equals("POSE", StringComparison.OrdinalIgnoreCase))
        {
            pose.head = parts[1].Trim().ToLowerInvariant();
            pose.leftArm = parts[2].Trim().ToLowerInvariant();
            pose.rightArm = parts[3].Trim().ToLowerInvariant();
            pose.body = parts[4].Trim().ToLowerInvariant();
        }
        else if (parts.Length == 4 && parts[0].Trim().Equals("POSE", StringComparison.OrdinalIgnoreCase))
        {
            pose.head = parts[1].Trim().ToLowerInvariant();
            pose.leftArm = parts[2].Trim().ToLowerInvariant();
            pose.rightArm = parts[2].Trim().ToLowerInvariant();
            pose.body = parts[3].Trim().ToLowerInvariant();
        }

        return pose;
    }
}
