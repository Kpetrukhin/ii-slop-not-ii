using System.Threading.Tasks;
using UnityEngine;
using LLMUnity;

public class AIPromptLoader : MonoBehaviour
{
    [Header("Агенты LLMUnity")]
    public LLMAgent directorAgent;
    public LLMAgent poseAgent;

    [Header("Файлы промптов (перетащи сюда из Project)")]
    public TextAsset rulesFile;
    public TextAsset directorFile;
    public TextAsset poseRulesFile;

    public bool IsReady { get; private set; }

    async void Start()
    {
        await InitializeAgentsAsync();
    }

    public async Task InitializeAgentsAsync()
    {
        // 1. Проверяем, что все три файла перетащены в инспектор
        if (rulesFile == null || directorFile == null || poseRulesFile == null)
        {
            Debug.LogError("[AIPromptLoader] Не все .txt файлы промптов назначены в инспекторе!");
            return;
        }

        // 2. Склеиваем rules и director через XML-теги для главного режиссёра
        string combinedDirectorPrompt = $"<rules>\n{rulesFile.text.Trim()}\n</rules>\n<director>\n{directorFile.text.Trim()}\n</director>";

        // 3. Назначаем системные промпты агентам
        directorAgent.systemPrompt = combinedDirectorPrompt;
        poseAgent.systemPrompt = poseRulesFile.text.Trim();

        Debug.Log("[AIPromptLoader] Промпты загружены. Прогреваем кэш...");

        // 4. Прогреваем KV-кэш обоих слотов при старте
        await Task.WhenAll(
            directorAgent.Warmup(),
            poseAgent.Warmup()
        );

        IsReady = true;
        Debug.Log("[AIPromptLoader] Оба ИИ-агента готовы к работе!");
    }
}