using System;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

// The game timer.
//
// Offline: counts up on this computer, like before.
// Online:  the HOST owns the timer so both players always see the same time.
//   - Either player can start/stop it (opening a puzzle, solving the last one, etc).
//     The joining player's request is sent to the host, and the host tells everyone.
//   - Both computers count from Netcode's shared server clock, so they never drift apart.
//
// This uses Netcode "named messages", so the TimerManager does NOT need a NetworkObject.
public class TimerManager : MonoBehaviour
{
    private const string StateMessage = "PuzzlePals.Timer.State";       // host -> joining player
    private const string RequestMessage = "PuzzlePals.Timer.Request";   // joining player -> host

    private enum Request : byte { Stop = 0, Start = 1, Reset = 2 }

    // Offline timer
    private float localTimer = 0f;
    private bool localRunning = false;

    // Online timer (same values on both computers)
    private bool netRunning = false;
    private double netElapsedAtSync = 0;   // seconds on the clock when it last started/stopped
    private double netSyncServerTime = 0;  // server time when that happened

    private NetworkManager registeredWith;

    // ---------------------------------------------------------------
    // Public API (same as before, so nothing else had to change)
    // ---------------------------------------------------------------

    public string GetTimerAsString()
    {
        TimeSpan t = TimeSpan.FromSeconds(GetElapsedSeconds());
        return $"{(int)t.TotalMinutes}m{t.Seconds:D2}s";
    }

    public void SetTimingEnabled(bool state) => Send(state ? Request.Start : Request.Stop);

    public void ResetTimer() => Send(Request.Reset);

    public bool IsRunning => IsOnline() ? netRunning : localRunning;

    public double GetElapsedSeconds()
    {
        if (!IsOnline()) { return localTimer; }

        double elapsed = netElapsedAtSync;
        if (netRunning) { elapsed += ServerTime() - netSyncServerTime; }
        return Math.Max(0, elapsed);
    }

    // ---------------------------------------------------------------
    // Unity
    // ---------------------------------------------------------------

    void Update()
    {
        KeepMessageHandlersRegistered();

        if (!IsOnline() && localRunning)
        {
            localTimer += Time.deltaTime;
        }
    }

    void OnDestroy()
    {
        UnregisterMessageHandlers();
    }

    // ---------------------------------------------------------------
    // Start / stop / reset
    // ---------------------------------------------------------------

    private void Send(Request request)
    {
        NetworkManager net = NetworkManager.Singleton;

        if (!IsOnline())
        {
            ApplyLocally(request);
            return;
        }

        KeepMessageHandlersRegistered();

        if (net.IsServer)
        {
            HostApply(request);
        }
        else
        {
            // Ask the host to do it
            using (FastBufferWriter writer = new FastBufferWriter(sizeof(byte), Allocator.Temp))
            {
                writer.WriteValueSafe((byte)request);
                net.CustomMessagingManager.SendNamedMessage(RequestMessage, NetworkManager.ServerClientId, writer);
            }
        }
    }

    private void ApplyLocally(Request request)
    {
        switch (request)
        {
            case Request.Start: localRunning = true; break;
            case Request.Stop: localRunning = false; break;
            case Request.Reset: localTimer = 0f; break;
        }
    }

    // Host only: change the shared timer and tell the other player
    private void HostApply(Request request)
    {
        double now = ServerTime();
        double elapsed = GetElapsedSeconds();

        switch (request)
        {
            case Request.Start:
                if (netRunning) { return; }   // already running
                netRunning = true;
                break;
            case Request.Stop:
                if (!netRunning) { return; }  // already stopped
                netRunning = false;
                break;
            case Request.Reset:
                elapsed = 0;
                break;
        }

        netElapsedAtSync = elapsed;
        netSyncServerTime = now;
        BroadcastState();
    }

    private void BroadcastState()
    {
        NetworkManager net = NetworkManager.Singleton;
        if (net == null || !net.IsServer) { return; }

        foreach (ulong clientId in net.ConnectedClientsIds)
        {
            if (clientId != NetworkManager.ServerClientId) { SendStateTo(clientId); }
        }
    }

    private void SendStateTo(ulong clientId)
    {
        NetworkManager net = NetworkManager.Singleton;
        using (FastBufferWriter writer = new FastBufferWriter(sizeof(bool) + sizeof(double) * 2, Allocator.Temp))
        {
            writer.WriteValueSafe(netRunning);
            writer.WriteValueSafe(netElapsedAtSync);
            writer.WriteValueSafe(netSyncServerTime);
            net.CustomMessagingManager.SendNamedMessage(StateMessage, clientId, writer);
        }
    }

    // ---------------------------------------------------------------
    // Receiving messages
    // ---------------------------------------------------------------

    // Joining player: the host says what the timer is doing
    private void OnStateMessage(ulong senderId, FastBufferReader reader)
    {
        reader.ReadValueSafe(out bool running);
        reader.ReadValueSafe(out double elapsedAtSync);
        reader.ReadValueSafe(out double syncServerTime);

        netRunning = running;
        netElapsedAtSync = elapsedAtSync;
        netSyncServerTime = syncServerTime;
    }

    // Host: the joining player asks to start / stop / reset
    private void OnRequestMessage(ulong senderId, FastBufferReader reader)
    {
        reader.ReadValueSafe(out byte request);
        if (NetworkManager.Singleton != null && NetworkManager.Singleton.IsServer)
        {
            HostApply((Request)request);
        }
    }

    // Host: someone just connected, catch them up
    private void OnClientConnected(ulong clientId)
    {
        NetworkManager net = NetworkManager.Singleton;
        if (net != null && net.IsServer && clientId != NetworkManager.ServerClientId)
        {
            SendStateTo(clientId);
        }
    }

    // ---------------------------------------------------------------
    // Helpers
    // ---------------------------------------------------------------

    private static bool IsOnline()
    {
        NetworkManager net = NetworkManager.Singleton;
        return net != null && net.IsListening && (net.IsServer || net.IsConnectedClient);
    }

    private static double ServerTime()
    {
        NetworkManager net = NetworkManager.Singleton;
        return net != null ? net.ServerTime.Time : 0;
    }

    // Message handlers can only be registered while Netcode is running, so keep checking
    private void KeepMessageHandlersRegistered()
    {
        NetworkManager net = NetworkManager.Singleton;
        bool running = net != null && net.IsListening && net.CustomMessagingManager != null;

        if (!running)
        {
            if (registeredWith != null) { UnregisterMessageHandlers(); }
            return;
        }

        if (registeredWith == net) { return; }

        UnregisterMessageHandlers();
        net.CustomMessagingManager.RegisterNamedMessageHandler(StateMessage, OnStateMessage);
        net.CustomMessagingManager.RegisterNamedMessageHandler(RequestMessage, OnRequestMessage);
        net.OnClientConnectedCallback += OnClientConnected;
        registeredWith = net;

        // A level restart makes a new TimerManager on both computers (both start at 0),
        // so if we are the host, share our state with anyone already connected.
        if (net.IsServer) { BroadcastState(); }
    }

    private void UnregisterMessageHandlers()
    {
        if (registeredWith == null) { return; }

        if (registeredWith.CustomMessagingManager != null)
        {
            registeredWith.CustomMessagingManager.UnregisterNamedMessageHandler(StateMessage);
            registeredWith.CustomMessagingManager.UnregisterNamedMessageHandler(RequestMessage);
        }
        registeredWith.OnClientConnectedCallback -= OnClientConnected;
        registeredWith = null;
    }
}
