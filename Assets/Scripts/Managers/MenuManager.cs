using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;

public class MenuManager : MonoBehaviour
{
    [SerializeField] List<GameObject> panels;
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
}
