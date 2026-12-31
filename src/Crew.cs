using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using FishNet;
using FishNet.Connection;
using HarmonyLib;
using Object = UnityEngine.Object;

namespace MoreCrew;

/// <summary>Shared lookups about who is playing and in which role.</summary>
internal static class Crew
{
    public const int NoRole = 0;
    public const int Tower = 1;
    public const int Pilot = 2;

    /// <summary>The player count the game was written for. At or below it the mod leaves the game alone.</summary>
    public const int VanillaPlayers = 2;

    public static PlayerManager Manager => PlayerManager.Instance;

    /// <summary>
    /// Player count. The host knows it first-hand. Others use the synced number, which the host sets to two for a moment when
    /// a guest arrives (see <see cref="GuestWelcome"/>).
    /// </summary>
    public static int Count
    {
        get
        {
            var manager = Manager;
            if (manager == null) return 0;
            return IsServer && manager.players != null ? manager.players.Count : manager.GetPlayersCount();
        }
    }

    public static bool IsBigCrew => Count > VanillaPlayers;

    public static bool InMenu { get; private set; }

    private static bool startedBig;

    /// <summary>True for the whole flight if it had more than two players at any point, even if some have left since.</summary>
    public static bool IsBigFlight => startedBig || IsBigCrew;

    /// <summary>Called on a timer.</summary>
    public static void Track()
    {
        InMenu = Object.FindObjectOfType<MainMenuUIController>() != null;
        startedBig = !InMenu && IsBigFlight;
    }

    public static bool IsServer => InstanceFinder.IsServer;

    /// <summary>Connected players in join order. Host only.</summary>
    public static List<NetworkConnection> Connections()
    {
        var result = new List<NetworkConnection>();
        var players = Manager?.players;
        if (players == null) return result;
        for (int i = 0; i < players.Count; i++) result.Add(players[i]);
        return result;
    }

    public static List<NetworkConnection> WithRole(PlayerManager manager, int role)
    {
        var result = new List<NetworkConnection>();
        foreach (var conn in Connections())
            if (manager.GetPlayerRole(conn) == role) result.Add(conn);
        return result;
    }

    public static Player LocalPlayer()
    {
        foreach (var player in Object.FindObjectsOfType<Player>())
            if (player.isLocalPlayer) return player;
        return null;
    }

    /// <summary>
    /// True for exactly one player per role. Used for events that every pilot simulates locally but that must only be
    /// reported once.
    /// </summary>
    public static bool IsLocalPlayerLead()
    {
        var local = LocalPlayer();
        if (local == null || local.playerController == null) return true;
        int mine = local.playerController.OwnerId;
        foreach (var other in Object.FindObjectsOfType<Player>())
        {
            if (other.playerRole != local.playerRole || other.playerController == null) continue;
            int id = other.playerController.OwnerId;
            if (id >= 0 && id < mine) return false;
        }
        return true;
    }
}

internal static class Rpc
{
    /// <summary>FishNet adds a hash to generated method names, so look them up by the readable part.</summary>
    public static MethodInfo Find(Type type, string prefix) =>
        AccessTools.GetDeclaredMethods(type).FirstOrDefault(m => m.Name.StartsWith(prefix, StringComparison.Ordinal))
        ?? throw new MissingMethodException(type.Name, prefix);
}
