using System;
using System.Collections.Generic;
using System.Linq;
using FishNet.Connection;
using HarmonyLib;

namespace MoreCrew;

/// <summary>The menu polls for "exactly two players". Anyone joining third or later would be stuck on the title screen.</summary>
[HarmonyPatch(typeof(MainMenuUIController), nameof(MainMenuUIController.CheckIfAllPlayersJoin))]
internal static class MenuJoinCheck
{
    private static bool Prefix(MainMenuUIController __instance)
    {
        if (!Crew.IsBigCrew) return true;
        if (!__instance.isInNetworkedState) __instance.NotifyAllPlayersJoined();
        return false;
    }
}

/// <summary>Someone leaving only sends the others back to the title screen if fewer than two people remain.</summary>
[HarmonyPatch(typeof(MainMenuUIController), nameof(MainMenuUIController.NotifyPlayerLeft))]
internal static class MenuPlayerLeft
{
    private static bool Prefix() => Crew.Count < Crew.VanillaPlayers;
}

[HarmonyPatch(typeof(StartGameButtonHandler), nameof(StartGameButtonHandler.UpdateStartButton))]
internal static class StartButton
{
    private static void Postfix(StartGameButtonHandler __instance)
    {
        if (Crew.IsServer && Crew.Connections().Count > Crew.VanillaPlayers && __instance.startButton != null)
            __instance.startButton.gameObject.SetActive(true);
    }
}

/// <summary>Several people may share a role, as long as a seat is left so both roles can be filled.</summary>
[HarmonyPatch(typeof(PlayerManager), nameof(PlayerManager.IsRoleTaken))]
internal static class RoleSharing
{
    private static bool Prefix(PlayerManager __instance, int roleId, ref bool __result)
    {
        int players = Crew.Connections().Count;
        if (players <= Crew.VanillaPlayers) return true;
        __result = roleId != Crew.NoRole && Crew.WithRole(__instance, roleId).Count >= players - 1;
        return false;
    }
}

/// <summary>Players who never picked a role go wherever fewer people are.</summary>
[HarmonyPatch(typeof(PlayerManager), nameof(PlayerManager.AssignFirstAvailableRole))]
internal static class RoleAutoAssign
{
    private static bool Prefix(PlayerManager __instance, NetworkConnection conn, ref int __result)
    {
        if (Crew.Connections().Count <= Crew.VanillaPlayers) return true;
        int towers = Crew.WithRole(__instance, Crew.Tower).Count;
        int pilots = Crew.WithRole(__instance, Crew.Pilot).Count;
        int role = towers <= pilots ? Crew.Tower : Crew.Pilot;
        __instance.AssignRole(conn, role);
        __result = role;
        return false;
    }
}

/// <summary>
/// The role screen has room for one name and one player id per role. Send every name, and put the ids in a TextMeshPro
/// link tag, which is invisible on screen but lets each client see whether it is on the list.
/// </summary>
[HarmonyPatch(typeof(MainMenuTerminalUIController), nameof(MainMenuTerminalUIController.ServerOnRolesChanged))]
internal static class RoleNames
{
    private const string TagStart = "<link=\"";
    private const string TagEnd = "\">";

    private static bool Prefix(MainMenuTerminalUIController __instance)
    {
        var manager = Crew.Manager;
        if (manager == null || Crew.Connections().Count <= Crew.VanillaPlayers) return true;
        var pilots = Crew.WithRole(manager, Crew.Pilot);
        var towers = Crew.WithRole(manager, Crew.Tower);
        __instance.ClientUpdatePlayerNames(Label(__instance, pilots), Label(__instance, towers), FirstId(pilots), FirstId(towers));
        return false;
    }

    private static int FirstId(List<NetworkConnection> conns) => conns.Count == 0 ? -1 : conns[0].ClientId;

    private static string Label(MainMenuTerminalUIController ui, List<NetworkConnection> conns)
    {
        if (conns.Count == 0) return "";
        var names = conns.Select(c =>
        {
            string name = ui.GetPlayerName(c);
            return string.IsNullOrEmpty(name) ? $"Player {c.ClientId}" : name;
        });
        return TagStart + string.Join(",", conns.Select(c => c.ClientId)) + TagEnd + string.Join(", ", names) + "</link>";
    }

    /// <summary>Null when the label has no id list, meaning it came from the unmodified two-player path.</summary>
    public static bool? Lists(string label, int clientId)
    {
        if (label == null || !label.StartsWith(TagStart, StringComparison.Ordinal)) return null;
        int end = label.IndexOf(TagEnd, StringComparison.Ordinal);
        if (end < 0) return null;
        return label.Substring(TagStart.Length, end - TagStart.Length).Split(',').Contains(clientId.ToString());
    }
}

[HarmonyPatch(typeof(MainMenuTerminalUIController), nameof(MainMenuTerminalUIController.ApplyRoleSelectionUI))]
internal static class RoleHighlight
{
    private static void Prefix(MainMenuTerminalUIController __instance)
    {
        var conn = __instance.LocalConnection;
        if (conn == null) return;
        int me = conn.ClientId;
        if (RoleNames.Lists(__instance.pilotPlayerName, me) is bool pilot) __instance.isPilotLocalPlayer = pilot;
        if (RoleNames.Lists(__instance.towerPlayerName, me) is bool tower) __instance.isTowerLocalPlayer = tower;
    }
}

/// <summary>
/// Menu pages are only broadcast when the host turns them, so a late joiner would see the wrong one. Remember the current
/// page and let <see cref="CrewTicker"/> send it again after someone joins.
/// </summary>
internal static class MenuPage
{
    private static Action<MainMenuTerminalUIController> show;

    public static void Remember(Action<MainMenuTerminalUIController> page) => show = page;

    public static void Resend()
    {
        var ui = UnityEngine.Object.FindObjectOfType<MainMenuTerminalUIController>();
        if (ui == null || !ui.IsSpawned) return;
        show?.Invoke(ui);
        ui.ServerOnRolesChanged();
    }
}

[HarmonyPatch(typeof(MainMenuTerminalUIController), nameof(MainMenuTerminalUIController.ClientShowRoleSelectionPanel))]
internal static class PageRoles
{
    private static void Postfix() => MenuPage.Remember(ui => ui.ClientShowRoleSelectionPanel());
}

[HarmonyPatch(typeof(MainMenuTerminalUIController), nameof(MainMenuTerminalUIController.ClientShowLevelSelectorPanel))]
internal static class PageLevels
{
    private static void Postfix(int dlcIndex) => MenuPage.Remember(ui => ui.ClientShowLevelSelectorPanel(dlcIndex));
}

[HarmonyPatch(typeof(MainMenuTerminalUIController), nameof(MainMenuTerminalUIController.ClientShowModeSelectorPanel))]
internal static class PageModes
{
    private static void Postfix() => MenuPage.Remember(ui => ui.ClientShowModeSelectorPanel());
}

[HarmonyPatch(typeof(MainMenuTerminalUIController), nameof(MainMenuTerminalUIController.ClientShowEndlessShiftPanel))]
internal static class PageEndless
{
    private static void Postfix() => MenuPage.Remember(ui => ui.ClientShowEndlessShiftPanel());
}

[HarmonyPatch(typeof(MainMenuTerminalUIController), nameof(MainMenuTerminalUIController.ClientShowDailyChallengePanel))]
internal static class PageDaily
{
    private static void Postfix() => MenuPage.Remember(ui => ui.ClientShowDailyChallengePanel());
}
