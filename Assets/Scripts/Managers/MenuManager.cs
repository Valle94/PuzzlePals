using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;

public class MenuManager : MonoBehaviour
{
    [SerializeField] List<GameObject> panels;

    [Header("Local Multiplayer (optional)")]
    [Tooltip("The Player 1 (keyboard & mouse) character placed in the scene. If empty, it is found by its 'Player1' tag.")]
    [SerializeField] PlayerMovement localPlayer1;
    [Tooltip("The Player 2 (controller) character placed in the scene. If empty, it is found by its 'Player2' tag.")]
    [SerializeField] PlayerMovement localPlayer2;
    // Start is called once before the first execution of Update after the MonoBehaviour is created
    void Start()
    {
        // MULTIPLAYER: after an online restart the player is already in the game, so skip the main menu
        if (Multiplayer.Instance != null && Multiplayer.Instance.LocalPlayer != null)
        {
            CloseAllPanels();
            return;
        }

        foreach (GameObject panel in panels)
        {
            if (panel.name == "MainMenuPanel") { panel.SetActive(true); }
            else { panel.SetActive(false); }
        }
    }

    // Update is called once per frame
    void Update()
    {

    }

    public void QuitGame()
    {
        Application.Quit();
#if UNITY_EDITOR
        Debug.Log("Quit Game Pressed");
#endif
    }

    public void OpenInGameMenu()
    {
        CursorManager cursorManager = FindAnyObjectByType<CursorManager>();
        cursorManager.ShowCursor();

        foreach (GameObject panel in panels)
        {
            if (panel.name == "InGamePanel") { panel.SetActive(true); }
            else { panel.SetActive(false); }
        }
    }

    // MULTIPLAYER: hides every menu panel (used when your player spawns into an online game)
    public void CloseAllPanels()
    {
        foreach (GameObject panel in panels)
        {
            panel.SetActive(false);
        }
    }

    // MULTIPLAYER: hook the in-game "Resume" button to this. It finds the player at this
    // computer by itself, so it works even though players are spawned at runtime.
    public void ResumeGame()
    {
        CloseAllPanels();

        CursorManager cursorManager = FindAnyObjectByType<CursorManager>();
        if (cursorManager != null) { cursorManager.HideCursor(); }

        // Only the local player's PlayerInput is enabled when online
        foreach (PlayerInput input in FindObjectsByType<PlayerInput>())
        {
            if (!input.enabled) { continue; }

            input.SwitchCurrentActionMap("Player");
            if (input.TryGetComponent(out PlayerMovement movement)) { movement.enabled = true; }
            if (input.TryGetComponent(out PlayerInteraction interaction)) { interaction.enabled = true; }
        }
    }

    // MULTIPLAYER: hook a "Leave Game" button to this
    public void LeaveOnlineGame()
    {
        if (Multiplayer.Instance != null) { Multiplayer.Instance.LeaveGame(); }
    }

    // ---------------------------------------------------------------
    // LOCAL MULTIPLAYER (two players on one computer, two monitors)
    // ---------------------------------------------------------------

    // Hook the "Local" play button to this (and nothing else).
    //
    // The two players placed in the scene stay switched OFF until this runs. They have to,
    // because they have NetworkObjects: if they were on when someone hosts an online game,
    // Netcode would spawn them as extra players for the host.
    public void StartLocalGame()
    {
        if (Multiplayer.Instance != null && Multiplayer.Instance.IsConnected)
        {
            Debug.LogWarning("[Local] Already in an online game, can't start a local game.");
            return;
        }

        PlayerMovement player1 = localPlayer1 != null ? localPlayer1 : FindScenePlayer("Player1");
        PlayerMovement player2 = localPlayer2 != null ? localPlayer2 : FindScenePlayer("Player2");
        if (player1 == null || player2 == null)
        {
            Debug.LogError("[Local] Couldn't find the Player1 and Player2 characters in the scene. " +
                "Drag them into 'Local Player 1/2' on the MenuManager.");
            return;
        }

        CloseAllPanels();

        // Player 2 plays on the second monitor
        MultiDisplayManager displays = FindAnyObjectByType<MultiDisplayManager>();
        if (displays != null) { displays.StartSecondDisplay(); }

        // Keyboard player first, so it takes the keyboard & mouse and Player 2 gets the controller
        ActivateLocalPlayer(player1);
        ActivateLocalPlayer(player2);

        CursorManager cursorManager = FindAnyObjectByType<CursorManager>();
        if (cursorManager != null) { cursorManager.HideCursor(); }

        TimerManager timer = FindAnyObjectByType<TimerManager>();
        if (timer != null) { timer.SetTimingEnabled(true); }

        Debug.Log($"[Local] Local game started: '{player1.name}' and '{player2.name}'.");
    }

    // Finds a player character that was placed in the scene (even if it is switched off),
    // ignoring the ones Netcode creates for online games.
    private static PlayerMovement FindScenePlayer(string tag)
    {
        foreach (PlayerMovement player in FindObjectsByType<PlayerMovement>(FindObjectsInactive.Include))
        {
            if (player.CompareTag(tag) && !player.IsSpawned && player.gameObject.scene.IsValid())
            {
                return player;
            }
        }
        return null;
    }

    private static void ActivateLocalPlayer(PlayerMovement player)
    {
        player.gameObject.SetActive(true);

        // PlayerInput starts off on the prefabs (needed for online), so turn it on here
        PlayerInput input = player.GetComponent<PlayerInput>();
        if (input != null)
        {
            input.enabled = true;
            input.SwitchCurrentActionMap("Player");
        }

        player.enabled = true;
        if (player.TryGetComponent(out PlayerInteraction interaction)) { interaction.enabled = true; }
    }
}
