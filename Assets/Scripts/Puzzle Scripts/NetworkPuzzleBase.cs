using Unity.Netcode;
using UnityEngine;

// Shared multiplayer plumbing for every puzzle.
//
// Offline (nobody hosted or joined): puzzles behave exactly like they did before.
// Online: the HOST is the "referee". The host picks the random answers and shares them,
// and as soon as either player solves a puzzle, every computer unlocks the door.
//
// The GameObject that has the puzzle script on it also needs a NetworkObject component.
public abstract class NetworkPuzzleBase : NetworkBehaviour
{
    // Shared "is this puzzle solved?" flag. Only the host can change it; everyone reads it.
    private readonly NetworkVariable<bool> isSolved = new NetworkVariable<bool>(false);
    private bool solvedApplied = false;

    // Each puzzle tells the base class which canvas belongs to which player.
    protected abstract Canvas PlayerOneCanvas { get; }   // Keyboard & Mouse player (Player1)
    protected abstract Canvas PlayerTwoCanvas { get; }   // Controller player (Player2)

    // True while connected to a host/client game.
    protected bool IsNetworked => IsSpawned;

    // True on the computer that is allowed to make decisions for this puzzle
    // (the host when online, this computer when offline).
    protected bool HasPuzzleAuthority => !IsSpawned || IsServer;

    public bool IsSolved => IsSpawned ? isSolved.Value : solvedApplied;

    public override void OnNetworkSpawn()
    {
        // Online, each player has their own computer and monitor, so every puzzle
        // canvas draws on the main display (Player 2 canvases were set to Display 2).
        if (PlayerOneCanvas != null) { PlayerOneCanvas.targetDisplay = 0; }
        if (PlayerTwoCanvas != null) { PlayerTwoCanvas.targetDisplay = 0; }

        isSolved.OnValueChanged += HandleSolvedChanged;

        OnPuzzleNetworkSpawn();

        // If the puzzle was already solved before we connected, catch up.
        if (isSolved.Value) { ApplySolved(); }
    }

    public override void OnNetworkDespawn()
    {
        isSolved.OnValueChanged -= HandleSolvedChanged;
        OnPuzzleNetworkDespawn();
    }

    // Override these in a puzzle to share its own data.
    protected virtual void OnPuzzleNetworkSpawn() { }
    protected virtual void OnPuzzleNetworkDespawn() { }

    // Call this when the correct answer was entered on this computer.
    protected void ReportSolved()
    {
        if (!IsSpawned) { ApplySolved(); return; }

        if (IsServer) { isSolved.Value = true; }
        else { ReportSolvedRpc(); }
    }

    [Rpc(SendTo.Server)]
    private void ReportSolvedRpc()
    {
        isSolved.Value = true;
    }

    private void HandleSolvedChanged(bool previousValue, bool newValue)
    {
        if (newValue) { ApplySolved(); }
    }

    private void ApplySolved()
    {
        if (solvedApplied) { return; }
        solvedApplied = true;
        OnSolved();
    }

    // Runs once on every computer when the puzzle is solved (unlock door, close UI, etc).
    protected abstract void OnSolved();

    // Closes the puzzle UI for the player sitting at this computer.
    protected void CloseLocalPlayersUI()
    {
        PlayerInteraction[] players = FindObjectsByType<PlayerInteraction>();
        foreach (var player in players)
        {
            player.CloseUI();
        }
    }
}
