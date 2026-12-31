using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using FishNet.Connection;
using HarmonyLib;
using Object = UnityEngine.Object;

namespace MoreCrew;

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
        if (!Crew.IsBigFlight) return true;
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
        if (gate.Done) return;
        var here = Crew.Connections();
        gate.Ready.RemoveAll(c => here.All(h => h.ClientId != c.ClientId));
        if (gate.Ready.Count < Crew.VanillaPlayers || gate.Ready.Count < here.Count) return;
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
