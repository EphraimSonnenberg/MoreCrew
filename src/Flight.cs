using System.Linq;
using System.Reflection;
using FishNet.Connection;
using HarmonyLib;
using UnityEngine;

namespace MoreCrew;

/// <summary>
/// The host spawns everyone when its counter of loaded players reaches exactly two. Starting the counter below zero makes it
/// reach two when the last of N players has loaded. The menu does the same after a flight, to give everyone their voice chat.
/// </summary>
[HarmonyPatch(typeof(PlayerSpawner), nameof(PlayerSpawner.Start))]
internal static class SpawnWhenEveryoneLoaded
{
    /// <summary>Someone who left may already have been counted, so give the rest a moment.</summary>
    private const float GraceSeconds = 10f;
    private const float GiveUpSeconds = 60f;

    private static PlayerSpawner waiting;
    private static int expected;
    private static float readySince;
    private static float leftSince;

    private static void Prefix(PlayerSpawner __instance)
    {
        Done();
        if (!Crew.IsServer) return;
        int players = Crew.Connections().Count;
        if (players <= Crew.VanillaPlayers) return;
        __instance.playerCount = Crew.VanillaPlayers - players;
        waiting = __instance;
        expected = players;
        Plugin.Logger.LogInfo($"Waiting for {players} players to load.");
    }

    public static void Done()
    {
        waiting = null;
        readySince = leftSince = -1f;
    }

    /// <summary>If someone leaves while loading, the counter never gets there. Called on a timer.</summary>
    public static void Update()
    {
        int players = Crew.Connections().Count;
        if (waiting == null || players >= expected || players < Crew.VanillaPlayers) return;

        float now = Time.unscaledTime;
        if (leftSince < 0f) leftSince = now;
        int loaded = waiting.playerCount - (Crew.VanillaPlayers - expected);
        if (readySince < 0f && loaded >= players) readySince = now;
        if ((readySince < 0f || now < readySince + GraceSeconds) && now < leftSince + GiveUpSeconds) return;

        Plugin.Logger.LogInfo("A player left while loading. Starting without them.");
        var spawner = waiting;
        spawner.playerCount = Crew.VanillaPlayers + 1; // so a late loader can't make it hit two and spawn everyone again
        var loading = Object.FindObjectOfType<LoadingCanvasHandler>();
        if (loading != null) loading.RequestDestroyLoadingCanvas();
        spawner.SpawnPlayers();
    }
}

[HarmonyPatch(typeof(PlayerSpawner), nameof(PlayerSpawner.SpawnPlayers))]
internal static class FillBothRoles
{
    private static void Prefix()
    {
        SpawnWhenEveryoneLoaded.Done();
        PuzzleSeed.Renew();
        var manager = Crew.Manager;
        if (manager == null) return;
        if (Crew.WithRole(manager, Crew.NoRole).Count > 0) return; // auto-assign will fill the empty role
        FillIfEmpty(manager, Crew.Tower, Crew.Pilot);
        FillIfEmpty(manager, Crew.Pilot, Crew.Tower);
    }

    private static void FillIfEmpty(PlayerManager manager, int role, int from)
    {
        if (Crew.WithRole(manager, role).Count > 0) return;
        var donors = Crew.WithRole(manager, from);
        if (donors.Count > 1) manager.AssignRole(donors[^1], role);
    }
}

/// <summary>A flight can't be finished without a pilot or without a tower, so go back to the menu if the last one leaves.</summary>
internal static class RoleLost
{
    public static void Check()
    {
        var manager = Crew.Manager;
        if (manager == null || Object.FindObjectOfType<Player>() == null) return;
        bool pilots = Crew.WithRole(manager, Crew.Pilot).Count > 0;
        bool towers = Crew.WithRole(manager, Crew.Tower).Count > 0;
        if (pilots && towers) return;
        Plugin.Logger.LogInfo($"The last {(pilots ? "tower" : "pilot")} player left. Going back to the menu.");
        ServerSceneManager.Instance.LoadMainMenuSceneFromGame();
    }
}

/// <summary>Finishing a puzzle in front of the hijacker fails the flight. That's only for whoever really solved it.</summary>
[HarmonyPatch(typeof(PuzzleEventsHandler), nameof(PuzzleEventsHandler.ServerNotifyLevelFailedWithEnemy))]
internal static class HijackerFail
{
    private static bool Prefix() => !SharedPuzzles.Applying;
}

/// <summary>Every pilot gets their own missile warning. Only the first pilot's result decides the flight.</summary>
[HarmonyPatch(typeof(PuzzleEventsHandler), nameof(PuzzleEventsHandler.ServerNotifyLevelFailedWithMissile))]
internal static class MissileFail
{
    private static bool Prefix() => !Crew.IsBigFlight || Crew.IsLocalPlayerLead();
}

/// <summary>The same rule on the host, for guests, whose own game reports every missile.</summary>
[HarmonyPatch]
internal static class GuestMissileFail
{
    private static MethodBase TargetMethod() => Rpc.Find(typeof(PuzzleEventsHandler), "RpcReader___ServerNotifyLevelFailedWithMissile");

    private static bool Prefix(NetworkConnection __2)
    {
        var manager = Crew.Manager;
        if (!Crew.IsBigFlight || manager == null || __2 == null) return true;
        return Crew.WithRole(manager, manager.GetPlayerRole(__2)).All(c => c.ClientId >= __2.ClientId);
    }
}

/// <summary>Keep big-crew scores off the online leaderboards, which are meant for two players.</summary>
[HarmonyPatch(typeof(SteamDailyFlightLeaderboard), nameof(SteamDailyFlightLeaderboard.UploadResult))]
internal static class DailyLeaderboard
{
    private static bool Prefix() => Leaderboards.Allowed();
}

[HarmonyPatch(typeof(SteamLeaderboard), nameof(SteamLeaderboard.UploadScore))]
internal static class EndlessLeaderboard
{
    private static bool Prefix() => Leaderboards.Allowed();
}

internal static class Leaderboards
{
    public static bool Allowed()
    {
        if (!Crew.IsBigFlight) return true;
        Plugin.Logger.LogInfo("More than two players: score not sent to the online leaderboard.");
        return false;
    }
}
