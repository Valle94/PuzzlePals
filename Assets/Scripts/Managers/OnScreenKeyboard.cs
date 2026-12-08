using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

// An on-screen keyboard for controller players.
//
// When the controller cursor (GamepadCursor) clicks a text box (TMP_InputField), this keyboard
// pops up at the bottom of the screen. Click keys with the cursor to type.
// - Back: deletes the last character
// - Done: closes the keyboard (and runs the text box's "On Submit" event, if it has one)
// - Clicking another button also closes it, and so does closing the puzzle UI.
//
// Number-only text boxes (Content Type: Integer Number / Pin) only accept the number keys,
// and the text box's Character Limit is respected.
//
// You do NOT need to add this to the scene; it creates itself when the game starts.
public class OnScreenKeyboard : MonoBehaviour
{
    public static OnScreenKeyboard Instance { get; private set; }

    [SerializeField] private Vector2 keySize = new Vector2(84f, 72f);
    [SerializeField] private float keySpacing = 8f;
    [SerializeField] private Color panelColor = new Color(0.08f, 0.08f, 0.12f, 0.92f);
    [SerializeField] private Color keyColor = new Color(0.25f, 0.27f, 0.33f, 1f);
    [SerializeField] private Color textColor = Color.white;

    private static readonly string[] Rows =
    {
        "1234567890",
        "QWERTYUIOP",
        "ASDFGHJKL",
        "ZXCVBNM",
    };

    private GameObject panel;
    private TMP_Text preview;
    private TMP_InputField target;
    private readonly List<Canvas> targetCanvases = new List<Canvas>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() => Instance = null;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void CreateIfMissing()
    {
        if (Instance == null && FindAnyObjectByType<OnScreenKeyboard>() == null)
        {
            new GameObject("OnScreenKeyboard").AddComponent<OnScreenKeyboard>();
        }
    }

    void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;
        DontDestroyOnLoad(gameObject);

        BuildKeyboard();
        panel.SetActive(false);
    }

    void OnDestroy()
    {
        if (Instance == this) { Instance = null; }
    }

    // ---------------------------------------------------------------
    // Show / hide
    // ---------------------------------------------------------------

    void Update()
    {
        bool cursorActive = GamepadCursor.Instance != null && GamepadCursor.Instance.IsActive;
        if (!cursorActive)
        {
            Hide();
            return;
        }

        GameObject selected = EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;

        if (selected != null && selected.TryGetComponent(out TMP_InputField field) && field.interactable)
        {
            // A text box was clicked: open the keyboard for it
            if (field != target) { Show(field); }
        }
        else if (target != null && selected != null && !IsPartOfKeyboard(selected))
        {
            // Clicked another button / control
            Hide();
        }

        // The puzzle UI was closed (or the text box disappeared) while typing
        if (target != null && !TargetIsVisible()) { Hide(); }

        if (target != null) { preview.text = target.text.Length > 0 ? target.text : " "; }
    }

    private void Show(TMP_InputField field)
    {
        target = field;
        target.GetComponentsInParent(true, targetCanvases);
        panel.SetActive(true);
    }

    private void Hide()
    {
        target = null;
        targetCanvases.Clear();
        if (panel.activeSelf) { panel.SetActive(false); }
    }

    private bool TargetIsVisible()
    {
        if (target == null || !target.isActiveAndEnabled) { return false; }

        // Puzzles hide their UI by turning the Canvas component off, not the GameObject
        foreach (Canvas canvas in targetCanvases)
        {
            if (canvas == null || !canvas.enabled) { return false; }
        }
        return true;
    }

    private bool IsPartOfKeyboard(GameObject selected)
    {
        return selected != null && selected.transform.IsChildOf(transform);
    }

    // ---------------------------------------------------------------
    // Typing
    // ---------------------------------------------------------------

    private void TypeCharacter(char c)
    {
        if (target == null) { return; }
        if (target.characterLimit > 0 && target.text.Length >= target.characterLimit) { return; }
        if (!IsAllowed(c)) { return; }

        target.text += c;   // also fires the text box's "On Value Changed"
    }

    private bool IsAllowed(char c)
    {
        switch (target.contentType)
        {
            case TMP_InputField.ContentType.IntegerNumber:
            case TMP_InputField.ContentType.DecimalNumber:
            case TMP_InputField.ContentType.Pin:
                return char.IsDigit(c);
            case TMP_InputField.ContentType.Alphanumeric:
                return char.IsLetterOrDigit(c);
            default:
                return true;
        }
    }

    private void Backspace()
    {
        if (target == null || target.text.Length == 0) { return; }
        target.text = target.text.Substring(0, target.text.Length - 1);
    }

    private void Done()
    {
        if (target != null) { target.onSubmit.Invoke(target.text); }
        Hide();
        if (EventSystem.current != null) { EventSystem.current.SetSelectedGameObject(null); }
    }

    // ---------------------------------------------------------------
    // Building the keyboard UI in code (so nothing has to be set up in the scene)
    // ---------------------------------------------------------------

    private void BuildKeyboard()
    {
        Canvas canvas = gameObject.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 31000;   // above every puzzle UI, below the controller cursor

        CanvasScaler scaler = gameObject.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;

        gameObject.AddComponent<GraphicRaycaster>();

        // Background panel along the bottom of the screen
        panel = new GameObject("Keyboard", typeof(RectTransform), typeof(Image), typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
        panel.transform.SetParent(transform, false);

        RectTransform panelRect = panel.GetComponent<RectTransform>();
        panelRect.anchorMin = new Vector2(0.5f, 0f);
        panelRect.anchorMax = new Vector2(0.5f, 0f);
        panelRect.pivot = new Vector2(0.5f, 0f);
        panelRect.anchoredPosition = new Vector2(0f, 24f);

        panel.GetComponent<Image>().color = panelColor;

        VerticalLayoutGroup column = panel.GetComponent<VerticalLayoutGroup>();
        column.padding = new RectOffset(20, 20, 16, 20);
        column.spacing = keySpacing;
        column.childAlignment = TextAnchor.UpperCenter;
        column.childControlWidth = true;
        column.childControlHeight = true;
        column.childForceExpandWidth = false;
        column.childForceExpandHeight = false;

        ContentSizeFitter fitter = panel.GetComponent<ContentSizeFitter>();
        fitter.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
        fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        // Shows what has been typed so far (the text box can be hidden behind the keyboard)
        preview = MakeText(panel.transform, " ", 40f);
        preview.alignment = TextAlignmentOptions.Center;
        LayoutElement previewLayout = preview.gameObject.AddComponent<LayoutElement>();
        previewLayout.preferredHeight = 56f;

        foreach (string row in Rows)
        {
            Transform rowObject = MakeRow();
            foreach (char c in row)
            {
                char key = c;
                MakeKey(rowObject, key.ToString(), keySize.x, () => TypeCharacter(key));
            }
        }

        Transform lastRow = MakeRow();
        MakeKey(lastRow, "Back", keySize.x * 2f, Backspace);
        MakeKey(lastRow, "Space", keySize.x * 4f, () => TypeCharacter(' '));
        MakeKey(lastRow, "Done", keySize.x * 2f, Done);
    }

    private Transform MakeRow()
    {
        GameObject row = new GameObject("Row", typeof(RectTransform), typeof(HorizontalLayoutGroup));
        row.transform.SetParent(panel.transform, false);

        HorizontalLayoutGroup layout = row.GetComponent<HorizontalLayoutGroup>();
        layout.spacing = keySpacing;
        layout.childAlignment = TextAnchor.MiddleCenter;
        layout.childControlWidth = true;
        layout.childControlHeight = true;
        layout.childForceExpandWidth = false;
        layout.childForceExpandHeight = false;
        return row.transform;
    }

    private void MakeKey(Transform row, string label, float width, UnityEngine.Events.UnityAction onClick)
    {
        GameObject key = new GameObject("Key " + label, typeof(RectTransform), typeof(Image), typeof(Button), typeof(LayoutElement));
        key.transform.SetParent(row, false);

        Image image = key.GetComponent<Image>();
        image.color = keyColor;

        Button button = key.GetComponent<Button>();
        button.targetGraphic = image;
        button.onClick.AddListener(onClick);

        LayoutElement layout = key.GetComponent<LayoutElement>();
        layout.preferredWidth = width;
        layout.preferredHeight = keySize.y;

        TMP_Text text = MakeText(key.transform, label, 32f);
        text.alignment = TextAlignmentOptions.Center;
        RectTransform textRect = text.rectTransform;
        textRect.anchorMin = Vector2.zero;
        textRect.anchorMax = Vector2.one;
        textRect.offsetMin = Vector2.zero;
        textRect.offsetMax = Vector2.zero;
    }

    private TMP_Text MakeText(Transform parent, string content, float fontSize)
    {
        GameObject textObject = new GameObject("Text", typeof(RectTransform), typeof(TextMeshProUGUI));
        textObject.transform.SetParent(parent, false);

        TextMeshProUGUI text = textObject.GetComponent<TextMeshProUGUI>();
        text.text = content;
        text.fontSize = fontSize;
        text.color = textColor;
        text.raycastTarget = false;
        return text;
    }
}
