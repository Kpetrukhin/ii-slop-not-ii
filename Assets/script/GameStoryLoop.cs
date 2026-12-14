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

    // Замки от перезаписи вариантов и двойных кликов
    private bool _isWaitingForPlayerClick;
    private bool _isTransitioning;

    // Хранилище для предзагруженных веток
    private Task<SceneData> _leftBranchTask;
    private Task<SceneData> _rightBranchTask;
    private int _sceneGenerationId = 0; // Защита от устаревших фоновых задач при быстром скипе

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

        SceneData firstScene = await BuildFullSceneAsync(initialStoryPrompt, "");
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

        // Ускорение 2x работает только до начала слоу-мо и появления выбора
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

        // За 10 тиков до конца: слоу-мо, показ панели и замок выбора
        if (!_slowMoTriggered && currentTick >= _currentScene.totalTicks - slowMoLeadTicks)
        {
            _slowMoTriggered = true;
            _isWaitingForPlayerClick = true;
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
        _sceneGenerationId++;
        _currentScene = scene;
        _currentTickFloat = 0f;
        _slowMoTriggered = false;
        _isWaitingForPlayerClick = false;
        _isTransitioning = false;
        _isPlayingScene = true;
        Time.timeScale = 1f;

        if (choicePanel != null)
            choicePanel.gameObject.SetActive(false);

        if (subtitleText != null)
            subtitleText.text = string.Empty;

        OnSceneUpdatedForDebug?.Invoke(scene, "АКТИВНАЯ СЦЕНА");

        // Запускаем последовательную фоновую предзагрузку двух веток, чтобы не душить GPU
        _ = PreloadBranchesSequentiallyAsync(scene, _sceneGenerationId);
    }

    private async Task PreloadBranchesSequentiallyAsync(SceneData baseScene, int genId)
    {
        string locContext = string.IsNullOrEmpty(baseScene.locationId) ? "unknown" : baseScene.locationId;
        string prevEvent = string.IsNullOrEmpty(baseScene.plotGoal) ? "" : $"Previous event: {baseScene.plotGoal}. ";

        string promptLeft = $"Current Location: {locContext}. {prevEvent}State: {baseScene.worldState}. Player action: {CleanChoiceTag(baseScene.rawEnglishChoices[0])}";
        string promptRight = $"Current Location: {locContext}. {prevEvent}State: {baseScene.worldState}. Player action: {CleanChoiceTag(baseScene.rawEnglishChoices[1])}";

        _leftBranchTask = null;
        _rightBranchTask = null;

        // 1. Генерируем левую ветку
        _leftBranchTask = BuildFullSceneAsync(promptLeft, baseScene.locationId);
        await _leftBranchTask;

        if (genId != _sceneGenerationId) return;

        // 2. Генерируем правую ветку
        _rightBranchTask = BuildFullSceneAsync(promptRight, baseScene.locationId);
        await _rightBranchTask;
    }

    private async void HandlePlayerChoice(int choiceIndex, string choiceRuText)
    {
        if (!_isWaitingForPlayerClick || _isTransitioning) return;

        _isTransitioning = true;
        _isWaitingForPlayerClick = false;
        _isPlayingScene = false;
        Time.timeScale = 1f;

        if (choicePanel != null)
            choicePanel.gameObject.SetActive(false);

        if (subtitleText != null)
            subtitleText.text = $"Выбор: {choiceRuText}\n(Синхронизация ветки сюжета...)";

        // Ждём, пока нужное поле (_leftBranchTask или _rightBranchTask) перестанет быть null!
        while ((choiceIndex == 0 ? _leftBranchTask : _rightBranchTask) == null)
        {
            await Task.Yield();
        }

        Task<SceneData> chosenTask = (choiceIndex == 0) ? _leftBranchTask : _rightBranchTask;
        SceneData nextScene = await chosenTask;

        StartScenePlayback(nextScene);
    }

    private async Task<SceneData> BuildFullSceneAsync(string statePrompt, string previousLoc)
    {
        SceneData scene = await dslParser.GenerateAndParseSceneAsync(statePrompt, llmClient, previousLoc);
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