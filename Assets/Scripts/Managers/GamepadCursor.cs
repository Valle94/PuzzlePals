using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

// A mouse cursor you move with a controller, for players who picked "Controller".
//
// - Shows up whenever a menu / puzzle UI is open (the normal mouse cursor is visible)
//   and the player at this computer picked Controller.
// - Left stick moves it, A (south button) clicks, right stick scrolls.
// - It creates a "virtual mouse", so buttons, input fields and sliders react to it
//   exactly like they react to a real mouse click.
//
// You do NOT need to add this to the scene; it creates itself when the game starts.
// If you want to change the settings, add it to a GameObject in the first scene yourself.
public class GamepadCursor : MonoBehaviour
{
    public static GamepadCursor Instance { get; private set; }

    [Tooltip("Optional cursor picture. If empty, a small white square is used.")]
    [SerializeField] private Sprite cursorSprite;
    [SerializeField] private float cursorSize = 18f;
    [Tooltip("How fast the cursor moves, in pixels per second at full stick.")]
    [SerializeField] private float cursorSpeed = 1200f;
    [SerializeField] private Color cursorColor = Color.white;

    // True while the controller cursor is on screen
    public bool IsActive { get; private set; }

    private RectTransform cursorRect;
    private VirtualMouseInput virtualMouse;

    // While the cursor is active, the EventSystem's own controller navigation is paused so
    // pressing A doesn't click a button twice (once by the cursor and once by "Submit").
    private InputSystemUIInputModule pausedModule;
    private InputActionReference savedMove;
    private InputActionReference savedSubmit;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() => Instance = null;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void CreateIfMissing()
    {
        if (Instance == null && FindAnyObjectByType<GamepadCursor>() == null)
        {
            new GameObject("GamepadCursor").AddComponent<GamepadCursor>();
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

        BuildCursor();
    }

    void OnDestroy()
    {
        if (Instance != this) { return; }
        ResumeEventSystemNavigation();
        Instance = null;
    }

    private void BuildCursor()
    {
        // Own canvas drawn on top of everything. No GraphicRaycaster, so the cursor
        // picture never blocks the clicks it makes.
        Canvas canvas = gameObject.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 32000;

        GameObject cursorObject = new GameObject("Cursor", typeof(RectTransform), typeof(Image));
        cursorObject.transform.SetParent(transform, false);

        cursorRect = cursorObject.GetComponent<RectTransform>();
        cursorRect.anchorMin = Vector2.zero;   // VirtualMouseInput positions the cursor in screen pixels from the bottom-left
        cursorRect.anchorMax = Vector2.zero;
        cursorRect.pivot = cursorSprite != null ? new Vector2(0f, 1f) : new Vector2(0.5f, 0.5f);
        cursorRect.sizeDelta = new Vector2(cursorSize, cursorSize);

        Image image = cursorObject.GetComponent<Image>();
        image.sprite = cursorSprite;
        image.color = cursorColor;
        image.raycastTarget = false;
        if (cursorSprite == null)
        {
            Outline outline = cursorObject.AddComponent<Outline>();
            outline.effectColor = Color.black;
            outline.effectDistance = new Vector2(2f, -2f);
        }

        // Set up the virtual mouse while its GameObject is off, so it doesn't start early
        GameObject mouseObject = new GameObject("VirtualMouse");
        mouseObject.transform.SetParent(transform, false);
        mouseObject.SetActive(false);

        virtualMouse = mouseObject.AddComponent<VirtualMouseInput>();
        virtualMouse.cursorMode = VirtualMouseInput.CursorMode.SoftwareCursor;
        virtualMouse.cursorTransform = cursorRect;
        virtualMouse.cursorGraphic = image;
        virtualMouse.cursorSpeed = cursorSpeed;
        virtualMouse.stickAction = new InputActionProperty(new InputAction("Cursor Move", InputActionType.Value, "<Gamepad>/leftStick"));
        virtualMouse.leftButtonAction = new InputActionProperty(new InputAction("Cursor Click", InputActionType.Button, "<Gamepad>/buttonSouth"));
        virtualMouse.scrollWheelAction = new InputActionProperty(new InputAction("Cursor Scroll", InputActionType.Value, "<Gamepad>/rightStick"));
        virtualMouse.enabled = false;
        mouseObject.SetActive(true);

        cursorObject.SetActive(false);
    }

    void Update()
    {
        bool shouldShow = ShouldShow();
        if (shouldShow != IsActive) { SetActive(shouldShow); }

        // A level restart creates a new EventSystem, so pause that one too
        if (IsActive) { PauseEventSystemNavigation(); }
    }

    private static bool ShouldShow()
    {
        // Only for the player at this computer who picked Controller...
        Multiplayer multiplayer = Multiplayer.Instance;
        if (multiplayer == null || multiplayer.ChosenInput != InputDeviceChoice.Controller) { return false; }

        // ...when a controller is plugged in and a menu / puzzle UI is open
        return Gamepad.current != null && Cursor.visible;
    }

    private void SetActive(bool active)
    {
        IsActive = active;
        cursorRect.gameObject.SetActive(active);

        if (active)
        {
            // Start in the middle of the screen every time a UI opens
            cursorRect.anchoredPosition = new Vector2(Screen.width * 0.5f, Screen.height * 0.5f);
            virtualMouse.enabled = true;
            PauseEventSystemNavigation();
        }
        else
        {
            virtualMouse.enabled = false;
            ResumeEventSystemNavigation();
        }
    }

    private void PauseEventSystemNavigation()
    {
        EventSystem eventSystem = EventSystem.current;
        InputSystemUIInputModule module = eventSystem != null ? eventSystem.GetComponent<InputSystemUIInputModule>() : null;
        if (module == null || module == pausedModule) { return; }

        ResumeEventSystemNavigation();
        pausedModule = module;
        savedMove = module.move;
        savedSubmit = module.submit;
        module.move = null;
        module.submit = null;
    }

    private void ResumeEventSystemNavigation()
    {
        if (pausedModule != null)   // the EventSystem may have been destroyed by a scene reload
        {
            pausedModule.move = savedMove;
            pausedModule.submit = savedSubmit;
        }
        pausedModule = null;
        savedMove = null;
        savedSubmit = null;
    }
}
