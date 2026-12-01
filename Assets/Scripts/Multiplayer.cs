using System;
using System.Collections;
using System.Collections.Generic;
using System.Threading.Tasks;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using Unity.Services.Authentication;
using Unity.Services.Core;
using Unity.Services.Multiplayer;
using UnityEngine;
using UnityEngine.SceneManagement;

// Which character a player controls.
public enum PlayerRole : byte
{
    KeyboardMouse = 0,   // PlayerMK prefab, tagged "Player1"
    Controller = 1       // PlayerC prefab,  tagged "Player2"
}

// Runs the online side of PuzzlePals.
//
// PUT THIS ON THE SAME GAMEOBJECT AS THE NetworkManager.
//
// - Host Game: creates a game through Unity Relay and shows a join code
//   (works across different houses/networks, no port forwarding needed).
// - Join Game: the other player types that join code.
// - Each player picks Keyboard & Mouse or Controller before connecting. The host
//   spawns the matching character (PlayerMK or PlayerC). If both pick the same one,
//   the second player gets the other character.
// - Only 2 players can join.
public class Multiplayer : MonoBehaviour
{
    public static Multiplayer Instance { get; private set; }

    [Header("Characters")]
    [Tooltip("PlayerMK prefab (keyboard & mouse, tag Player1)")]
    [SerializeField] private GameObject keyboardMousePlayerPrefab;
    [Tooltip("PlayerC prefab (controller, tag Player2)")]
    [SerializeField] private GameObject controllerPlayerPrefab;

    [Header("Spawn Points (optional, use empty GameObjects)")]
    [SerializeField] private Transform keyboardMouseSpawnPoint;
    [SerializeField] private Transform controllerSpawnPoint;

    [Header("Connection")]
    [Tooltip("ON: join with a code through Unity Relay (works over the internet).\nOFF: join by typing the host's IP address (same Wi-Fi/LAN only).")]
    [SerializeField] private bool useRelay = true;
    [SerializeField] private string directIpAddress = "127.0.0.1";
    [SerializeField] private ushort directPort = 7777;

    [Header("Temporary Connection Menu")]
    [Tooltip("Draws a simple Host/Join menu until you build your own UI buttons.")]
    [SerializeField] private bool showConnectionMenu = true;

    // ---- Public info other scripts / UI can read ----
    public PlayerRole PreferredRole { get; set; } = PlayerRole.KeyboardMouse;
    public PlayerRole LocalRole { get; private set; }
    public PlayerMovement LocalPlayer { get; private set; }
    public string JoinCode { get; private set; } = "";
    public string Status { get; private set; } = "Not connected";
    public bool IsBusy { get; private set; }
    public bool IsConnected => net != null && net.IsListening && (net.IsServer || net.IsConnectedClient);
    public bool IsHost => net != null && net.IsHost;

    public event Action<string> StatusChanged;

    private const int MaxPlayers = 2;

    private NetworkManager net;
    private UnityTransport transport;
    private ISession session;
    private readonly Dictionary<ulong, PlayerRole> assignedRoles = new Dictionary<ulong, PlayerRole>();
    private Pose keyboardMouseSpawnPose;
    private Pose controllerSpawnPose;
    private bool leaving = false;
    private bool restartInProgress = false;

    // Temporary menu text boxes
    private string joinCodeInput = "";
    private string ipInput = "";

    // ---------------------------------------------------------------
    // Setup
    // ---------------------------------------------------------------

    void Awake()
    {
        // When the scene reloads (restart / leaving a game) a second copy of this object
        // gets loaded. The first copy is kept between scenes, so the new copy removes itself.
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;
        DontDestroyOnLoad(gameObject);

        // Remember spawn spots now, the spawn point objects get destroyed when the scene reloads
        keyboardMouseSpawnPose = MakePose(keyboardMouseSpawnPoint, transform.position + Vector3.left * 1.5f);
        controllerSpawnPose = MakePose(controllerSpawnPoint, transform.position + Vector3.right * 1.5f);

        if (keyboardMouseSpawnPoint == null) { Debug.LogWarning("[Multiplayer] 'Keyboard Mouse Spawn Point' is empty, PlayerMK will spawn next to the NetworkManager."); }
        if (controllerSpawnPoint == null) { Debug.LogWarning("[Multiplayer] 'Controller Spawn Point' is empty, PlayerC will spawn next to the NetworkManager."); }

        ipInput = directIpAddress;
    }

    void Start()
    {
        if (Instance != this) { return; }

        net = GetComponent<NetworkManager>();
        if (net == null) { net = NetworkManager.Singleton; }
        if (net == null)
        {
            Debug.LogError("[Multiplayer] No NetworkManager found. Put the Multiplayer component on the NetworkManager GameObject.");
            enabled = false;
            return;
        }
        transport = net.GetComponent<UnityTransport>();

        RegisterPlayerPrefab(keyboardMousePlayerPrefab, "Keyboard Mouse Player Prefab (PlayerMK)");
        RegisterPlayerPrefab(controllerPlayerPrefab, "Controller Player Prefab (PlayerC)");

        // We pick which character each player gets, so we approve connections ourselves
        net.NetworkConfig.ConnectionApproval = true;
        net.ConnectionApprovalCallback = ApproveConnection;
        net.OnClientDisconnectCallback += HandleClientDisconnected;
        net.OnClientStopped += HandleClientStopped;
        net.OnServerStopped += HandleServerStopped;
    }

    void OnDestroy()
    {
        if (Instance != this) { return; }
        Instance = null;

        if (net != null)
        {
            if (net.ConnectionApprovalCallback == (Action<NetworkManager.ConnectionApprovalRequest, NetworkManager.ConnectionApprovalResponse>)ApproveConnection)
            {
                net.ConnectionApprovalCallback = null;
            }
            net.OnClientDisconnectCallback -= HandleClientDisconnected;
            net.OnClientStopped -= HandleClientStopped;
            net.OnServerStopped -= HandleServerStopped;
        }
    }

    private void RegisterPlayerPrefab(GameObject prefab, string slotName)
    {
        if (prefab == null)
        {
            Debug.LogError($"[Multiplayer] The '{slotName}' slot is empty. Drag the prefab into the Multiplayer component.");
            return;
        }
        if (prefab.GetComponent<NetworkObject>() == null)
        {
            Debug.LogError($"[Multiplayer] '{prefab.name}' needs a NetworkObject component on its root.");
            return;
        }
        if (!net.NetworkConfig.Prefabs.Contains(prefab))
        {
            net.AddNetworkPrefab(prefab);
        }
    }

    private static Pose MakePose(Transform point, Vector3 fallbackPosition)
    {
        return point != null ? new Pose(point.position, point.rotation) : new Pose(fallbackPosition, Quaternion.identity);
    }

    private GameObject PrefabFor(PlayerRole role) => role == PlayerRole.Controller ? controllerPlayerPrefab : keyboardMousePlayerPrefab;
    private Pose SpawnPoseFor(PlayerRole role) => role == PlayerRole.Controller ? controllerSpawnPose : keyboardMouseSpawnPose;
    public Pose GetSpawnPose(PlayerRole role) => SpawnPoseFor(role);
    private static PlayerRole OtherRole(PlayerRole role) => role == PlayerRole.Controller ? PlayerRole.KeyboardMouse : PlayerRole.Controller;

    // ---------------------------------------------------------------
    // Host / Join / Leave  (hook UI buttons to these)
    // ---------------------------------------------------------------

    // UI helpers for buttons/toggles
    public void ChooseKeyboardMouse() => PreferredRole = PlayerRole.KeyboardMouse;
    public void ChooseController() => PreferredRole = PlayerRole.Controller;
    public void SetJoinCode(string code) => joinCodeInput = code;   // for a TMP_InputField "On Value Changed"
    public void JoinGameFromInput() => JoinGame(useRelay ? joinCodeInput : ipInput);

    public async void HostGame()
    {
        if (IsBusy || IsConnected || net == null) { return; }
        IsBusy = true;

        try
        {
            PrepareToConnect();

            if (useRelay)
            {
                SetStatus("Signing in...");
                await SignInAsync();

                SetStatus("Creating game...");
                var options = new SessionOptions { MaxPlayers = MaxPlayers, IsPrivate = true }.WithRelayNetwork();
                session = await MultiplayerService.Instance.CreateSessionAsync(options);

                JoinCode = session.Code;
                SetStatus($"Hosting! Join code: {JoinCode}");
            }
            else
            {
                // Listen on every network card so other computers on the LAN can reach us
                transport.SetConnectionData("127.0.0.1", directPort, "0.0.0.0");
                if (!net.StartHost()) { throw new Exception("StartHost failed. Is another copy of the game already hosting?"); }
                SetStatus($"Hosting on port {directPort}. The other player joins with this computer's IP address.");
            }
        }
        catch (Exception e)
        {
            Debug.LogException(e);
            SetStatus("Could not host: " + e.Message);
            await CleanUpFailedConnection();
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async void JoinGame(string codeOrAddress)
    {
        if (IsBusy || IsConnected || net == null) { return; }
        if (string.IsNullOrWhiteSpace(codeOrAddress))
        {
            SetStatus(useRelay ? "Type the host's join code first." : "Type the host's IP address first.");
            return;
        }
        IsBusy = true;

        try
        {
            PrepareToConnect();

            if (useRelay)
            {
                SetStatus("Signing in...");
                await SignInAsync();

                SetStatus("Joining game...");
                session = await MultiplayerService.Instance.JoinSessionByCodeAsync(codeOrAddress.Trim().ToUpperInvariant());
                JoinCode = session.Code;
                SetStatus("Joined! Waiting for the host...");
            }
            else
            {
                transport.SetConnectionData(codeOrAddress.Trim(), directPort);
                if (!net.StartClient()) { throw new Exception("StartClient failed."); }
                SetStatus($"Connecting to {codeOrAddress.Trim()}...");
            }
        }
        catch (Exception e)
        {
            Debug.LogException(e);
            SetStatus("Could not join: " + e.Message);
            await CleanUpFailedConnection();
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async void LeaveGame()
    {
        if (leaving) { return; }
        leaving = true;

        await LeaveSessionQuietly();
        StartCoroutine(ReturnToMenuRoutine("You left the game."));
    }

    private void PrepareToConnect()
    {
        leaving = false;
        JoinCode = "";
        assignedRoles.Clear();

        // Tell the host which character we want (sent along with the connection request)
        net.NetworkConfig.ConnectionApproval = true;
        net.NetworkConfig.ConnectionData = new byte[] { (byte)PreferredRole };
    }

    private async Task SignInAsync()
    {
        if (UnityServices.State != ServicesInitializationState.Initialized)
        {
            await UnityServices.InitializeAsync();
        }

        if (!AuthenticationService.Instance.IsSignedIn)
        {
            // A fresh profile per launch, so two copies of the game on ONE computer
            // (Multiplayer Play Mode / testing) don't sign in as the same player.
            AuthenticationService.Instance.SwitchProfile("pp" + Guid.NewGuid().ToString("N").Substring(0, 20));
            await AuthenticationService.Instance.SignInAnonymouslyAsync();
        }
    }

    private async Task LeaveSessionQuietly()
    {
        ISession current = session;
        session = null;
        if (current == null) { return; }

        try { await current.LeaveAsync(); }
        catch (Exception e) { Debug.LogWarning("[Multiplayer] Leaving session: " + e.Message); }
    }

    private async Task CleanUpFailedConnection()
    {
        await LeaveSessionQuietly();
        if (net != null && net.IsListening) { net.Shutdown(); }
        JoinCode = "";
    }

    // ---------------------------------------------------------------
    // Host side: decide who gets which character
    // ---------------------------------------------------------------

    private void ApproveConnection(NetworkManager.ConnectionApprovalRequest request, NetworkManager.ConnectionApprovalResponse response)
    {
        if (assignedRoles.Count >= MaxPlayers)
        {
            response.Approved = false;
            response.Reason = "The game is full (2 players max).";
            return;
        }

        PlayerRole wanted = PlayerRole.KeyboardMouse;
        if (request.Payload != null && request.Payload.Length > 0 && request.Payload[0] <= (byte)PlayerRole.Controller)
        {
            wanted = (PlayerRole)request.Payload[0];
        }

        // If that character is taken, give them the other one
        PlayerRole role = assignedRoles.ContainsValue(wanted) ? OtherRole(wanted) : wanted;

        GameObject prefab = PrefabFor(role);
        NetworkObject prefabNetworkObject = prefab != null ? prefab.GetComponent<NetworkObject>() : null;
        if (prefabNetworkObject == null)
        {
            response.Approved = false;
            response.Reason = "The host is missing a player prefab.";
            Debug.LogError($"[Multiplayer] Can't spawn {role}: prefab slot empty or missing NetworkObject.");
            return;
        }

        assignedRoles[request.ClientNetworkId] = role;
        Pose spawn = SpawnPoseFor(role);

        response.Approved = true;
        response.CreatePlayerObject = true;
        response.PlayerPrefabHash = prefabNetworkObject.PrefabIdHash;
        response.Position = spawn.position;
        response.Rotation = spawn.rotation;
        response.Pending = false;

        Debug.Log($"[Multiplayer] Client {request.ClientNetworkId} wanted {wanted}, gets {role}.");
    }

    private void HandleClientDisconnected(ulong clientId)
    {
        if (net.IsServer)
        {
            assignedRoles.Remove(clientId);
            if (clientId != NetworkManager.ServerClientId) { SetStatus("The other player left. Waiting for them to rejoin..."); }
        }
    }

    private void HandleServerStopped(bool wasHost)
    {
        assignedRoles.Clear();
    }

    private void HandleClientStopped(bool wasHost)
    {
        LocalPlayer = null;
        if (leaving) { return; }   // we left on purpose, LeaveGame handles the rest

        // Lost connection, kicked, the game was full, or the host left
        leaving = true;
        string reason = string.IsNullOrEmpty(net.DisconnectReason)
            ? "Disconnected from the game."
            : "Disconnected: " + net.DisconnectReason;

        _ = LeaveSessionQuietly();
        StartCoroutine(ReturnToMenuRoutine(reason));
    }

    // Shut down networking and reload the level so it is fresh for the next game
    private IEnumerator ReturnToMenuRoutine(string reason)
    {
        if (net != null && net.IsListening) { net.Shutdown(); }
        while (net != null && (net.ShutdownInProgress || net.IsListening)) { yield return null; }

        LocalPlayer = null;
        JoinCode = "";
        assignedRoles.Clear();
        restartInProgress = false;

        SceneManager.LoadScene(SceneManager.GetActiveScene().buildIndex);
        SetStatus(reason);
        leaving = false;
    }

    // ---------------------------------------------------------------
    // Local player
    // ---------------------------------------------------------------

    // Called by PlayerMovement when the character that belongs to this computer appears
    public void HandleLocalPlayerSpawned(PlayerMovement player)
    {
        LocalPlayer = player;
        LocalRole = player.Role;

        MenuManager menu = FindAnyObjectByType<MenuManager>();
        if (menu != null) { menu.CloseAllPanels(); }

        CursorManager cursor = FindAnyObjectByType<CursorManager>();
        if (cursor != null) { cursor.HideCursor(); }

        string who = LocalRole == PlayerRole.Controller ? "Controller (Player 2)" : "Keyboard & Mouse (Player 1)";
        SetStatus(IsHost && !string.IsNullOrEmpty(JoinCode)
            ? $"Hosting! Join code: {JoinCode}  -  You are {who}"
            : $"Connected! You are {who}");
    }

    // ---------------------------------------------------------------
    // Restart (both players reload the level together)
    // ---------------------------------------------------------------

    public void RequestRestart()
    {
        if (!IsConnected) { return; }

        if (net.IsServer)
        {
            RestartLevel();
        }
        else if (LocalPlayer != null && LocalPlayer.TryGetComponent(out PlayerInteraction interaction))
        {
            interaction.RequestRestartRpc();
        }
    }

    // Host only
    public void RestartLevel()
    {
        if (net == null || !net.IsServer || restartInProgress) { return; }
        restartInProgress = true;

        net.SceneManager.OnLoadEventCompleted += HandleRestartLoaded;
        var status = net.SceneManager.LoadScene(SceneManager.GetActiveScene().name, LoadSceneMode.Single);
        if (status != SceneEventProgressStatus.Started)
        {
            Debug.LogWarning("[Multiplayer] Restart failed: " + status);
            net.SceneManager.OnLoadEventCompleted -= HandleRestartLoaded;
            restartInProgress = false;
        }
    }

    private void HandleRestartLoaded(string sceneName, LoadSceneMode loadSceneMode, List<ulong> clientsCompleted, List<ulong> clientsTimedOut)
    {
        net.SceneManager.OnLoadEventCompleted -= HandleRestartLoaded;
        restartInProgress = false;

        // Players survive the reload, so send them back to their start spots
        foreach (NetworkClient client in net.ConnectedClientsList)
        {
            if (client.PlayerObject == null) { continue; }
            if (!assignedRoles.TryGetValue(client.ClientId, out PlayerRole role)) { continue; }

            Pose spawn = SpawnPoseFor(role);
            if (client.PlayerObject.TryGetComponent(out PlayerMovement movement))
            {
                movement.TeleportRpc(spawn.position, spawn.rotation);
            }
        }
    }

    // ---------------------------------------------------------------
    // Status + temporary on-screen menu
    // ---------------------------------------------------------------

    private void SetStatus(string message)
    {
        Status = message;
        Debug.Log("[Multiplayer] " + message);
        StatusChanged?.Invoke(message);
    }

    void OnGUI()
    {
        if (!showConnectionMenu || Instance != this) { return; }

        // Scale the menu so it is readable at any resolution
        float scale = Mathf.Max(1f, Screen.height / 720f);
        GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f));

        if (IsConnected)
        {
            // Small box in the corner while playing
            string text = LocalPlayer != null ? Status : "Connecting...";
            GUI.Box(new Rect(10, 10, 420, 28), text);
            return;
        }

        GUILayout.BeginArea(new Rect(10, 10, 320, 330), GUI.skin.box);
        GUILayout.Label("PuzzlePals Online");

        GUI.enabled = !IsBusy;

        GUILayout.Label("I'm playing with:");
        GUILayout.BeginHorizontal();
        if (GUILayout.Toggle(PreferredRole == PlayerRole.KeyboardMouse, " Keyboard & Mouse", GUI.skin.button)) { PreferredRole = PlayerRole.KeyboardMouse; }
        if (GUILayout.Toggle(PreferredRole == PlayerRole.Controller, " Controller", GUI.skin.button)) { PreferredRole = PlayerRole.Controller; }
        GUILayout.EndHorizontal();

        GUILayout.Space(8);
        if (GUILayout.Button("Host Game", GUILayout.Height(32))) { HostGame(); }

        GUILayout.Space(8);
        GUILayout.Label(useRelay ? "Join code:" : "Host IP address:");
        if (useRelay) { joinCodeInput = GUILayout.TextField(joinCodeInput, 12); }
        else { ipInput = GUILayout.TextField(ipInput, 45); }
        if (GUILayout.Button("Join Game", GUILayout.Height(32))) { JoinGameFromInput(); }

        GUI.enabled = true;

        GUILayout.Space(8);
        GUILayout.Label(Status);
        GUILayout.EndArea();
    }
}
