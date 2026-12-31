using System.Linq;
using FishNet.Connection;
using FishNet.Transporting;
using HarmonyLib;
using Steamworks;
using UnityEngine;

namespace MoreCrew;

/// <summary>The Steam lobby we're in. Kept here because the game's own handler isn't guaranteed to exist during a flight.</summary>
internal static class Lobby
{
    public static CSteamID? Id;
    public static bool IsHost;

    public static void Refresh()
    {
        var handler = Object.FindObjectOfType<SteamLobbyHandler>();
        if (handler == null) return;
        Id = handler.IsInLobby ? handler._lobbyID : null;
        IsHost = handler.IsHost;
    }
}

/// <summary>Friend lobbies get the bigger size. Public matchmaking stays at two, so strangers without the mod are unaffected.</summary>
[HarmonyPatch(typeof(SteamLobbyHandler), nameof(SteamLobbyHandler.CreateFriendOnlyLobby))]
internal static class FriendLobbySize
{
    private static void Prefix(SteamLobbyHandler __instance)
    {
        int max = Plugin.MaxPlayers.Value;
        __instance._maxPlayers = max;

        var transport = __instance._transport;
        if (transport != null && transport._maximumClients < max)
        {
            transport._maximumClients = (ushort)max;
            transport.SetMaximumClients(max);
        }
        Plugin.Logger.LogInfo($"Creating a friend lobby for up to {max} players.");
    }
}

[HarmonyPatch(typeof(SteamLobbyHandler), nameof(SteamLobbyHandler.CreatePublicLobby))]
internal static class PublicLobbySize
{
    private static void Prefix(SteamLobbyHandler __instance) => __instance._maxPlayers = Crew.VanillaPlayers;
}

[HarmonyPatch(typeof(SteamLobbyHandler), nameof(SteamLobbyHandler.MatchmakeRandomPerson))]
internal static class MatchmakingLobbySize
{
    private static void Prefix(SteamLobbyHandler __instance) => __instance._maxPlayers = Crew.VanillaPlayers;
}

/// <summary>The game closes the lobby for everyone as soon as one person disconnects. Only do that when nobody is left to play with.</summary>
[HarmonyPatch(typeof(ClientConnectionHandler), nameof(ClientConnectionHandler.ServerManager_OnRemoteConnectionState))]
internal static class LobbySurvivesLeaver
{
    private static bool Prefix(NetworkConnection conn, RemoteConnectionStateArgs args)
    {
        if (args.ConnectionState != RemoteConnectionState.Stopped || conn == null) return true;
        int remaining = Crew.Connections().Count(c => c.ClientId != conn.ClientId);
        if (remaining < Crew.VanillaPlayers) return true;
        Plugin.Logger.LogInfo($"Player {conn.ClientId} left. {remaining} players remain.");
        return false;
    }
}
