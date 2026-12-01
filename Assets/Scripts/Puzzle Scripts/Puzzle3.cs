using System.Collections;
using System.Collections.Generic;
using System.Threading.Tasks;
using TMPro;
using Unity.Netcode;
using Unity.VisualScripting;
using UnityEngine;
using UnityEngine.UI;

// MULTIPLAYER NOTE:
// Player 2 (controller) watches the sequence on their computer, Player 1 (keyboard) clicks it
// back on theirs. So the HOST runs the game logic, and every "something changed on screen"
// moment goes through a Show...() method that updates both computers.
public class Puzzle3 : NetworkPuzzleBase
{
    [Header("Interface")]
    [SerializeField] Canvas playerMKCanvas;
    [SerializeField] Canvas playerCCanvas;
    [SerializeField] TextMeshProUGUI[] progressTexts;
    [SerializeField] Sprite[] darkImages;
    [SerializeField] Sprite[] litImages;
    [SerializeField] AudioManager audioManager;

    [Header("Puzzle Params")]
    [SerializeField] private int maxSequenceLength = 5;
    [SerializeField] private float flashDuration = 0.6f;
    [SerializeField] private float delayBetweenFlashes = 0.3f;

    [Header("Puzzle Objects")]
    [SerializeField] private Button[] playerOneButtons; // Assign your 4 color buttons here in inspector (0 to 3)
    [SerializeField] private Button[] playerTwoButtons; // Assign your 4 color buttons here in inspector (0 to 3)
    [SerializeField] private Button readyButton;

    [Header("Audio")]
    [SerializeField] private AudioSource leftAudio;
    [SerializeField] private AudioSource rightAudio;
    [SerializeField] AudioClip failSound;
    [SerializeField] private AudioClip[] buttonSounds;

    [Header("Door")]
    [SerializeField] private LevelExit levelExit;

    private List<int> masterSequence = new List<int>();
    private List<int> userSequence = new List<int>();

    private enum State { WaitingToStart, PlayingSequence, WaitingForPlayer, Failed, Completed }
    private State currentState = State.WaitingToStart;   // only used by the host when online

    // MULTIPLAYER: Player 2's canvas only opens on Player 2's computer, so the Ready button
    // (which is on Player 1's canvas) can't check it directly. Player 2's computer reports
    // whether they have the puzzle open, and everyone can read it.
    private readonly NetworkVariable<bool> playerTwoWatching = new NetworkVariable<bool>(false);

    protected override Canvas PlayerOneCanvas => playerMKCanvas;
    protected override Canvas PlayerTwoCanvas => playerCCanvas;

    void Start()
    {
        // Double checks the canvas for both players are off
        playerMKCanvas.GetComponent<Canvas>().enabled = (false);
        playerCCanvas.GetComponent<Canvas>().enabled = (false);
        SetButtonsInteractable(false);
    }

    public void Interact(GameObject player)
    {
        Debug.Log(player.tag);
        if (player.CompareTag("Player1"))
        {
            Debug.Log(player.CompareTag("Player1"));
            playerMKCanvas.GetComponent<Canvas>().enabled = (true);
        }
        else if (player.CompareTag("Player2"))
        {
            playerCCanvas.enabled = true;
            SetPlayerTwoWatching(true);
        }
    }

    public void OnClose(GameObject player)
    {
        ResetPuzzle();
        if (player.CompareTag("Player1"))
        {
            playerMKCanvas.GetComponent<Canvas>().enabled = (false);
        }
        else if (player.CompareTag("Player2"))
        {
            playerCCanvas.GetComponent<Canvas>().enabled = (false);
            SetPlayerTwoWatching(false);
        }
    }

    // Online: tells the host whether Player 2 has the puzzle open
    private void SetPlayerTwoWatching(bool watching)
    {
        if (!IsSpawned)
        {
            WarnIfNotSynced();
            return;
        }

        Debug.Log($"Puzzle 3: telling the host Player 2 watching = {watching}");
        if (IsServer) { playerTwoWatching.Value = watching; }
        else { SetPlayerTwoWatchingRpc(watching); }
    }

    [Rpc(SendTo.Server)]
    private void SetPlayerTwoWatchingRpc(bool watching)
    {
        Debug.Log($"Puzzle 3 (host): Player 2 watching = {watching}");
        playerTwoWatching.Value = watching;
    }

    // If we're in an online game but this puzzle isn't networked here, the two computers
    // couldn't match up the puzzle objects in the scene.
    private void WarnIfNotSynced()
    {
        if (NetworkManager.Singleton != null && NetworkManager.Singleton.IsListening)
        {
            Debug.LogError("Puzzle 3 is NOT networked on this computer even though we're online. " +
                "Both computers must run the exact same version of the game (same code + same saved scene).");
        }
    }

    // Offline: Player 2's canvas is on this computer. Online: use what Player 2's computer reported.
    private bool IsPlayerTwoWatching => IsSpawned ? playerTwoWatching.Value : playerCCanvas.enabled;

    // ---------------------------------------------------------------
    // Player input (runs on the computer where the button was clicked)
    // ---------------------------------------------------------------

    public void ReadyButtonClicked()
    {
        if (!IsSpawned) { WarnIfNotSynced(); }

        if (!IsPlayerTwoWatching)
        {
            Debug.Log("Puzzle 3: Player 2 needs to open the puzzle before you can start.");
            return;
        }

        if (HasPuzzleAuthority) { StartGame(); }
        else { RequestStartRpc(); }
    }

    // This is hooked up to each button in the editor
    public void OnPlayerClickButton(int index)
    {
        if (HasPuzzleAuthority) { HandlePlayerClick(index); }
        else { PlayerClickRpc(index); }
    }

    [Rpc(SendTo.Server)]
    private void RequestStartRpc() => StartGame();

    [Rpc(SendTo.Server)]
    private void PlayerClickRpc(int index) => HandlePlayerClick(index);

    [Rpc(SendTo.Server)]
    private void RequestResetRpc() => ResetPuzzle();

    // ---------------------------------------------------------------
    // Game logic (host only when online)
    // ---------------------------------------------------------------

    private void StartGame()
    {
        if (currentState != State.WaitingToStart) { return; }   // already running

        currentState = State.PlayingSequence;
        ShowReadyButton(false, "Begin!");
        StartCoroutine(RunSimonGame());
    }

    IEnumerator RunSimonGame()
    {
        GenerateMasterSequence();

        // Play progressively longer sequences
        for (int currentLength = 1; currentLength <= masterSequence.Count; currentLength++)
        {
            userSequence.Clear();

            ShowStage(currentLength);

            // Play the sequence for the current round length
            yield return StartCoroutine(PlaySequenceRoutine(currentLength));

            // Wait for the player to match it step-by-step
            yield return StartCoroutine(GetPlayerResponseRoutine(currentLength));

            if (currentState == State.Failed)
            {
                Debug.Log("Game Over! You entered the wrong sequence.");
                SetButtonsInteractable(false);
                leftAudio.PlayOneShot(failSound, 0.4f * audioManager.GetSFXVolume());
                rightAudio.PlayOneShot(failSound, 0.4f * audioManager.GetSFXVolume());
                ShowFailed();

                ResetPuzzle();
            }

            // Brief pause between rounds
            yield return new WaitForSeconds(1.0f);
        }

        currentState = State.Completed;
        CompletePuzzle();
    }

    private void CompletePuzzle()
    {
        Debug.Log("Puzzle Completed Successfully!");
        ShowReadyButton(false, "Well Done!");
        ReportSolved();   // unlocks the door on every computer
    }

    protected override void OnSolved()
    {
        levelExit.UnlockDoor();
    }

    IEnumerator PlaySequenceRoutine(int length)
    {
        currentState = State.PlayingSequence;
        Debug.Log($"--- Round Length: {length} ---");

        // Disable buttons while computer is playing
        ShowButtonsInteractable(false);

        yield return new WaitForSeconds(2.0f);

        for (int i = 0; i < length; i++)
        {
            int btnIndex = masterSequence[i];

            // Flash the button on Player 2's side (Visual/Audio cue)
            ShowFlash(btnIndex, true);
            yield return new WaitForSeconds(flashDuration);

            yield return new WaitForSeconds(delayBetweenFlashes);
        }

        // Re-enable buttons for the player's turn
        SetButtonsInteractable(true);
    }

    IEnumerator FlashButtonRoutine(int index)
    {
        // If the computer is playing the sequence, adjust Player2 buttons
        if (currentState == State.PlayingSequence)
        {
            Image image = playerTwoButtons[index].GetComponent<Image>();
            image.sprite = litImages[index];

            rightAudio.PlayOneShot(buttonSounds[index], 1.5f * audioManager.GetSFXVolume());

            yield return new WaitForSeconds(flashDuration);

            image.sprite = darkImages[index];
        }
        // If the Player1 is clicking the buttons, adjust Player1 buttons
        else if (currentState == State.WaitingForPlayer)
        {
            Image image = playerOneButtons[index].GetComponent<Image>();
            image.sprite = litImages[index];

            leftAudio.PlayOneShot(buttonSounds[index], 1.5f * audioManager.GetSFXVolume());

            yield return new WaitForSeconds(flashDuration);

            image.sprite = darkImages[index];
        }
        ShowButtonsInteractable(true);
    }

    IEnumerator GetPlayerResponseRoutine(int length)
    {
        currentState = State.WaitingForPlayer;
        Debug.Log("Waiting for player input...");

        // We wait until the user has entered enough inputs for this round length
        // The actual validation happens live inside HandlePlayerClick()
        yield return new WaitUntil(() => userSequence.Count == length || currentState == State.Failed);

        if (currentState == State.Failed)
        {
            Debug.Log("Wrong input! Resetting puzzle...");
            yield break;
        }
    }

    private void HandlePlayerClick(int index)
    {
        if (currentState != State.WaitingForPlayer) return;

        userSequence.Add(index);
        ShowFlash(index, false); // Give immediate feedback on click (Player 1's side)

        int currentIndex = userSequence.Count - 1;

        // Check if the player clicked the correct button for this step
        if (userSequence[currentIndex] != masterSequence[currentIndex])
        {
            currentState = State.Failed;
            ShowButtonsInteractable(false);
        }
        else
        {
            Debug.Log($"Correct step! Clicked {index}, expected {masterSequence[currentIndex]} ({userSequence.Count} so far)");
        }
    }

    public void ResetPuzzle()
    {
        // Online, only the host resets; everyone else asks the host to do it
        if (!HasPuzzleAuthority) { RequestResetRpc(); return; }

        // Stop any running coroutines just in case
        StopAllCoroutines();

        currentState = State.WaitingToStart;
        userSequence.Clear();

        ShowReset();
    }

    void GenerateMasterSequence()
    {
        masterSequence.Clear();
        for (int i = 0; i < maxSequenceLength; i++)
        {
            masterSequence.Add(Random.Range(0, playerOneButtons.Length));
        }
        Debug.Log($"Master Sequence Generated: {string.Join(", ", masterSequence)}");
    }

    // ---------------------------------------------------------------
    // Visuals: Show...() updates this computer offline, or both computers online
    // ---------------------------------------------------------------

    private void ShowFlash(int index, bool playerTwoSide)
    {
        if (IsNetworked) { FlashRpc(index, playerTwoSide); }
        else { StartCoroutine(FlashButtonRoutine(index, playerTwoSide)); }
    }

    [Rpc(SendTo.ClientsAndHost)]
    private void FlashRpc(int index, bool playerTwoSide) => StartCoroutine(FlashButtonRoutine(index, playerTwoSide));

    IEnumerator FlashButtonRoutine(int index, bool playerTwoSide)
    {
        // The computer playing the sequence lights Player2 buttons,
        // Player1 clicking lights Player1 buttons
        Button[] buttons = playerTwoSide ? playerTwoButtons : playerOneButtons;
        AudioSource audioSource = playerTwoSide ? rightAudio : leftAudio;

        Image image = buttons[index].GetComponent<Image>();
        image.sprite = litImages[index];

        audioSource.PlayOneShot(buttonSounds[index], 1.5f);

        yield return new WaitForSeconds(flashDuration);

        image.sprite = darkImages[index];
    }

    private void ShowButtonsInteractable(bool state)
    {
        if (IsNetworked) { ButtonsInteractableRpc(state); }
        else { SetButtonsInteractable(state); }
    }

    [Rpc(SendTo.ClientsAndHost)]
    private void ButtonsInteractableRpc(bool state) => SetButtonsInteractable(state);

    private void SetButtonsInteractable(bool state)
    {
        foreach (Button button in playerOneButtons)
        {
            button.interactable = state;
        }
    }

    private void ShowStage(int currentLength)
    {
        if (IsNetworked) { StageRpc(currentLength); }
        else { ApplyStage(currentLength); }
    }

    [Rpc(SendTo.ClientsAndHost)]
    private void StageRpc(int currentLength) => ApplyStage(currentLength);

    private void ApplyStage(int currentLength)
    {
        foreach (TextMeshProUGUI text in progressTexts)
        {
            text.text = $"Current Stage: {currentLength} / {maxSequenceLength}";
        }
    }

    private void ShowReadyButton(bool buttonEnabled, string label)
    {
        if (IsNetworked) { ReadyButtonRpc(buttonEnabled, label); }
        else { ApplyReadyButton(buttonEnabled, label); }
    }

    [Rpc(SendTo.ClientsAndHost)]
    private void ReadyButtonRpc(bool buttonEnabled, string label) => ApplyReadyButton(buttonEnabled, label);

    private void ApplyReadyButton(bool buttonEnabled, string label)
    {
        readyButton.enabled = buttonEnabled;
        readyButton.GetComponentInChildren<TextMeshProUGUI>().text = label;
    }

    private void ShowFailed()
    {
        if (IsNetworked) { FailedRpc(); }
        else { ApplyFailed(); }
    }

    [Rpc(SendTo.ClientsAndHost)]
    private void FailedRpc() => ApplyFailed();

    private void ApplyFailed()
    {
        SetButtonsInteractable(false);
        leftAudio.PlayOneShot(failSound, 0.4f);
        rightAudio.PlayOneShot(failSound, 0.4f);
    }

    private void ShowReset()
    {
        if (IsNetworked) { ResetRpc(); }
        else { ApplyReset(); }
    }

    [Rpc(SendTo.ClientsAndHost)]
    private void ResetRpc() => ApplyReset();

    private void ApplyReset()
    {
        // The host already stopped its coroutines in ResetPuzzle(). Other computers
        // stop any button flashes that are still playing.
        if (IsNetworked && !IsServer) { StopAllCoroutines(); }

        for (int i = 0; i < playerOneButtons.Length; i++)
        {
            Image image = playerOneButtons[i].GetComponent<Image>();
            image.sprite = darkImages[i];
        }

        foreach (TextMeshProUGUI text in progressTexts)
            {
                text.text = string.Empty;
            }

        readyButton.enabled = true;
        readyButton.GetComponentInChildren<TextMeshProUGUI>().text = "Ready?";
    }

}
