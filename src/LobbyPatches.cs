using HarmonyLib;

namespace MoreCrew;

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
