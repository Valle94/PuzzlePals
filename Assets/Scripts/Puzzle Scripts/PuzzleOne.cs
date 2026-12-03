using UnityEngine;
using TMPro;
using System.Collections.Generic;
using Unity.Netcode;


public class PuzzleOne : NetworkPuzzleBase
{
    [Header("Text Fields")]
    [SerializeField] private TMP_InputField ansText;
    [SerializeField] private TMP_Text ranShapetext;

    [Header("Player Canvas")]
    [SerializeField] private Canvas playerMKCanvas;
    [SerializeField] private Canvas playerCCanvas;

    [Header("Level Exit")]
    [SerializeField] private LevelExit levelExit;
    [SerializeField] private AudioManager audioManager;

    [SerializeField] private List<string> passShapeList = new List<string>() { "Cube", "Diamond", "Triangle", "Square" };
    private string password;

    // MULTIPLAYER: the host picks the shape and shares it so both players see the same puzzle.
    private readonly NetworkVariable<int> sharedShapeIndex = new NetworkVariable<int>(-1);

    protected override Canvas PlayerOneCanvas => playerMKCanvas;
    protected override Canvas PlayerTwoCanvas => playerCCanvas;

    void Start()
    {
        // Double checks the canvas for both players are off
        playerMKCanvas.GetComponent<Canvas>().enabled = (false);
        playerCCanvas.GetComponent<Canvas>().enabled = (false);

        // Offline: pick the random shape here. Online: the host picks it in OnPuzzleNetworkSpawn.
        if (!IsSpawned)
        {
            ApplyShape(GetRandomShape(passShapeList));
        }
    }

    protected override void OnPuzzleNetworkSpawn()
    {
        if (IsServer && sharedShapeIndex.Value < 0)
        {
            sharedShapeIndex.Value = Random.Range(0, passShapeList.Count);
        }

        sharedShapeIndex.OnValueChanged += HandleShapeChanged;
        if (sharedShapeIndex.Value >= 0) { ApplyShape(passShapeList[sharedShapeIndex.Value]); }
    }

    protected override void OnPuzzleNetworkDespawn()
    {
        sharedShapeIndex.OnValueChanged -= HandleShapeChanged;
    }

    private void HandleShapeChanged(int previousValue, int newValue)
    {
        if (newValue >= 0) { ApplyShape(passShapeList[newValue]); }
    }

    // Shows the shape on the canvas and sets the matching password
    private void ApplyShape(string shapeAns)
    {
        ranShapetext.text = shapeAns;

        // Depending on the shape picked the password string is assigned to the correct passphrase
        switch (shapeAns)
        {
            case "Cube":
                password = "1234";
                break;

            case "Diamond":
                password = "2468";
                break;

            case "Triangle":
                password = "1357";
                break;

            case "Square":
                password = "9876";
                break;

            default:
                Debug.Log("Shape Not Found");
                break;
        }
    }

    // The Function Gets a random index from the list given and returns that string to be used as our password shape
    public string GetRandomShape(List<string> passwordList)
    {
        int randomIndex = Random.Range(0, passwordList.Count);

        return passwordList[randomIndex];
    }

    // When a player interacts with the puzzle their spefic UI will open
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

        TimerManager tm = FindAnyObjectByType<TimerManager>();
        if (tm)
        {
            tm.SetTimingEnabled(true);
        }
    }

    //When the player closes the puzzle the UI closes too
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

    // When they click the button it will check to see if the players answer is the same as the pass phrase
    //If it is right and the puzzle is compleet the UI truns off for both players
    public void SubmitAnswer()
    {
        if (IsSolved) { return; }

        string playerAns = ansText.text;

        if (playerAns == password)
        {
            ReportSolved();   // tells every computer the puzzle is done
        }

        else
        {
            audioManager.PlayIncorrectAnswer();
        }
    }

    // Runs on BOTH computers when the puzzle is solved
    protected override void OnSolved()
    {
        levelExit.UnlockDoor();
        playerCCanvas.GetComponent<Canvas>().enabled = (false);
        playerMKCanvas.GetComponent<Canvas>().enabled = (false);

        CloseLocalPlayersUI();
    }
}
