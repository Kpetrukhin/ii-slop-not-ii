using System;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.InputSystem;
using TMPro;

public class GameStoryLoop : MonoBehaviour
{
    [Header("Ссылки на ИИ и парсеры")]
    public DirectLLMClient llmClient;
    public DSLParser dslParser;
    public BatchTranslator translator;

    [Header("UI и субтитры")]
    public ChoiceCrosshairSimple choicePanel;
    public TMP_Text subtitleText;
    public TMP_Text speedIndicatorText;

    [Header("Начальный запрос (Старт игры)")]
    [TextArea(2, 4)]
    public string initialStoryPrompt = "State: Vault alarm active. Action: Player hacked the main terminal.";

    [Header("Настройки тиков и слоу-мо")]
    public float baseTicksPerSecond = 10f;
    public int slowMoLeadTicks = 10;
    public float slowMoTimeScale = 0.33f;

    public event Action<SceneData, string> OnSceneUpdatedForDebug;
    public SceneData CurrentScene => _currentScene;
    private SceneData _currentScene;
    private float _currentTickFloat;
    private bool _isPlayingScene;
    private bool _slowMoTriggered;

    // Флаги-замки от перезаписи вариантов и двойных кликов
    private bool _isWaitingForPlayerClick;
    private bool _isTransitioning;

    private Task<SceneData> _leftBranchTask;
    private Task<SceneData> _rightBranchTask;

    private async void Start()
    {
        if (choicePanel != null)
        {
            choicePanel.gameObject.SetActive(false);
            choicePanel.OnChoiceSelected += HandlePlayerChoice;
        }

        if (speedIndicatorText != null)
            speedIndicatorText.gameObject.SetActive(false);

        if (subtitleText != null)
            subtitleText.text = "Загрузка первой сцены...";

        while (llmClient == null || !llmClient.IsReady)
            await Task.Yield();

        SceneData firstScene = await BuildFullSceneAsync(initialStoryPrompt);
        StartScenePlayback(firstScene);
    }

    private void OnDestroy()
    {
        if (choicePanel != null)
            choicePanel.OnChoiceSelected -= HandlePlayerChoice;
        Time.timeScale = 1f;
    }

    private void Update()
    {
        if (!_isPlayingScene || _currentScene == null) return;

        // Ускорение 2x работает ТОЛЬКО пока не началось слоу-мо и мы не ждём выбор игрока
        bool isFastForward = false;
        if (!_slowMoTriggered && !_isWaitingForPlayerClick)
        {
            bool spaceHeld = Keyboard.current != null && Keyboard.current.spaceKey.isPressed;
            bool mouseHeld = Mouse.current != null && Mouse.current.leftButton.isPressed;
            isFastForward = spaceHeld || mouseHeld;
        }

        if (speedIndicatorText != null)
            speedIndicatorText.gameObject.SetActive(isFastForward);

        float speedMultiplier = isFastForward ? 2f : 1f;
        _currentTickFloat += Time.deltaTime * baseTicksPerSecond * speedMultiplier;
        int currentTick = Mathf.FloorToInt(_currentTickFloat);

        UpdateSubtitles(currentTick);

        // За 10 тиков до конца: открываем панель ОДИН раз и вешаем замок ожидания клика
        if (!_slowMoTriggered && currentTick >= _currentScene.totalTicks - slowMoLeadTicks)
        {
            _slowMoTriggered = true;
            _isWaitingForPlayerClick = true; // ЗАМОК ВКЛЮЧЕН: варианты больше не изменятся до клика
            Time.timeScale = slowMoTimeScale;

            if (speedIndicatorText != null)
                speedIndicatorText.gameObject.SetActive(false);

            if (choicePanel != null)
            {
                choicePanel.gameObject.SetActive(true);
                choicePanel.ApplyChoicesFromDSL(_currentScene);
            }
        }

        // Финальная пауза на последнем тике
        if (currentTick >= _currentScene.totalTicks)
        {
            _isPlayingScene = false;
            Time.timeScale = 0f;
        }
    }

    private void StartScenePlayback(SceneData scene)
    {
        _currentScene = scene;
        _currentTickFloat = 0f;
        _slowMoTriggered = false;
        _isWaitingForPlayerClick = false; // Снимаем замок только при старте НОВОЙ сцены
        _isTransitioning = false;
        _isPlayingScene = true;
        Time.timeScale = 1f;

        if (choicePanel != null)
            choicePanel.gameObject.SetActive(false);

        if (subtitleText != null)
            subtitleText.text = string.Empty;

        OnSceneUpdatedForDebug?.Invoke(scene, "АКТИВНАЯ СЦЕНА");

        // Запускаем предзагрузку двух веток в фоне (они сохраняются ТОЛЬКО в Task и не трогают UI)
        string promptLeft = $"State: {scene.worldState} Action: {CleanChoiceTag(scene.rawEnglishChoices[0])}";
        string promptRight = $"State: {scene.worldState} Action: {CleanChoiceTag(scene.rawEnglishChoices[1])}";

        _leftBranchTask = BuildFullSceneAsync(promptLeft);
        _rightBranchTask = BuildFullSceneAsync(promptRight);
    }

    private async void HandlePlayerChoice(int choiceIndex, string choiceRuText)
    {
        // Если игрок ещё не дошёл до выбора или уже нажал кнопку — игнорируем
        if (!_isWaitingForPlayerClick || _isTransitioning) return;

        _isTransitioning = true;
        _isWaitingForPlayerClick = false;
        _isPlayingScene = false;
        Time.timeScale = 1f;

        if (choicePanel != null)
            choicePanel.gameObject.SetActive(false);

        if (subtitleText != null)
            subtitleText.text = $"Выбор: {choiceRuText}\n(Синхронизация ветки сюжета...)";

        Task<SceneData> chosenTask = (choiceIndex == 0) ? _leftBranchTask : _rightBranchTask;
        SceneData nextScene = await chosenTask;

        StartScenePlayback(nextScene);
    }

    private async Task<SceneData> BuildFullSceneAsync(string statePrompt)
    {
        string currentLoc = _currentScene != null ? _currentScene.locationId : "";
        SceneData scene = await dslParser.GenerateAndParseSceneAsync(statePrompt, llmClient, currentLoc);
        await translator.TranslateSceneAsync(scene);
        return scene;
    }

    private void UpdateSubtitles(int tick)
    {
        if (subtitleText == null || _currentScene == null) return;

        for (int i = 0; i < _currentScene.timeline.Count; i++)
        {
            var act = _currentScene.timeline[i];
            if (tick >= act.startTick && tick <= act.endTick)
            {
                subtitleText.text = $"<b>{act.characterName}:</b> {act.text}";
                return;
            }
        }

        subtitleText.text = string.Empty;
    }

    private string CleanChoiceTag(string rawChoice)
    {
        if (string.IsNullOrEmpty(rawChoice)) return "Continue";
        if (rawChoice.StartsWith("["))
        {
            int idx = rawChoice.IndexOf(']');
            if (idx > 0 && idx + 1 < rawChoice.Length)
                return rawChoice.Substring(idx + 1).Trim();
        }
        return rawChoice;
    }
}