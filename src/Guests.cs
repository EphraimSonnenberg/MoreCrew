using System;
using System.Collections.Generic;
using System.Linq;
using FishNet.Connection;
using FishNet.Object;
using FishNet.Transporting;
using HarmonyLib;
using Steamworks;
using UnityEngine;

namespace MoreCrew;

/// <summary>
/// Tells the host who has the mod. Everyone with it leaves a note in the Steam lobby. Anyone without a note is a "guest"
/// running the normal game, and the host has to do more for them.
/// </summary>
internal static class ModCheck
{
    private const string Key = "MoreCrew";

    private static CSteamID announcedIn;
    private static readonly HashSet<int> confirmed = new();

    public static void Announce()
    {
        if (Lobby.Id is not CSteamID lobby)
        {
            announcedIn = default;
            return;
        }
        if (lobby.m_SteamID == announcedIn.m_SteamID) return;
        SteamMatchmaking.SetLobbyMemberData(lobby, Key, Plugin.Version);
        announcedIn = lobby;
        confirmed.Clear();
    }

    /// <summary>Host only.</summary>
    public static bool HasMod(NetworkConnection conn)
    {
        if (conn == null) return false;
        if (conn.IsLocalClient || confirmed.Contains(conn.ClientId)) return true;
        if (Lobby.Id is not CSteamID lobby || !ulong.TryParse(conn.GetAddress(), out ulong id)) return false;
        if (string.IsNullOrEmpty(SteamMatchmaking.GetLobbyMemberData(lobby, new CSteamID(id), Key))) return false;
        confirmed.Add(conn.ClientId);
        return true;
    }

    /// <summary>Connection ids can be handed out again.</summary>
    public static void Forget(NetworkConnection conn) => confirmed.Remove(conn.ClientId);

    public static List<NetworkConnection> Guests() => Crew.Connections().Where(c => !HasMod(c)).ToList();
}

/// <summary>The game's messages go to everyone who can see an object. This narrows that down while one is being sent.</summary>
internal static class SendOnly
{
    public static void To(NetworkBehaviour sender, IEnumerable<NetworkConnection> receivers, Action send)
    {
        var obj = sender.NetworkObject;
        var everyone = obj.Observers;
        var some = new Il2CppSystem.Collections.Generic.HashSet<NetworkConnection>();
        foreach (var conn in receivers)
            if (everyone.Contains(conn)) some.Add(conn);
        if (some.Count == 0) return;

        obj.Observers = some;
        try
        {
            send();
        }
        finally
        {
            obj.Observers = everyone;
        }
    }

    public static bool CanReach(NetworkBehaviour sender, NetworkConnection conn) =>
        sender != null && sender.IsSpawned && sender.NetworkObject.Observers.Contains(conn);
}

/// <summary>
/// The normal game opens the online menu when its synced player count is exactly two, so with more a guest waits on the title
/// screen forever. Once the menu is open it only closes again at a count of one. So when a guest arrives, the host reports
/// two players for a moment. Nothing else in the menu reads that number.
/// </summary>
internal static class GuestWelcome
{
    private const float LoadSeconds = 2f;

    /// <summary>The menu checks ten times a second. The rest is for slow connections.</summary>
    private const float ReportTwoSeconds = 3f;

    private static readonly Dictionary<int, float> dueAt = new();
    private static readonly HashSet<int> welcomed = new();
    private static float reportTwoUntil = -1f;
    private static float rolesAgainAt = -1f;

    public static void Reset()
    {
        dueAt.Clear();
        welcomed.Clear();
        rolesAgainAt = -1f;
        ReportRealCount();
    }

    public static void Update()
    {
        var manager = Crew.Manager;
        var ui = UnityEngine.Object.FindObjectOfType<MainMenuTerminalUIController>();
        if (manager == null || ui == null) return;

        foreach (var conn in Crew.Connections())
        {
            int id = conn.ClientId;
            if (welcomed.Contains(id)) continue;
            if (!SendOnly.CanReach(manager, conn) || !SendOnly.CanReach(ui, conn))
            {
                dueAt.Remove(id);
                continue;
            }
            if (!dueAt.TryGetValue(id, out float due)) dueAt[id] = due = Time.unscaledTime + LoadSeconds;
            if (Time.unscaledTime < due || Crew.Count < Crew.VanillaPlayers) continue;

            welcomed.Add(id);
            if (Crew.Count == Crew.VanillaPlayers || ModCheck.HasMod(conn)) continue;
            Plugin.Logger.LogInfo($"Player {id} doesn't have {Plugin.Name}. Opening the menu for them.");
            reportTwoUntil = Time.unscaledTime + ReportTwoSeconds;
            MenuPage.Resend();
        }

        if (reportTwoUntil > 0f)
        {
            if (Time.unscaledTime < reportTwoUntil && Crew.IsBigCrew)
            {
                if (manager.playersCount.Value != Crew.VanillaPlayers) manager.playersCount.Value = Crew.VanillaPlayers;
            }
            else
            {
                ReportRealCount();
                SendRolesAgain();
            }
        }

        if (rolesAgainAt < 0f || Time.unscaledTime < rolesAgainAt) return;
        rolesAgainAt = -1f;
        if (Crew.IsBigCrew) ui.ServerOnRolesChanged();
    }

    /// <summary>The game adds and subtracts from the count as people come and go, so it has to be right before that happens.</summary>
    public static void ReportRealCount()
    {
        reportTwoUntil = -1f;
        var manager = Crew.Manager;
        if (manager == null || !Crew.IsServer) return;
        int players = Crew.Connections().Count;
        if (manager.playersCount.Value != players) manager.playersCount.Value = players;
    }

    /// <summary>Put the count right, but keep reporting two afterwards if a guest still needs it.</summary>
    public static void CountChanges()
    {
        float until = reportTwoUntil;
        ReportRealCount();
        reportTwoUntil = until;
    }

    public static void Left(NetworkConnection conn)
    {
        dueAt.Remove(conn.ClientId);
        welcomed.Remove(conn.ClientId);
    }

    /// <summary>A guest's game overwrites the role names when the role page first opens, so send them once more after that.</summary>
    public static void SendRolesAgain()
    {
        if (Crew.IsServer && Crew.IsBigCrew && ModCheck.Guests().Count > 0) rolesAgainAt = Time.unscaledTime + 1f;
    }
}

[HarmonyPatch(typeof(PlayerManager), nameof(PlayerManager.OnPlayerConnected))]
internal static class CountPlayers
{
    private static void Prefix(NetworkConnection conn, RemoteConnectionStateArgs args)
    {
        GuestWelcome.CountChanges();
        if (args.ConnectionState != RemoteConnectionState.Stopped) return;
        GuestWelcome.Left(conn);
        ModCheck.Forget(conn);
    }
}
