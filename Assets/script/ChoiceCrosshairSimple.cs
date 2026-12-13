using System;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using TMPro;

public class ChoiceCrosshairSimple : MonoBehaviour
{
    [Header("Центральная крестовина")]
    [SerializeField] private Image centerCross;
    [SerializeField] private Color idleCrossColor = Color.white;

    [Header("4 кнопки секторов")]
    [SerializeField] private Button upButton;
    [SerializeField] private Button leftButton;
    [SerializeField] private Button downButton;
    [SerializeField] private Button rightButton;

    [Header("Тексты выборов (перетяни напрямую)")]
    [SerializeField] private TMP_Text leftChoiceText;
    [SerializeField] private TMP_Text rightChoiceText;

    [Header("Цвета подсветки тонов")]
    [SerializeField] private Color idleSectorColor = new Color(0f, 0f, 0f, 0.78f);
    [SerializeField] private Color aggressiveColor = new Color(0.95f, 0.22f, 0.22f, 1f);
    [SerializeField] private Color kindColor = new Color(0.22f, 0.88f, 0.38f, 1f);
    [SerializeField] private Color neutralColor = new Color(0.75f, 0.92f, 1f, 1f);

    [Header("Анимация наведения")]
    [SerializeField] private float hoverScale = 1.06f;
    [SerializeField] private float transitionSpeed = 12f;

    public event Action<int, string> OnChoiceSelected;

    private class SectorRuntime
    {
        public Button button;
        public Image image;
        public TMP_Text label;
        public Color highlightColor;
        public bool isHovered;
        public string rawText;
    }

    private SectorRuntime[] _sectors;

    private void Awake()
    {
        EnsureInitialized();
    }


    private void HandleSceneParsed(SceneData scene)
    {
        if (scene != null && scene.choices != null)
        {
            ApplyChoicesFromDSL(scene);
        }
    }

    private void EnsureInitialized()
    {
        if (_sectors != null) return;

        _sectors = new[]
        {
            CreateSector(upButton, null, neutralColor),
            CreateSector(leftButton, leftChoiceText, neutralColor),
            CreateSector(downButton, null, neutralColor),
            CreateSector(rightButton, rightChoiceText, neutralColor)
        };

        if (upButton != null) upButton.interactable = false;
        if (downButton != null) downButton.interactable = false;

        if (leftButton != null) leftButton.onClick.AddListener(() => SelectChoice(1, 0));
        if (rightButton != null) rightButton.onClick.AddListener(() => SelectChoice(3, 1));

        if (centerCross != null) centerCross.color = idleCrossColor;
    }

    private SectorRuntime CreateSector(Button btn, TMP_Text explicitLabel, Color defaultTone)
    {
        var sector = new SectorRuntime
        {
            button = btn,
            label = explicitLabel,
            highlightColor = defaultTone
        };

        if (btn == null) return sector;

        sector.image = btn.GetComponent<Image>();

        if (sector.image != null)
        {
            sector.image.color = idleSectorColor;
            if (sector.image.sprite != null && sector.image.sprite.texture != null && sector.image.sprite.texture.isReadable)
            {
                sector.image.alphaHitTestMinimumThreshold = 0.1f;
            }
        }

        var hover = btn.gameObject.AddComponent<SimpleHoverHandler>();
        hover.Init(
            () => { if (btn.interactable) sector.isHovered = true; },
            () => { sector.isHovered = false; }
        );

        return sector;
    }

    private void Update()
    {
        if (_sectors == null) return;

        float smooth = Time.unscaledDeltaTime * transitionSpeed;
        Color targetCrossColor = idleCrossColor;

        for (int i = 0; i < _sectors.Length; i++)
        {
            var s = _sectors[i];
            if (s.image == null) continue;

            bool active = s.button != null && s.button.interactable && s.isHovered;

            Vector3 targetScale = active ? Vector3.one * hoverScale : Vector3.one;
            s.image.rectTransform.localScale = Vector3.Lerp(s.image.rectTransform.localScale, targetScale, smooth);

            Color targetColor = active ? s.highlightColor : idleSectorColor;
            s.image.color = Color.Lerp(s.image.color, targetColor, smooth);

            if (active) targetCrossColor = s.highlightColor;
        }

        if (centerCross != null)
        {
            centerCross.color = Color.Lerp(centerCross.color, targetCrossColor, smooth);
        }
    }

    public void ApplyChoicesFromDSL(SceneData scene)
    {
        EnsureInitialized();
        if (scene == null || scene.choices == null || scene.choices.Length < 2) return;

        ApplyChoiceToSector(_sectors[1], leftChoiceText, scene.choices[0], scene.choiceTones[0]);
        ApplyChoiceToSector(_sectors[3], rightChoiceText, scene.choices[1], scene.choiceTones[1]);

        if (leftButton != null) leftButton.interactable = true;
        if (rightButton != null) rightButton.interactable = true;
    }

    private void ApplyChoiceToSector(SectorRuntime sector, TMP_Text targetLabel, string cleanText, string toneTag)
    {
        if (sector == null) return;

        Color toneColor = (toneTag ?? "tac") switch
        {
            "agg" => aggressiveColor,
            "kind" => kindColor,
            _ => neutralColor
        };

        sector.rawText = cleanText;
        sector.highlightColor = toneColor;

        TMP_Text finalLabel = targetLabel != null ? targetLabel : sector.label;
        if (finalLabel != null) finalLabel.text = cleanText;
    }

    private void ApplyChoiceToSector(SectorRuntime sector, TMP_Text targetLabel, string choiceString)
    {
        if (sector == null) return;

        Color toneColor = neutralColor;
        string cleanText = choiceString;

        if (!string.IsNullOrEmpty(choiceString) && choiceString.StartsWith("["))
        {
            int closeIdx = choiceString.IndexOf(']');
            if (closeIdx > 1)
            {
                string tag = choiceString.Substring(1, closeIdx - 1).Trim().ToLowerInvariant();
                cleanText = choiceString.Substring(closeIdx + 1).Trim();

                toneColor = tag switch
                {
                    "agg" => aggressiveColor,
                    "kind" => kindColor,
                    _ => neutralColor
                };
            }
        }

        sector.rawText = cleanText;
        sector.highlightColor = toneColor;

        TMP_Text finalLabel = targetLabel != null ? targetLabel : sector.label;
        if (finalLabel != null)
        {
            finalLabel.text = cleanText;
        }
    }

    private void SelectChoice(int sectorIndex, int choiceIndex)
    {
        if (_sectors == null || _sectors[sectorIndex] == null) return;
        OnChoiceSelected?.Invoke(choiceIndex, _sectors[sectorIndex].rawText);
    }
}

public class SimpleHoverHandler : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
{
    private Action _onEnter;
    private Action _onExit;

    public void Init(Action onEnter, Action onExit)
    {
        _onEnter = onEnter;
        _onExit = onExit;
    }

    public void OnPointerEnter(PointerEventData eventData) => _onEnter?.Invoke();
    public void OnPointerExit(PointerEventData eventData) => _onExit?.Invoke();
}