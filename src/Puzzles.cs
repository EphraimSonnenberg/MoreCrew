using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using FishNet.Connection;
using HarmonyLib;
using Il2CppInterop.Runtime;
using Steamworks;
using Object = UnityEngine.Object;

namespace MoreCrew;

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
        if (SteamMatchmaking.SetLobbyData(lobby, Key, Random.Shared.Next().ToString())) needsNew = false;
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
    private static void Prefix(out UnityEngine.Random.State? __state)
    {
        __state = null;
        if (!Crew.IsBigFlight) return;
        if (!PuzzleSeed.TryGet(out int seed))
        {
            Plugin.Logger.LogWarning("The host sent no puzzle seed. Pilots may see different puzzles.");
            return;
        }
        __state = UnityEngine.Random.state;
        UnityEngine.Random.InitState(seed);
    }

    private static void Finalizer(UnityEngine.Random.State? __state)
    {
        if (__state is UnityEngine.Random.State previous) UnityEngine.Random.state = previous;
    }
}

/// <summary>
/// Puzzles live separately on every player's machine and only the solved count is shared. With several pilots that would count
/// one puzzle once per pilot, so: a solve is counted once, and it also completes the puzzle for everyone else in that role.
/// </summary>
internal static class SharedPuzzles
{
    /// <summary>True while a crewmate's solve is being applied here, so it isn't reported to the host again.</summary>
    public static bool Applying;

    private static readonly Dictionary<PuzzleType, int> reportedByMe = new();

    /// <summary>Host: how many puzzles of a type count as solved, and how many each player has finished.</summary>
    private static readonly Dictionary<(PuzzleOwner, PuzzleType), int> counted = new();
    private static readonly Dictionary<(int, PuzzleOwner, PuzzleType), int> finished = new();

    /// <summary>Host: who sent the message being handled.</summary>
    public static NetworkConnection Reporter;

    private static Il2CppSystem.Action<PuzzleType> listener;

    public static void Reset(PuzzleEventsHandler handler)
    {
        Applying = false;
        reportedByMe.Clear();
        counted.Clear();
        finished.Clear();
        Reporter = null;

        listener ??= DelegateSupport.ConvertDelegate<Il2CppSystem.Action<PuzzleType>>(new Action<PuzzleType>(OnSolved));
        var current = handler.OnPuzzleSolved;
        handler.OnPuzzleSolved = current == null
            ? listener
            : Il2CppSystem.Delegate.Combine(current, listener).Cast<Il2CppSystem.Action<PuzzleType>>();
    }

    public static void Reported(PuzzleType type) => reportedByMe[type] = reportedByMe.GetValueOrDefault(type) + 1;

    /// <summary>
    /// Host: false if a crewmate's solve already covers this one. Players with the mod share one set of puzzles, so a counted
    /// solve finishes it for all of them. A guest has their own random set and has to solve each puzzle themselves, so their
    /// second puzzle of a type only counts once nobody else has solved two. Either way, finishing one full set is enough.
    /// </summary>
    public static bool TryCount(PuzzleType type)
    {
        var manager = Crew.Manager;
        if (manager == null || Reporter == null) return true;
        int role = manager.GetPlayerRole(Reporter);
        var owner = role == Crew.Pilot ? PuzzleOwner.plane : PuzzleOwner.tower;
        int inSharedSet = Object.FindObjectsOfType<NetworkedPuzzle>().Count(p => TypeOf(p) == type && p.puzzleData.puzzleOwner == owner);

        var mine = (Reporter.ClientId, owner, type);
        int solves = finished.GetValueOrDefault(mine) + 1;
        if (ModCheck.HasMod(Reporter) && solves > Math.Max(1, inSharedSet)) return false;
        finished[mine] = solves;
        if (solves <= counted.GetValueOrDefault((owner, type))) return false;
        counted[(owner, type)] = solves;

        foreach (var mate in Crew.WithRole(manager, role))
        {
            if (mate.ClientId == Reporter.ClientId || !ModCheck.HasMod(mate)) continue;
            var theirs = (mate.ClientId, owner, type);
            finished[theirs] = Math.Min(inSharedSet, finished.GetValueOrDefault(theirs) + 1);
        }
        return true;
    }

    private static void OnSolved(PuzzleType type)
    {
        try
        {
            int mine = reportedByMe.GetValueOrDefault(type);
            if (mine > 0)
            {
                reportedByMe[type] = mine - 1;
                return;
            }
            if (Crew.IsBigFlight) CompleteLocally(type);
        }
        catch (Exception e)
        {
            Plugin.Logger.LogError($"Could not share solved puzzle {type}: {e}");
        }
    }

    private static void CompleteLocally(PuzzleType type)
    {
        var local = Crew.LocalPlayer();
        if (local == null) return;
        var owner = local.playerRole == Crew.Pilot ? PuzzleOwner.plane : PuzzleOwner.tower;
        var puzzle = Object.FindObjectsOfType<NetworkedPuzzle>()
            .FirstOrDefault(p => !p.isCompleted && TypeOf(p) == type && p.puzzleData.puzzleOwner == owner);
        if (puzzle == null) return;

        Applying = true;
        try
        {
            puzzle.ForceCompletePuzzle();
        }
        finally
        {
            Applying = false;
        }
        Plugin.Logger.LogInfo($"A crewmate solved {type}.");
    }

    private static PuzzleType TypeOf(NetworkedPuzzle puzzle) =>
        puzzle.puzzleData == null ? PuzzleType.none : puzzle.puzzleData.PuzzleType;
}

[HarmonyPatch(typeof(PuzzleEventsHandler), nameof(PuzzleEventsHandler.Awake))]
internal static class PuzzleSetup
{
    private static void Postfix(PuzzleEventsHandler __instance) => SharedPuzzles.Reset(__instance);
}

[HarmonyPatch(typeof(PuzzleEventsHandler), nameof(PuzzleEventsHandler.ServerNotifyPuzzleComplete))]
internal static class PuzzleReport
{
    private static bool Prefix(PuzzleDataStruct puzzleData)
    {
        if (SharedPuzzles.Applying) return false;
        SharedPuzzles.Reported(puzzleData.PuzzleType);
        return true;
    }
}

[HarmonyPatch]
internal static class PuzzleReporter
{
    private static MethodBase TargetMethod() => Rpc.Find(typeof(PuzzleEventsHandler), "RpcReader___ServerNotifyPuzzleComplete");

    private static void Prefix(NetworkConnection __2) => SharedPuzzles.Reporter = __2;

    private static void Finalizer() => SharedPuzzles.Reporter = null;
}

[HarmonyPatch]
internal static class PuzzleCount
{
    private static MethodBase TargetMethod() => Rpc.Find(typeof(PuzzleEventsHandler), "RpcLogic___ServerNotifyPuzzleComplete");

    private static bool Prefix(PuzzleDataStruct __0)
    {
        if (!Crew.IsBigFlight || SharedPuzzles.TryCount(__0.PuzzleType)) return true;
        Plugin.Logger.LogInfo($"{__0.PuzzleType} was already solved by a crewmate, not counting it twice.");
        return false;
    }
}
