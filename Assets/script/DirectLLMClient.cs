using System;
using System.Text;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Networking;

public class DirectLLMClient : MonoBehaviour
{
    // В начало класса DirectLLMClient:
    public static event Action<string> OnDebugDirectorRaw;
    public static event Action<string> OnDebugSceneGenRaw;
    public static event Action<string> OnDebugWriterRaw;
    public static event Action<string> OnDebugPoseRaw;

    [Header("Настройки сервера")]
    public string endpointUrl = "http://127.0.0";
    public string apiKey = "no-key";

    [Header("Файлы промптов (перетащи сюда)")]
    public TextAsset rulesFile;
    public TextAsset directorFile;
    public TextAsset sceneGenRulesFile;
    public TextAsset writerRulesFile;
    public TextAsset poseRulesFile;

    private string directorSystemPrompt;
    private string sceneGenSystemPrompt;
    private string writerSystemPrompt;
    private string poseSystemPrompt;

    public bool IsReady { get; private set; }

    void Start()
    {
        if (rulesFile == null || directorFile == null || sceneGenRulesFile == null || writerRulesFile == null || poseRulesFile == null)
        {
            Debug.LogError("[DirectLLM] Назначь все 5 .txt файлов промптов в инспекторе!");
            return;
        }

        directorSystemPrompt = $"<rules>\n{rulesFile.text.Trim()}\n</rules>\n<director>\n{directorFile.text.Trim()}\n</director>";
        sceneGenSystemPrompt = sceneGenRulesFile.text.Trim();
        writerSystemPrompt = writerRulesFile.text.Trim();
        poseSystemPrompt = poseRulesFile.text.Trim();

        IsReady = true;
        Debug.Log("[DirectLLM] Все 4 агента готовы к работе!");
    }

    /// <summary>
    /// Стриминг Главного Режиссёра: как только прилетает команда до ';', сразу вызывает onCommandReady!
    /// </summary>
    public async Task<string> StreamDirectorAsync(string userState, Action<string> onCommandReady)
    {
        string res = await SendStreamingRequest(directorSystemPrompt, userState, temperature: 0.65f, maxTokens: 120, onCommandReady);
        OnDebugDirectorRaw?.Invoke(res);
        return res;
    }

    public async Task<string> AskSceneGenAsync(string locationCode)
    {
        string res = await SendChatRequest(sceneGenSystemPrompt, locationCode, temperature: 0.3f, maxTokens: 45);
        OnDebugSceneGenRaw?.Invoke(res);
        return res;
    }

    public async Task<string> AskWriterAsync(string goalPayload)
    {
        string res = await SendChatRequest(writerSystemPrompt, goalPayload, temperature: 0.7f, maxTokens: 160);
        OnDebugWriterRaw?.Invoke(res);
        return res;
    }

    public async Task<string> AskPoseAsync(string poseAndDialogue)
    {
        string res = await SendChatRequest(poseSystemPrompt, poseAndDialogue, temperature: 0.2f, maxTokens: 25);
        OnDebugPoseRaw?.Invoke(res);
        return res;
    }
    private async Task<string> SendStreamingRequest(string sysPrompt, string userMsg, float temperature, int maxTokens, Action<string> onCommandReady)
    {
        string jsonBody = BuildRequestJson(sysPrompt, userMsg, temperature, maxTokens, stream: true);
        StringBuilder fullResponse = new StringBuilder();
        StringBuilder currentCommand = new StringBuilder();

        using (UnityWebRequest req = new UnityWebRequest(endpointUrl, "POST"))
        {
            byte[] bodyRaw = Encoding.UTF8.GetBytes(jsonBody);
            req.uploadHandler = new UploadHandlerRaw(bodyRaw);

            // Кастомный хендлер ловит чанки SSE-потока в реальном времени
            req.downloadHandler = new SseStreamHandler((deltaToken) =>
            {
                fullResponse.Append(deltaToken);
                for (int i = 0; i < deltaToken.Length; i++)
                {
                    char c = deltaToken[i];
                    if (c == ';')
                    {
                        string cmd = currentCommand.ToString().Trim();
                        currentCommand.Clear();
                        if (!string.IsNullOrEmpty(cmd))
                        {
                            onCommandReady?.Invoke(cmd);
                        }
                    }
                    else if (c != '\r' && c != '\n')
                    {
                        currentCommand.Append(c);
                    }
                }
            });

            req.SetRequestHeader("Content-Type", "application/json");
            req.SetRequestHeader("Authorization", $"Bearer {apiKey}");

            var op = req.SendWebRequest();
            while (!op.isDone)
                await Task.Yield();

            if (req.result != UnityWebRequest.Result.Success)
            {
                Debug.LogError($"[DirectLLM Stream] Ошибка запроса: {req.error}");
                return string.Empty;
            }

            // На случай, если последняя команда пришла без финальной ';'
            string leftover = currentCommand.ToString().Trim();
            if (!string.IsNullOrEmpty(leftover))
                onCommandReady?.Invoke(leftover);

            return fullResponse.ToString().Trim();
        }
    }

    private async Task<string> SendChatRequest(string sysPrompt, string userMsg, float temperature, int maxTokens)
    {
        string jsonBody = BuildRequestJson(sysPrompt, userMsg, temperature, maxTokens, stream: false);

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

    private string BuildRequestJson(string sysPrompt, string userMsg, float temperature, int maxTokens, bool stream)
    {
        return $@"{{
            ""model"": ""gemma-4"",
            ""messages"": [
                {{""role"": ""system"", ""content"": ""{EscapeJson(sysPrompt)}""}},
                {{""role"": ""user"", ""content"": ""{EscapeJson(userMsg)}""}}
            ],
            ""temperature"": {temperature.ToString(System.Globalization.CultureInfo.InvariantCulture)},
            ""repeat_penalty"": 1.15,
            ""max_tokens"": {maxTokens},
            ""stream"": {(stream ? "true" : "false")},
            ""reasoning_format"": ""none"",
            ""stop"": [""<end_of_turn>""]
        }}";
    }

    private string EscapeJson(string str) =>
        str.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n").Replace("\r", "");

    [Serializable] private class ChatResponse { public Choice[] choices; }
    [Serializable] private class Choice { public Message message; }
    [Serializable] private class Message { public string content; }

    #region SSE Stream Handler для построчного чтения токенов

    private class SseStreamHandler : DownloadHandlerScript
    {
        private readonly Action<string> _onToken;
        private readonly StringBuilder _lineBuffer = new StringBuilder();

        public SseStreamHandler(Action<string> onToken) : base(new byte[1024])
        {
            _onToken = onToken;
        }

        protected override bool ReceiveData(byte[] data, int dataLength)
        {
            if (data == null || dataLength <= 0) return false;

            string chunk = Encoding.UTF8.GetString(data, 0, dataLength);
            _lineBuffer.Append(chunk);

            string buffered = _lineBuffer.ToString();
            int newlineIdx;
            while ((newlineIdx = buffered.IndexOf('\n')) >= 0)
            {
                string line = buffered.Substring(0, newlineIdx).Trim();
                buffered = buffered.Substring(newlineIdx + 1);
                ProcessSseLine(line);
            }

            _lineBuffer.Clear();
            _lineBuffer.Append(buffered);
            return true;
        }

        private void ProcessSseLine(string line)
        {
            if (!line.StartsWith("data: ")) return;
            string payload = line.Substring(6).Trim();
            if (payload == "[DONE]") return;

            var deltaObj = JsonUtility.FromJson<StreamChunk>(payload);
            if (deltaObj != null && deltaObj.choices != null && deltaObj.choices.Length > 0)
            {
                string content = deltaObj.choices[0].delta.content;
                if (!string.IsNullOrEmpty(content))
                    _onToken?.Invoke(content);
            }
        }

        [Serializable] private class StreamChunk { public StreamChoice[] choices; }
        [Serializable] private class StreamChoice { public StreamDelta delta; }
        [Serializable] private class StreamDelta { public string content; }
    }

    #endregion
}