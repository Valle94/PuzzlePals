using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using UnityEngine.Events;

public class PlayerInteraction : NetworkBehaviour
{
    [Header("Components")]
    [SerializeField] Camera camera;
    [SerializeField] PlayerInput playerInput;
    [SerializeField] Image crosshair;

    [Header("Variables")]
    [Range(1, 1000)]
    [SerializeField] float raycastLength = 10;

    public UnityEvent onEscapePressed;

    private bool uiOpen = false;    // TEMP: Bool used for debugging purposes

    // Closes the puzzle this player has open (set when a puzzle is opened). Only that one
    // puzzle gets OnClose, so closing one puzzle never resets the others.
    private System.Action closeOpenPuzzle;

    // Start is called once before the first execution of Update after the MonoBehaviour is created
    void Start()
    {
        if (camera == null) { camera = GetComponentInChildren<Camera>(); }
        if (playerInput == null) { playerInput = GetComponentInChildren<PlayerInput>(); }
    }

    // Update is called once per frame
    void Update()
    {
        // Only the player at this computer aims and interacts
        if (IsSpawned && !IsOwner) { return; }

        ChangeCrosshair();
    }

    // This method shoots a raycast that interacts with world objects
    private void Interact()
    {
        RaycastHit hit;     // Instantiate raycast hit output

        if (Physics.Raycast(camera.transform.position, camera.transform.forward, out hit, raycastLength))
        {
            // Restart object: reload the current scene
            RestartGame restart = hit.collider.GetComponentInParent<RestartGame>();
            if (restart != null && uiOpen == false)
            {
                restart.Interact(this.gameObject);
                return;
            }

            if (hit.collider.tag == "Puzzle" && uiOpen == false)
            {
                // TEMP: Simulate opening a UI Puzzle
                uiOpen = true;
                Debug.Log($"You clicked a puzzle! UI Open: {uiOpen}");
                playerInput.SwitchCurrentActionMap("UI");
                CursorManager cursorManager = FindAnyObjectByType<CursorManager>();
                cursorManager.ShowCursor();

                Debug.Log(hit.transform.name);
                closeOpenPuzzle = null;
                switch (hit.collider.name)
                {
                    case "Puzzle1":
                        PuzzleOne puzzle = hit.collider.GetComponent<PuzzleOne>();
                        puzzle.Interact(this.gameObject);
                        closeOpenPuzzle = () => puzzle.OnClose(this.gameObject);
                        break;

                    case "Puzzle2":
                        Puzzle2 puzzle2 = hit.collider.GetComponent<Puzzle2>();
                        puzzle2.Interact(this.gameObject);
                        closeOpenPuzzle = () => puzzle2.OnClose(this.gameObject);
                        break;

                    case "Puzzle3":
                        Puzzle3 puzzle3 = hit.collider.GetComponent<Puzzle3>();
                        puzzle3.Interact(this.gameObject);
                        closeOpenPuzzle = () => puzzle3.OnClose(this.gameObject);
                        break;

                    case "Puzzle4":
                        Puzzle4 puzzle4 = hit.collider.GetComponent<Puzzle4>();
                        puzzle4.Interact(this.gameObject);
                        closeOpenPuzzle = () => puzzle4.OnClose(this.gameObject);
                        break;

                    default:
                        Debug.Log("Shape Not Found");
                        break;
                }
            }
            else
            {
                Debug.Log(hit.collider.name);
            }
        }
    }

    // This method changes the color of the crosshair when hovering over a puzzle
    private void ChangeCrosshair()
    {
        RaycastHit puzzleHover;

        if (Physics.Raycast(camera.transform.position, camera.transform.forward, out puzzleHover, raycastLength)
            && (puzzleHover.collider.tag == "Puzzle"
                || puzzleHover.collider.GetComponentInParent<RestartGame>() != null))
        {
            crosshair.color = Color.green;
        }
        else
        {
            crosshair.color = Color.white;
        }
    }

    // This method closes the UI window 
    public void CloseUI()
    {
        // Online, only close the UI of the player sitting at this computer
        if (IsSpawned && !IsOwner) { return; }

        if (uiOpen == true)
        {
            // TEMP: Simulate closing a UI puzzle
            uiOpen = false;
            Debug.Log($"Puzzle Closed. UI Open: {uiOpen}");
            playerInput.SwitchCurrentActionMap("Player");
            CursorManager cursorManager = FindAnyObjectByType<CursorManager>();
            cursorManager.HideCursor();

            // Only close the puzzle this player actually had open. (Closing every puzzle
            // used to reset Puzzle 4 / Puzzle 3 for the OTHER player mid-round.)
            System.Action close = closeOpenPuzzle;
            closeOpenPuzzle = null;
            close?.Invoke();
        }
    }

    // MULTIPLAYER: only the host can restart the level for everyone, so a joining player asks the host
    [Rpc(SendTo.Server)]
    public void RequestRestartRpc()
    {
        if (Multiplayer.Instance != null) { Multiplayer.Instance.RestartLevel(); }
    }

    // Public player input methods
    public void OnInteract(InputValue value)
    {
        Interact();
    }

    public void OnCancel(InputValue value)
    {
        CloseUI();
    }


    public void OnEscape()
    {
        Debug.Log("EscapePressed");
        MenuManager menuManager = FindAnyObjectByType<MenuManager>();
        menuManager.OpenInGameMenu();
        playerInput.SwitchCurrentActionMap("UI");
        onEscapePressed?.Invoke();
    }
}
