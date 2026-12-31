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

/// <summary>
/// Every machine picks its cockpit puzzles at random. That's fine for one pilot, but several pilots need the same set. The host
/// stores a seed in the Steam lobby well before each flight, and everyone uses it while the puzzles are being picked.
/// </summary>
internal static class PuzzleSeed
{
    private const string Key = "MoreCrewSeed";

    private static bool needsNew = true;

    /// <summary>Host: use a different set next time. Called once everybody has built the current one.</summary>
    public static void Renew() => needsNew = true;

    public static void HostUpdate()
    {
        if (!needsNew || !Lobby.IsHost || Lobby.Id is not CSteamID lobby) return;
        if (SteamMatchmaking.SetLobbyData(lobby, Key, System.Random.Shared.Next().ToString())) needsNew = false;
    }

    public static bool TryGet(out int seed)
    {
        seed = 0;
        return Lobby.Id is CSteamID lobby && int.TryParse(SteamMatchmaking.GetLobbyData(lobby, Key), out seed);
    }
}

[HarmonyPatch(typeof(PuzzleFactory), nameof(PuzzleFactory.SpawnPuzzles))]
internal static class SamePuzzlesForEveryone
{
    private static void Prefix(out Random.State? __state)
    {
        __state = null;
        if (!Crew.IsBigCrew) return;
        if (!PuzzleSeed.TryGet(out int seed))
        {
            Plugin.Logger.LogWarning("The host sent no puzzle seed. Pilots may see different puzzles.");
            return;
        }
        __state = Random.state;
        Random.InitState(seed);
    }

    private static void Postfix(Random.State? __state)
    {
        if (__state is Random.State previous) Random.state = previous;
    }
}
