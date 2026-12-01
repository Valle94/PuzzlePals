using UnityEngine;
using TMPro;
using System.Collections.Generic;
using UnityEngine.UI;
using Unity.Netcode;

public class Puzzle2 : NetworkPuzzleBase
{
    [Header("Player One")]
    [SerializeField] Canvas playerMKCanvas;
    [SerializeField] GameObject panelOne;
    [SerializeField] GameObject panelTwo;
    [SerializeField] TMP_Dropdown gridSizeDropdown;
    [SerializeField] TMP_Dropdown shadedAmountDropDown;
    [SerializeField] Transform playerOneGridParent;


    [Header("Player Two")]
    [SerializeField] Canvas playerCCanvas;
    [SerializeField] Transform playerTwoGridParent;

    [Header("Grid")]
    [SerializeField] GameObject gridButtonPrefab;

    [Header("Door")]
    [SerializeField] private LevelExit levelExit;
    [SerializeField] private AudioManager audioManager;

    [Header("Puzzle Data")]
    [SerializeField] bool completePuzzle = false;
    private int gridSize;
    private int shadedAmount;
    private List<int> correctShadedSquares = new List<int>();
    private List<int> playerShadedSquares = new List<int>();

    private bool playerOneGridCreated = false;

    // MULTIPLAYER: the host picks a random "seed" number and shares it. Both computers
    // build the puzzle from the same seed, so they get the exact same grid.
    private readonly NetworkVariable<int> sharedSeed = new NetworkVariable<int>(0);
    private int builtSeed = 0;
    private readonly List<GameObject> spawnedSquares = new List<GameObject>();

    protected override Canvas PlayerOneCanvas => playerMKCanvas;
    protected override Canvas PlayerTwoCanvas => playerCCanvas;

    private void GeneratePuzzle(System.Random rng)
    {
        // Randomly chooses a grid size of a 2x2, 3x3, or 4x4
        gridSize = rng.Next(2, 5);

        // get total number of buttons needed
        int totalSquares = gridSize * gridSize;

        // Randomly choose how many squares are shaded
        shadedAmount = rng.Next(1, Mathf.Min(totalSquares, 6) + 1);

        correctShadedSquares.Clear();

        // Keep choosing random squares
        while (correctShadedSquares.Count < shadedAmount)
        {
            int randomSquare = rng.Next(0, totalSquares);

            if (!correctShadedSquares.Contains(randomSquare))
            {
                correctShadedSquares.Add(randomSquare);
            }
        }

        Debug.Log("Grid Size: " + gridSize + "x" + gridSize);
        Debug.Log("Shaded Squares: " + shadedAmount);
    }

    // Builds (or rebuilds) the whole puzzle from a seed
    private void BuildPuzzle(int seed)
    {
        if (seed == builtSeed) { return; }
        builtSeed = seed;

        // Remove any squares made from an earlier seed
        foreach (GameObject square in spawnedSquares)
        {
            if (square != null) { Destroy(square); }
        }
        spawnedSquares.Clear();
        playerShadedSquares.Clear();
        playerOneGridCreated = false;

        GeneratePuzzle(new System.Random(seed));
        CreatePlayerTwoGrid();
    }

    private void CreatePlayerOneGrid()
    {
        playerShadedSquares.Clear();

        GridLayoutGroup gridLayout =
            playerOneGridParent.GetComponent<GridLayoutGroup>();

        gridLayout.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
        gridLayout.constraintCount = gridSize;

        int totalSquares = gridSize * gridSize;

        for (int i = 0; i < totalSquares; i++)
        {
            GameObject square =
                Instantiate(gridButtonPrefab, playerOneGridParent);
            spawnedSquares.Add(square);

            Button button = square.GetComponent<Button>();

            button.interactable = true;
            button.image.color = Color.white;

            int squareIndex = i;

            button.onClick.AddListener(() =>
                ToggleSquare(squareIndex, button));
        }
    }


    private void CreatePlayerTwoGrid()
    {
        GridLayoutGroup gridLayout = playerTwoGridParent.GetComponent<GridLayoutGroup>();

        gridLayout.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
        gridLayout.constraintCount = gridSize;

        int totalSquares = gridSize * gridSize;

        for (int i = 0; i < totalSquares; i++)
        {
            GameObject square =
                Instantiate(gridButtonPrefab, playerTwoGridParent);
            spawnedSquares.Add(square);

            Button button = square.GetComponent<Button>();

            // Player 2 cannot click these
            button.interactable = false;

            // Check whether this square should be shaded
            if (correctShadedSquares.Contains(i))
            {
                button.image.color = Color.red;
            }
            else
            {
                button.image.color = Color.white;
            }
        }
    }

    private void ToggleSquare(int index, Button button)
    {
        if (playerShadedSquares.Contains(index))
        {
            playerShadedSquares.Remove(index);
            button.image.color = Color.white;
        }
        else
        {
            playerShadedSquares.Add(index);
            button.image.color = Color.red;
        }
    }

    public void SubmitGrid()
    {

        if (completePuzzle || IsSolved)
        {
            return;
        }


        if (playerShadedSquares.Count != correctShadedSquares.Count)
        {
            audioManager.PlayIncorrectAnswer();
            Debug.Log("Incorrect pattern!");
            return;
        }

        foreach (int square in correctShadedSquares)
        {
            if (!playerShadedSquares.Contains(square))
            {
                audioManager.PlayIncorrectAnswer();
                Debug.Log("Incorrect pattern!");
                return;
            }
        }

        ReportSolved();   // tells every computer the puzzle is done
    }

    // Runs on BOTH computers when the puzzle is solved
    protected override void OnSolved()
    {
        completePuzzle = true;

        levelExit.UnlockDoor();
        playerCCanvas.GetComponent<Canvas>().enabled = (false);
        playerMKCanvas.GetComponent<Canvas>().enabled = (false);
        CloseLocalPlayersUI();

        Debug.Log("PUZZLE TWO COMPLETE!");
    }

    public void SubmitQuestions()
    {
        // Assumes dropdown options are 2x2, 3x3, 4x4
        int selectedGridSize = gridSizeDropdown.value + 2;

        // Assumes shaded amount options start at 1
        int selectedShadedAmount = shadedAmountDropDown.value + 1;

        if (selectedGridSize == gridSize &&
    selectedShadedAmount == shadedAmount)
        {
            audioManager.PlayDoorUnlock();
            Debug.Log("Correct answers!");

            panelOne.SetActive(false);
            panelTwo.SetActive(true);

            if (!playerOneGridCreated)
            {
                CreatePlayerOneGrid();
                playerOneGridCreated = true;
            }
        }
        else
        {
            audioManager.PlayIncorrectAnswer();
            Debug.Log("Incorrect answers! Try again.");
        }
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
        }
    }

    public void OnClose(GameObject player)
    {
        if (player.CompareTag("Player1"))
        {
            playerMKCanvas.GetComponent<Canvas>().enabled = (false);
        }

        else if (player.CompareTag("Player2"))
        {
            playerCCanvas.GetComponent<Canvas>().enabled = (false);
        }
    }


    // Start is called once before the first execution of Update after the MonoBehaviour is created
    void Start()
    {

        // Double checks the canvas for both players are off
        playerMKCanvas.GetComponent<Canvas>().enabled = (false);
        playerCCanvas.GetComponent<Canvas>().enabled = (false);

        // Offline: build a random puzzle now. Online: the host shares a seed in OnPuzzleNetworkSpawn.
        if (!IsSpawned)
        {
            BuildPuzzle(Random.Range(1, int.MaxValue));
        }
    }

    protected override void OnPuzzleNetworkSpawn()
    {
        if (IsServer && sharedSeed.Value == 0)
        {
            sharedSeed.Value = Random.Range(1, int.MaxValue);
        }

        sharedSeed.OnValueChanged += HandleSeedChanged;
        if (sharedSeed.Value != 0) { BuildPuzzle(sharedSeed.Value); }
    }

    protected override void OnPuzzleNetworkDespawn()
    {
        sharedSeed.OnValueChanged -= HandleSeedChanged;
    }

    private void HandleSeedChanged(int previousValue, int newValue)
    {
        if (newValue != 0) { BuildPuzzle(newValue); }
    }

    // Update is called once per frame
    void Update()
    {

    }
}
