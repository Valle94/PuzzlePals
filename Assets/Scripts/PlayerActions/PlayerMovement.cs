using System;
using Unity.Netcode;
using Unity.Netcode.Components;
using UnityEngine;
using UnityEngine.InputSystem;

public class PlayerMovement : NetworkBehaviour
{
    [Header("Components")]
    [SerializeField] Camera camera;
    [SerializeField] CharacterController characterController;

    [Header("Movement")]
    [SerializeField] float moveSpeed = 10f;
    [SerializeField] private float jumpHeight = 2f;
    [SerializeField] private float gravity = -9.81f;

    [Header("Look Sensitivity (picked by the device the player uses, not by the character)")]
    [SerializeField] private float mouseHorizontalSpeed = 15f;
    [SerializeField] private float mouseVerticalSpeed = 20f;
    [SerializeField] private float controllerHorizontalSpeed = 100f;
    [SerializeField] private float controllerVerticalSpeed = 150f;

    private Vector2 moveInput;
    private Vector2 lookInput;
    private Vector3 moveDirection;
    private float verticalVelocity;
    private float cameraPitch = 0f;
    private bool isGrounded;

    private PlayerInput playerInput;

    // Which character this is, based on the prefab's tag (host = Player1, joining player = Player2)
    public PlayerRole Role => CompareTag("Player2") ? PlayerRole.Player2 : PlayerRole.Player1;

    // Awake runs before networking starts, so components are ready for OnNetworkSpawn
    void Awake()
    {
        // Initialize Components
        if (characterController == null) { characterController = GetComponent<CharacterController>(); }
        if (camera == null) { camera = GetComponentInChildren<Camera>(true); }
        playerInput = GetComponent<PlayerInput>();

        // MULTIPLAYER: each player moves their own character, so the owner (not the host)
        // sends position updates. This matches "Authority Mode: Owner" in the inspector.
        if (TryGetComponent(out NetworkTransform networkTransform))
        {
            networkTransform.AuthorityMode = NetworkTransform.AuthorityModes.Owner;
        }
    }

    // ---------------------------------------------------------------
    // MULTIPLAYER: decide if this character belongs to the person at this computer
    // ---------------------------------------------------------------

    public override void OnNetworkSpawn()
    {
        if (IsOwner) { SetupLocalPlayer(); }
        else { SetupRemotePlayer(); }
    }

    // This is MY character: turn on my camera, input, crosshair and movement
    private void SetupLocalPlayer()
    {
        // Move to this character's spawn point. The owner does this itself because it controls
        // its own position (owner-authoritative NetworkTransform), and the CharacterController
        // has to be switched off for the move to stick.
        if (Multiplayer.Instance != null)
        {
            Pose spawn = Multiplayer.Instance.GetSpawnPose(Role);
            Teleport(spawn.position, spawn.rotation);
        }

        if (camera != null)
        {
            camera.enabled = true;
            camera.targetDisplay = 0;   // every player has their own monitor (PlayerC was set to Display 2)

            AudioListener listener = camera.GetComponent<AudioListener>();
            if (listener == null) { listener = camera.gameObject.AddComponent<AudioListener>(); }
            listener.enabled = true;
        }

        foreach (Canvas canvas in GetComponentsInChildren<Canvas>(true))
        {
            canvas.enabled = true;
            canvas.targetDisplay = 0;
        }

        if (playerInput != null)
        {
            // Use the controls this player picked (Keyboard & Mouse or Controller)
            if (Multiplayer.Instance != null) { Multiplayer.Instance.ApplyInputChoice(playerInput); }

            playerInput.enabled = true;
            playerInput.SwitchCurrentActionMap("Player");
        }

        enabled = true;
        if (TryGetComponent(out PlayerInteraction interaction)) { interaction.enabled = true; }

        if (Multiplayer.Instance != null) { Multiplayer.Instance.HandleLocalPlayerSpawned(this); }
    }

    // This is the OTHER player's character: it only shows their body moving around
    private void SetupRemotePlayer()
    {
        if (playerInput != null) { playerInput.enabled = false; }

        if (camera != null)
        {
            camera.enabled = false;
            AudioListener listener = camera.GetComponent<AudioListener>();
            if (listener != null) { listener.enabled = false; }
        }

        foreach (Canvas canvas in GetComponentsInChildren<Canvas>(true))
        {
            canvas.enabled = false;
        }

        enabled = false;
        if (TryGetComponent(out PlayerInteraction interaction)) { interaction.enabled = false; }
    }

    // The host calls this to move a player (for example back to the start after a restart)
    [Rpc(SendTo.Owner)]
    public void TeleportRpc(Vector3 position, Quaternion rotation)
    {
        Teleport(position, rotation);
    }

    public void Teleport(Vector3 position, Quaternion rotation)
    {
        // CharacterController overrides position changes while enabled
        characterController.enabled = false;
        transform.SetPositionAndRotation(position, rotation);
        characterController.enabled = true;

        verticalVelocity = 0f;
        cameraPitch = 0f;
    }

    // Update is called once per frame
    void Update()
    {
        // Only move the character that belongs to this computer
        if (IsSpawned && !IsOwner) { return; }

        Move();
        Rotate();
        CalcVerticalVelocity();
    }

    // This method handles player movement in the x/z plane.
    private void Move()
    {
        Vector3 forward = transform.forward;        // Get world vector for forward direction
        Vector3 right = transform.right;            // Get world vector for right direction

        // Calulate directional vector
        moveDirection = (forward * moveInput.y + right * moveInput.x) * moveSpeed;

        moveDirection.y = verticalVelocity;         // Set vertical movement to vertical velocity
        characterController.Move(moveDirection * Time.deltaTime); // Execute movement normalized by deltaTime
    }

    // True if this player looks around with a controller stick instead of a mouse
    private bool UsingController()
    {
        // Online: use what the player picked on the menu
        if (IsSpawned && Multiplayer.Instance != null)
        {
            return Multiplayer.Instance.ChosenInput == InputDeviceChoice.Controller;
        }

        // Offline: go by the control scheme the PlayerInput is using
        if (playerInput != null && !string.IsNullOrEmpty(playerInput.currentControlScheme))
        {
            return playerInput.currentControlScheme == "Gamepad" || playerInput.currentControlScheme == "Joystick";
        }

        return CompareTag("Player2");
    }

    // This method handles horizontal and vertical rotation of the player and camera
    private void Rotate()
    {
        bool controller = UsingController();
        float horizontalSpeed = controller ? controllerHorizontalSpeed : mouseHorizontalSpeed;
        float verticalSpeed = controller ? controllerVerticalSpeed : mouseVerticalSpeed;

        // Rotate the player around the y-axis (left/right)
        float horizontalRotation = lookInput.x * horizontalSpeed * Time.deltaTime;
        transform.Rotate(0f, horizontalRotation, 0f);

        // Rotate just the camera around the x-axis (up/down)
        float verticalRotation = -lookInput.y * verticalSpeed * Time.deltaTime;
        cameraPitch += verticalRotation;
        cameraPitch = Mathf.Clamp(cameraPitch, -90f, 90f);
        camera.transform.localEulerAngles = new Vector3 (cameraPitch, 0f, 0f);
    }

    // This method calculates the vertical velocity of the player
    private void CalcVerticalVelocity()
    {
        isGrounded = characterController.isGrounded;
        if (isGrounded && verticalVelocity < 0)
        {
            verticalVelocity = -2f; // Small downward force to keep grounded state sticky
        }

        verticalVelocity += gravity * Time.deltaTime;
    }

    // The following methods are action calls using the InputSystemActions
    public void OnMove(InputValue value)
    {
        moveInput = value.Get<Vector2>();
    }

    public void OnJump(InputValue value)
    {
        if (value.isPressed && isGrounded)
        {
            // Physics formula for jump height: sqrt(height * -2 * gravity)
            verticalVelocity = Mathf.Sqrt(jumpHeight * -2f * gravity);
        }
    }

    public void OnLook(InputValue value)
    {
        lookInput = value.Get<Vector2>();
    }
}
