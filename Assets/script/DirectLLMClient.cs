using System;
using System.Text;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Networking;

public class DirectLLMClient : MonoBehaviour
{
    [Header("Настройки сервера (локальный llama-server или облако)")]
    public string endpointUrl = "http://127.0.0";
    public string apiKey = "no-key"; // Для облака игрок впишет сюда свой ключ

    [Header("Файлы промптов")]
    public TextAsset rulesFile;
    public TextAsset directorFile;
    public TextAsset poseRulesFile;

    private string directorSystemPrompt;
    private string poseSystemPrompt;

    public bool IsReady { get; private set; }

    void Start()
    {
        if (rulesFile == null || directorFile == null || poseRulesFile == null)
        {
            Debug.LogError("[DirectLLM] Назначь все 3 .txt файла в инспекторе!");
            return;
        }

        directorSystemPrompt = $"<rules>\n{rulesFile.text.Trim()}\n</rules>\n<director>\n{directorFile.text.Trim()}\n</director>";
        poseSystemPrompt = poseRulesFile.text.Trim();
        IsReady = true;
        Debug.Log("[DirectLLM] Готов к работе с llama-server!");
    }

    public Task<string> AskDirectorAsync(string userState)
        => SendChatRequest(directorSystemPrompt, userState, temperature: 0.65f, maxTokens: 220);

    public Task<string> AskPoseAsync(string poseAndDialogue)
        => SendChatRequest(poseSystemPrompt, poseAndDialogue, temperature: 0.2f, maxTokens: 25);

    private async Task<string> SendChatRequest(string sysPrompt, string userMsg, float temperature, int maxTokens)
    {
        string jsonBody = $@"{{
            ""model"": ""gemma-4"",
            ""messages"": [
                {{""role"": ""system"", ""content"": ""{EscapeJson(sysPrompt)}""}},
                {{""role"": ""user"", ""content"": ""{EscapeJson(userMsg)}""}}
            ],
            ""temperature"": {temperature.ToString(System.Globalization.CultureInfo.InvariantCulture)},
            ""max_tokens"": {maxTokens},
            ""chat_template_kwargs"": {{""enable_thinking"": false}},
            ""stop"": [""<end_of_turn>""]
        }}";

        using (UnityWebRequest req = new UnityWebRequest(endpointUrl, "POST"))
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
                Debug.LogError($"[DirectLLM] Ошибка запроса: {req.error}\n{req.downloadHandler.text}");
                return string.Empty;
            }

            return ParseContentFromResponse(req.downloadHandler.text);
        }
    }

    private string EscapeJson(string str) =>
        str.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n").Replace("\r", "");

    private string ParseContentFromResponse(string json)
    {
        var wrapper = JsonUtility.FromJson<ChatResponse>(json);
        if (wrapper != null && wrapper.choices != null && wrapper.choices.Length > 0)
        {
            string text = wrapper.choices[0].message.content;
            if (!string.IsNullOrWhiteSpace(text))
                return text.Trim();
        }
        Debug.LogWarning("[DirectLLM] Пустой content, сырой JSON от сервера:\n" + json);
        return string.Empty;
    }

    [Serializable] private class ChatResponse { public Choice[] choices; }
    [Serializable] private class Choice { public Message message; }
    [Serializable] private class Message { public string content; }
}