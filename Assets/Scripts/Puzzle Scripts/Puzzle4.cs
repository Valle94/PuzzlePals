using System.Collections;
using System.Collections.Generic;
using TMPro;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.UI;

// MULTIPLAYER NOTE:
// Player 1 (keyboard) types guesses on their computer, Player 2 (controller) sees the colors on theirs.
// The HOST keeps the secret word and checks guesses, and every "something changed on screen"
// moment goes through a Show...() method that updates both computers.
public class Puzzle4 : NetworkPuzzleBase
{
    [Header("Interface")]
    [SerializeField] Canvas playerMKCanvas;   // Player 1 (guesser) canvas
    [SerializeField] Canvas playerCCanvas;    // Player 2 (color observer) canvas
    [SerializeField] TimerManager timerManager;
    [SerializeField] AudioManager audioManager;

    [Header("Puzzle Params")]
    [SerializeField] private int maxGuesses = 6;
    [SerializeField] private int wordLength = 5;
    [SerializeField] private TextAsset wordListFile;
    [SerializeField] private TextAsset validGuessFile; // Optional; falls back to wordListFile

    [Header("Player 1 UI (Guesser)")]
    [SerializeField] private TMP_InputField guessInput;
    [SerializeField] private Button submitButton;
    [SerializeField] private TextMeshProUGUI[] remainingGuessesTexts;
    // Plain-text rows of previous guesses, row-major. e.g. 6 rows x 1 TMP_Text each,
    // or 6 rows x 5 letter TMP_Texts. Your call on visual style.
    [SerializeField] private TextMeshProUGUI[] player1LetterTiles;

    [Header("Player 2 UI (Colors Only)")]
    // Flat array: resultTiles[row * wordLength + col]
    [SerializeField] private Image[] player2ResultTiles;

    [Header("Tile Colors")]
    [SerializeField] private Color emptyColor = Color.gray;
    [SerializeField] private Color correctColor = new Color(0.42f, 0.65f, 0.31f); // Green
    [SerializeField] private Color presentColor = new Color(0.78f, 0.67f, 0.27f); // Yellow
    [SerializeField] private Color absentColor = new Color(0.31f, 0.31f, 0.31f); // Dark gray

    [Header("Audio")]
    [SerializeField] private AudioSource leftAudio;
    [SerializeField] private AudioSource rightAudio;
    [SerializeField] private AudioClip failSound;
    [SerializeField] private AudioClip successSound;
    [SerializeField] private AudioClip[] revealSounds; // [0]=absent, [1]=present, [2]=correct

    [Header("Door")]
    [SerializeField] private LevelExit levelExit;

    // --- Internal state ---
    private List<string> masterWordList = new List<string>();
    private HashSet<string> validGuesses = new HashSet<string>();

    private string masterWord;          // only known by the host when online
    private int currentRow = 0;         // kept in sync on both computers
    private bool guessInProgress = false;

    private enum State { Idle, PlayerGuessing, Won, Lost }
    private State currentState = State.Idle;   // kept in sync on both computers

    protected override Canvas PlayerOneCanvas => playerMKCanvas;
    protected override Canvas PlayerTwoCanvas => playerCCanvas;

    // Lifecycle
    void Start()
    {
        playerMKCanvas.GetComponent<Canvas>().enabled = false;
        playerCCanvas.GetComponent<Canvas>().enabled = false;
        guessInput.characterLimit = wordLength;
        if (guessInput.placeholder is TMP_Text placeholderText)
        {
            placeholderText.text = $"Enter guess...";
        }
        submitButton.GetComponentInChildren<TextMeshProUGUI>().text = "Submit";

        // Pressing Enter in the text box (or "Done" on the controller's on-screen keyboard)
        // does the same thing as clicking the Submit button
        guessInput.onSubmit.AddListener(HandleGuessInputSubmit);

        SetInputInteractable(false);
        LoadWordLists();
        ClearAllTiles();
        ClearAllGuessRows();
    }

    public void Interact(GameObject player)
    {
        if (player.CompareTag("Player1"))
        {
            playerMKCanvas.GetComponent<Canvas>().enabled = true;
            RequestStartNewRound();   // Player 1 opening the panel begins the round
        }
        else if (player.CompareTag("Player2"))
        {
            playerCCanvas.GetComponent<Canvas>().enabled = true;
        }

        TimerManager tm = FindAnyObjectByType<TimerManager>();
        if (tm)
        {
            tm.SetTimingEnabled(true);
        }
    }

    public void OnClose(GameObject player)
    {
        if (player.CompareTag("Player1"))
        {
            // Only the guesser (Player 1) leaving ends the round. Player 2 can close and
            // reopen the colors view without wiping Player 1's guesses.
            ResetPuzzle();
            playerMKCanvas.GetComponent<Canvas>().enabled = false;
        }
        else if (player.CompareTag("Player2"))
            playerCCanvas.GetComponent<Canvas>().enabled = false;
    }

    // ---------------------------------------------------------------
    // Requests (run on the computer where the player did something)
    // ---------------------------------------------------------------

    private void RequestStartNewRound()
    {
        if (HasPuzzleAuthority) { StartNewRound(); }
        else { StartRoundRpc(); }
    }

    [Rpc(SendTo.Server)]
    private void StartRoundRpc() => StartNewRound();

    [Rpc(SendTo.Server)]
    private void SubmitGuessRpc(string guess) => SubmitGuess(guess);

    [Rpc(SendTo.Server)]
    private void RequestResetRpc() => ResetPuzzle();

    private void HandleGuessInputSubmit(string text) => OnButtonPressed();

    public void OnButtonPressed()
    {
        if (currentState == State.PlayerGuessing) OnGuessSubmitted(); // already running
        else if (currentState == State.Lost) ResetPuzzle(); // already running
    }

    // Player 1 submits a guess (checked locally first, then sent to the host)
    private void OnGuessSubmitted()
    {
        if (currentState != State.PlayerGuessing) return;
        if (currentRow >= maxGuesses) return;

        string guess = guessInput.text.Trim().ToUpper();

        if (guess.Length != wordLength)
        {
            Debug.Log($"Word must be {wordLength} letters.");
            return;
        }
        if (!validGuesses.Contains(guess))
        {
            Debug.Log("Not a valid word.");
            leftAudio.PlayOneShot(failSound, 0.4f * audioManager.GetSFXVolume());
            return;
        }

        guessInput.text = string.Empty;
        SetInputInteractable(false);

        if (HasPuzzleAuthority) { SubmitGuess(guess); }
        else { SubmitGuessRpc(guess); }
    }

    // ---------------------------------------------------------------
    // Game logic (host only when online)
    // ---------------------------------------------------------------

    // Round setup
    private void StartNewRound()
    {
        if (currentState == State.PlayerGuessing) return; // already running
        GenerateMasterWord();
        currentRow = 0;
        currentState = State.PlayerGuessing;
        ShowRoundStarted();
    }

    private void GenerateMasterWord()
    {
        if (masterWordList.Count == 0)
        {
            Debug.LogError("Master word list is empty!");
            masterWord = "ERROR";
            return;
        }
        masterWord = masterWordList[Random.Range(0, masterWordList.Count)];
        Debug.Log($"Master Word: {masterWord}");
    }

    private void SubmitGuess(string guess)
    {
        if (currentState != State.PlayerGuessing) return;
        if (currentRow >= maxGuesses) return;
        if (guessInProgress) return;

        StartCoroutine(SubmitGuessRoutine(guess));
    }

    IEnumerator SubmitGuessRoutine(string guess)
    {
        guessInProgress = true;
        ShowInputInteractable(false);

        // Player 1 sees their guess immediately, as plain text, no colors.
        ShowGuessRow(currentRow, guess);

        // Player 2 sees the color pattern only — no letters on their tiles.
        int[] pattern = EvaluateGuess(masterWord, guess);
        yield return StartCoroutine(RevealRowRoutine(currentRow, pattern));

        guessInProgress = false;

        // Win?
        if (guess == masterWord)
        {
            //comment
            currentState = State.Won;
            UpdateRemainingUI();          // NEW
            rightAudio.PlayOneShot(successSound, 0.3f * audioManager.GetSFXVolume());
            levelExit.UnlockDoor();
            timerManager.SetTimingEnabled(false);
            ShowWon(currentRow);
            ReportSolved();   // unlocks the door on every computer
            yield break;
        }

        currentRow++;

        // Loss?
        if (currentRow >= maxGuesses)
        {
            currentState = State.Lost;
            Debug.Log($"Out of guesses. The word was {masterWord}.");
            leftAudio.PlayOneShot(failSound, 0.2f * audioManager.GetSFXVolume());
            rightAudio.PlayOneShot(failSound, 0.2f * audioManager.GetSFXVolume());
            submitButton.GetComponentInChildren<TextMeshProUGUI>().text = "Retry";
            SetInputInteractable(true);
            if (guessInput.placeholder is TMP_Text placeholderText)
            {
                placeholderText.text = $"The word was {masterWord}";
            }
            ShowLost(currentRow, masterWord);
            yield break;
        }

        ShowNextGuess(currentRow);
    }

    // Player 2 reveal — colors only, one tile at a time
    IEnumerator RevealRowRoutine(int row, int[] pattern)
    {
        for (int col = 0; col < wordLength; col++)
        {
            int idx = row * wordLength + col;
            if (idx >= player2ResultTiles.Length) yield break;

            ShowTile(idx, pattern[col]);

            yield return new WaitForSeconds(0.8f);
        }
        yield return new WaitForSeconds(0.15f);
    }

    protected override void OnSolved()
    {
        levelExit.UnlockDoor();
    }

    private Color PatternToColor(int value) => value switch
    {
        2 => correctColor,
        1 => presentColor,
        _ => absentColor
    };

    // Standard Wordle scoring — correct for duplicate letters
    private int[] EvaluateGuess(string target, string guess)
    {
        int len = wordLength;
        int[] result = new int[len];
        bool[] targetUsed = new bool[len];

        // Greens first
        for (int i = 0; i < len; i++)
            if (guess[i] == target[i]) { result[i] = 2; targetUsed[i] = true; }

        // Then yellows against remaining unused target letters
        for (int i = 0; i < len; i++)
        {
            if (result[i] == 2) continue;
            for (int j = 0; j < len; j++)
            {
                if (targetUsed[j]) continue;
                if (guess[i] == target[j])
                {
                    result[i] = 1;
                    targetUsed[j] = true;
                    break;
                }
            }
        }
        return result;
    }

    // Reset & clear
    public void ResetPuzzle()
    {
        // Online, only the host resets; everyone else asks the host to do it
        if (!HasPuzzleAuthority) { RequestResetRpc(); return; }

        StopAllCoroutines();
        guessInProgress = false;
        currentState = State.Idle;
        currentRow = 0;
        masterWord = null;
        ShowReset();
    }

    // ---------------------------------------------------------------
    // Visuals: Show...() updates this computer offline, or both computers online
    // ---------------------------------------------------------------

    private void ShowRoundStarted()
    {
        if (IsNetworked) { RoundStartedRpc(); } else { ApplyRoundStarted(); }
    }

    [Rpc(SendTo.ClientsAndHost)]
    private void RoundStartedRpc() => ApplyRoundStarted();

    private void ApplyRoundStarted()
    {
        currentState = State.PlayerGuessing;
        currentRow = 0;
        submitButton.GetComponentInChildren<TextMeshProUGUI>().text = "Submit";
        SetInputInteractable(true);
        UpdateRemainingUI();          // NEW
    }

    private void ShowInputInteractable(bool state)
    {
        if (IsNetworked) { InputInteractableRpc(state); } else { SetInputInteractable(state); }
    }

    [Rpc(SendTo.ClientsAndHost)]
    private void InputInteractableRpc(bool state) => SetInputInteractable(state);

    private void ShowGuessRow(int row, string guess)
    {
        if (IsNetworked) { GuessRowRpc(row, guess); } else { WriteGuessToPlayer1Grid(row, guess); }
    }

    [Rpc(SendTo.ClientsAndHost)]
    private void GuessRowRpc(int row, string guess) => WriteGuessToPlayer1Grid(row, guess);

    private void ShowTile(int idx, int value)
    {
        if (IsNetworked) { TileRpc(idx, value); } else { ApplyTile(idx, value); }
    }

    [Rpc(SendTo.ClientsAndHost)]
    private void TileRpc(int idx, int value) => ApplyTile(idx, value);

    private void ApplyTile(int idx, int value)
    {
        Image tile = player2ResultTiles[idx];
        tile.color = PatternToColor(value);

        int soundIdx = Mathf.Clamp(value, 0, 2);
        if (revealSounds != null && soundIdx < revealSounds.Length && revealSounds[soundIdx] != null)
            rightAudio.PlayOneShot(revealSounds[soundIdx], 0.4f);
    }

    private void ShowWon(int row)
    {
        if (IsNetworked) { WonRpc(row); } else { ApplyWon(row); }
    }

    [Rpc(SendTo.ClientsAndHost)]
    private void WonRpc(int row) => ApplyWon(row);

    private void ApplyWon(int row)
    {
        currentState = State.Won;
        currentRow = row;
        UpdateRemainingUI();          // NEW
        rightAudio.PlayOneShot(successSound, 0.3f);
    }

    private void ShowLost(int row, string word)
    {
        if (IsNetworked) { LostRpc(row, word); } else { ApplyLost(row, word); }
    }

    [Rpc(SendTo.ClientsAndHost)]
    private void LostRpc(int row, string word) => ApplyLost(row, word);

    private void ApplyLost(int row, string word)
    {
        currentState = State.Lost;
        currentRow = row;
        UpdateRemainingUI();          // NEW
        leftAudio.PlayOneShot(failSound, 0.2f);
        rightAudio.PlayOneShot(failSound, 0.2f);
        submitButton.GetComponentInChildren<TextMeshProUGUI>().text = "Retry";
        SetInputInteractable(true);
        if (guessInput.placeholder is TMP_Text placeholderText)
        {
            placeholderText.text = $"The word was {word}";
        }
    }

    private void ShowNextGuess(int row)
    {
        if (IsNetworked) { NextGuessRpc(row); } else { ApplyNextGuess(row); }
    }

    [Rpc(SendTo.ClientsAndHost)]
    private void NextGuessRpc(int row) => ApplyNextGuess(row);

    private void ApplyNextGuess(int row)
    {
        currentState = State.PlayerGuessing;
        currentRow = row;
        SetInputInteractable(true);
        UpdateRemainingUI();          // NEW
    }

    private void ShowReset()
    {
        if (IsNetworked) { ResetRpc(); } else { ApplyReset(); }
    }

    [Rpc(SendTo.ClientsAndHost)]
    private void ResetRpc() => ApplyReset();

    private void ApplyReset()
    {
        currentState = State.Idle;
        currentRow = 0;
        submitButton.GetComponentInChildren<TextMeshProUGUI>().text = "Submit";
        SetInputInteractable(true);
        guessInput.text = string.Empty;
        if (guessInput.placeholder is TMP_Text placeholderText)
        {
            placeholderText.text = $"Enter guess...";
        }
        ClearAllTiles();
        ClearAllGuessRows();
        UpdateRemainingUI();
    }

    private void ClearAllTiles()
    {
        if (player2ResultTiles == null) return;
        foreach (var tile in player2ResultTiles)
            if (tile != null) tile.color = emptyColor;
    }

    private void ClearAllGuessRows()
    {
        if (player1LetterTiles == null) return;
        foreach (var cell in player1LetterTiles)
            if (cell != null) cell.text = string.Empty;
    }

    // Helpers
    private void SetInputInteractable(bool state)
    {
        if (guessInput != null) guessInput.interactable = state;
        if (submitButton != null) submitButton.interactable = state;
        if (state) guessInput.ActivateInputField();
    }

    private void UpdateRemainingUI()
    {
        if (remainingGuessesTexts == null) return;

        if (currentState == State.Won)
            foreach (TextMeshProUGUI textfield in remainingGuessesTexts)
                textfield.text = "Solved!";
        else if (currentState == State.Lost)
            foreach (TextMeshProUGUI textfield in remainingGuessesTexts)
                textfield.text = "0 Guesses Remaining";
        else
            foreach (TextMeshProUGUI textfield in remainingGuessesTexts)
                textfield.text = $"{maxGuesses - currentRow} Guesses Remaining";
    }

    private void WriteGuessToPlayer1Grid(int row, string guess)
    {
        for (int col = 0; col < wordLength; col++)
        {
            int idx = row * wordLength + col;
            if (idx >= player1LetterTiles.Length) return;
            if (player1LetterTiles[idx] == null) continue;
            player1LetterTiles[idx].text = guess[col].ToString();
        }
    }

    // Word list loading
    private void LoadWordLists()
    {
        if (wordListFile != null)
        {
            foreach (var w in wordListFile.text.Split(
                new[] { '\r', '\n' }, System.StringSplitOptions.RemoveEmptyEntries))
            {
                string word = w.Trim().ToUpper();
                if (word.Length == wordLength) masterWordList.Add(word);
            }
        }
        else Debug.LogError("No master word list assigned!");

        TextAsset source = validGuessFile != null ? validGuessFile : wordListFile;
        if (source != null)
        {
            foreach (var w in source.text.Split(
                new[] { '\r', '\n' }, System.StringSplitOptions.RemoveEmptyEntries))
            {
                string word = w.Trim().ToUpper();
                if (word.Length == wordLength) validGuesses.Add(word);
            }
        }
    }
}
