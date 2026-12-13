using System;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Networking;

public class BatchTranslator : MonoBehaviour
{
    public static event Action<SceneData> OnSceneTranslated;
    [Header("Настройки локального переводчика (порт 11434, 3-й слот)")]
    public bool enableTranslation = true;
    public string translatorUrl = "http://127.0.0";
    public string apiKey = "no-key";

    private const string SystemPrompt =
        "Translate each numbered video game line from English to natural, atmospheric Russian. " +
        "Use the [CHARACTER_NAME] hint for correct gender, but DO NOT include [CHARACTER_NAME] in the output. " +
        "Keep exact numbering (1., 2., etc.). Output ONLY translated lines.";

    /// <summary>
    /// Переводит все реплики и кнопки выбора в SceneData на русский язык за ОДИН запрос.
    /// </summary>
    public async Task TranslateSceneAsync(SceneData scene)
    {
        if (!enableTranslation || scene == null || scene.timeline.Count == 0)
            return;

        // 1. Собираем все реплики (с подсказкой имени для рода) и варианты выбора в один список
        StringBuilder sb = new StringBuilder();
        int index = 1;

        for (int i = 0; i < scene.timeline.Count; i++)
        {
            sb.AppendLine($"{index}. [{scene.timeline[i].characterName}] {scene.timeline[i].text}");
            index++;
        }

        int choiceStartIndex = index;
        for (int c = 0; c < scene.choices.Length; c++)
        {
            if (!string.IsNullOrEmpty(scene.choices[c]))
            {
                sb.AppendLine($"{index}. {scene.choices[c]}");
                index++;
            }
        }

        // 2. Отправляем один пакетный запрос в 3-й слот llama-server
        string translatedBlock = await SendTranslateRequest(sb.ToString().Trim());
        if (string.IsNullOrWhiteSpace(translatedBlock))
            return;

        // 3. Разбираем переведённые строки по номерам и подставляем обратно в сцену
        Dictionary<int, string> parsedLines = ParseNumberedLines(translatedBlock);

        for (int i = 0; i < scene.timeline.Count; i++)
        {
            if (parsedLines.TryGetValue(i + 1, out string ruText))
                scene.timeline[i].text = ruText;
        }

        for (int c = 0; c < scene.choices.Length; c++)
        {
            if (parsedLines.TryGetValue(choiceStartIndex + c, out string ruChoice))
                scene.choices[c] = ruChoice;
        }

        if (!enableTranslation || scene == null || scene.timeline.Count == 0)
        {
            OnSceneTranslated?.Invoke(scene);
            return;
        }
        OnSceneTranslated?.Invoke(scene);
    }

    private Dictionary<int, string> ParseNumberedLines(string raw)
    {
        var result = new Dictionary<int, string>();
        string[] lines = raw.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);

        foreach (string line in lines)
        {
            int dotIndex = line.IndexOf('.');
            if (dotIndex > 0 && int.TryParse(line.Substring(0, dotIndex).Trim(), out int num))
            {
                string cleanText = line.Substring(dotIndex + 1).Trim();

                // На случай, если модель всё-таки оставила [NAME] в начале строки — вырезаем
                // Вырезаем [NAME] в начале строки, НО оставляем теги тона [agg], [kind], [neu]
                if (cleanText.StartsWith("["))
                {
                    int closeBracket = cleanText.IndexOf(']');
                    if (closeBracket > 0 && closeBracket + 1 < cleanText.Length)
                    {
                        string tagInside = cleanText.Substring(1, closeBracket - 1).Trim().ToLowerInvariant();
                        if (tagInside != "agg" && tagInside != "kind" && tagInside != "neu")
                        {
                            cleanText = cleanText.Substring(closeBracket + 1).Trim();
                        }
                    }
                }


                result[num] = cleanText;
            }
        }
        return result;
    }

    private async Task<string> SendTranslateRequest(string userText)
    {
        string jsonBody = $@"{{
            ""model"": ""gemma-4"",
            ""messages"": [
                {{""role"": ""system"", ""content"": ""{EscapeJson(SystemPrompt)}""}},
                {{""role"": ""user"", ""content"": ""{EscapeJson(userText)}""}}
            ],
            ""temperature"": 0.3,
            ""max_tokens"": 300,
            ""chat_template_kwargs"": {{""enable_thinking"": false}},
            ""stop"": [""<end_of_turn>""]
        }}";

        using (UnityWebRequest req = new UnityWebRequest(translatorUrl, "POST"))
        {
            byte[] bodyRaw = Encoding.UTF8.GetBytes(jsonBody);
            req.uploadHandler = new UploadHandlerRaw(bodyRaw);
            req.downloadHandler = new DownloadHandlerBuffer();
            req.SetRequestHeader("Content-Type", "application/json");
            req.SetRequestHeader("Authorization", $"Bearer {apiKey}");

            var op = req.SendWebRequest();
            while (!op.isDone)
                await Task.Yield();

            if (req.result != UnityWebRequest.Result.Success)
            {
                Debug.LogWarning($"[BatchTranslator] Ошибка перевода (оставлен оригинал EN): {req.error}");
                return string.Empty;
            }

            var wrapper = JsonUtility.FromJson<ChatResponse>(req.downloadHandler.text);
            if (wrapper != null && wrapper.choices != null && wrapper.choices.Length > 0)
            {
                string text = wrapper.choices[0].message.content;
                if (!string.IsNullOrWhiteSpace(text))
                    return text.Trim();
            }

            return string.Empty;
        }
    }

    private string EscapeJson(string str) =>
        str.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n").Replace("\r", "");

    [Serializable] private class ChatResponse { public Choice[] choices; }
    [Serializable] private class Choice { public Message message; }
    [Serializable] private class Message { public string content; }
}
