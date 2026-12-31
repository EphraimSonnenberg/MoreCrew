using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using FishNet.Connection;
using HarmonyLib;
using Il2CppInterop.Runtime;
using UnityEngine;
using Object = UnityEngine.Object;

namespace MoreCrew;

/// <summary>
/// The host spawns everyone when its counter of loaded players reaches exactly two. Starting the counter below zero makes it
/// reach two when the last of N players has loaded.
/// </summary>
[HarmonyPatch(typeof(PlayerSpawner), nameof(PlayerSpawner.Start))]
internal static class SpawnWhenEveryoneLoaded
{
    public static PlayerSpawner Waiting;
    public static int Expected;

    private static void Prefix(PlayerSpawner __instance)
    {
        Waiting = null;
        if (!Crew.IsServer) return;
        int players = Crew.Connections().Count;
        if (players <= Crew.VanillaPlayers) return;
        __instance.playerCount = Crew.VanillaPlayers - players;
        Waiting = __instance;
        Expected = players;
        Plugin.Logger.LogInfo($"Waiting for {players} players to load.");
    }
}

[HarmonyPatch(typeof(PlayerSpawner), nameof(PlayerSpawner.SpawnPlayers))]
internal static class FillBothRoles
{
    private static void Prefix()
    {
        SpawnWhenEveryoneLoaded.Waiting = null;
        PuzzleSeed.Renew();
        var manager = Crew.Manager;
        if (manager == null || Crew.Connections().Count <= Crew.VanillaPlayers) return;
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

/// <summary>
/// Puzzles live separately on every player's machine and only the solved count is shared. With several pilots that would count
/// one puzzle once per pilot, so: a solve is counted once, and it also completes the puzzle for everyone else in that role.
/// </summary>
internal static class SharedPuzzles
{
    /// <summary>True while a crewmate's solve is being applied here, so it isn't reported to the host again.</summary>
    public static bool Applying;

    private static readonly Dictionary<PuzzleType, int> reportedByMe = new();
    private static readonly Dictionary<PuzzleType, int> countedByHost = new();
    private static Il2CppSystem.Action<PuzzleType> listener;

    public static void Reset(PuzzleEventsHandler handler)
    {
        Applying = false;
        reportedByMe.Clear();
        countedByHost.Clear();

        listener ??= DelegateSupport.ConvertDelegate<Il2CppSystem.Action<PuzzleType>>(new Action<PuzzleType>(OnSolved));
        var current = handler.OnPuzzleSolved;
        handler.OnPuzzleSolved = current == null
            ? listener
            : Il2CppSystem.Delegate.Combine(current, listener).Cast<Il2CppSystem.Action<PuzzleType>>();
    }

    public static void Reported(PuzzleType type) => reportedByMe[type] = reportedByMe.GetValueOrDefault(type) + 1;

    /// <summary>Host: false if every puzzle of this type is already solved, i.e. two players finished the same one.</summary>
    public static bool TryCount(PuzzleType type)
    {
        int available = Math.Max(1, Object.FindObjectsOfType<NetworkedPuzzle>().Count(p => TypeOf(p) == type));
        int counted = countedByHost.GetValueOrDefault(type);
        if (counted >= available) return false;
        countedByHost[type] = counted + 1;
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
            if (Crew.IsBigCrew) CompleteLocally(type);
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
internal static class PuzzleCount
{
    private static MethodBase TargetMethod() => Rpc.Find(typeof(PuzzleEventsHandler), "RpcLogic___ServerNotifyPuzzleComplete");

    private static bool Prefix(PuzzleDataStruct __0)
    {
        if (!Crew.IsBigCrew || SharedPuzzles.TryCount(__0.PuzzleType)) return true;
        Plugin.Logger.LogInfo($"{__0.PuzzleType} was already solved by a crewmate, not counting it twice.");
        return false;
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
    private static bool Prefix() => !Crew.IsBigCrew || Crew.IsLocalPlayerLead();
}

/// <summary>Tutorials continue once two players are ready. Hold the messages back until everyone is.</summary>
internal static class ReadyGate
{
    private sealed class Pending
    {
        public Object Handler;
        public Action<NetworkConnection> Forward;
        public readonly List<NetworkConnection> Ready = new();
        public bool Done;
    }

    private static readonly Dictionary<IntPtr, Pending> gates = new();

    /// <summary>True lets the game handle the message itself.</summary>
    public static bool Handle(Object handler, NetworkConnection conn, Action<NetworkConnection> forward)
    {
        if (!Crew.IsBigCrew) return true;
        if (!gates.TryGetValue(handler.Pointer, out var gate))
            gates[handler.Pointer] = gate = new Pending { Handler = handler, Forward = forward };
        if (!gate.Done && gate.Ready.All(c => c.ClientId != conn.ClientId)) gate.Ready.Add(conn);
        TryOpen(gate);
        return false;
    }

    /// <summary>Also checked on a timer, in case the last person we were waiting for leaves.</summary>
    public static void Update()
    {
        foreach (var key in gates.Keys.ToList())
        {
            if (gates[key].Handler == null) gates.Remove(key);
            else TryOpen(gates[key]);
        }
    }

    private static void TryOpen(Pending gate)
    {
        if (gate.Done || gate.Ready.Count < Crew.VanillaPlayers || gate.Ready.Count < Crew.Count) return;
        gate.Done = true;
        // Exactly two, because the game would trigger again for every message past the second.
        for (int i = 0; i < Crew.VanillaPlayers; i++) gate.Forward(gate.Ready[i]);
    }
}

[HarmonyPatch]
internal static class TutorialReady
{
    private static readonly MethodInfo logic = Rpc.Find(typeof(TutorialSceneHandler), "RpcLogic___ServerSetReady");

    private static MethodBase TargetMethod() => Rpc.Find(typeof(TutorialSceneHandler), "RpcReader___ServerSetReady");

    private static bool Prefix(TutorialSceneHandler __instance, NetworkConnection __2) =>
        ReadyGate.Handle(__instance, __2, c => logic.Invoke(__instance, new object[] { c }));
}

[HarmonyPatch]
internal static class InteractiveTutorialReady
{
    private static readonly MethodInfo logic = Rpc.Find(typeof(TutorialInteractiveSceneHandler), "RpcLogic___ServerSetReady");

    private static MethodBase TargetMethod() => Rpc.Find(typeof(TutorialInteractiveSceneHandler), "RpcReader___ServerSetReady");

    private static bool Prefix(TutorialInteractiveSceneHandler __instance, NetworkConnection __2) =>
        ReadyGate.Handle(__instance, __2, c => logic.Invoke(__instance, new object[] { c }));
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
        if (!Crew.IsBigCrew) return true;
        Plugin.Logger.LogInfo("More than two players: score not sent to the online leaderboard.");
        return false;
    }
}

internal static class Rpc
{
    /// <summary>FishNet adds a hash to generated method names, so look them up by the readable part.</summary>
    public static MethodInfo Find(Type type, string prefix) =>
        AccessTools.GetDeclaredMethods(type).FirstOrDefault(m => m.Name.StartsWith(prefix, StringComparison.Ordinal))
        ?? throw new MissingMethodException(type.Name, prefix);
}
