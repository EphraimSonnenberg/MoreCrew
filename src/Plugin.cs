using System;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;

namespace MoreCrew;

[BepInPlugin(Guid, Name, Version)]
public class Plugin : BasePlugin
{
    public const string Guid = "ephraimsonnenberg.morecrew";
    public const string Name = "MoreCrew";
    public const string Version = "1.0.0";

    internal static ManualLogSource Logger;
    internal static ConfigEntry<int> MaxPlayers;
    internal static ConfigEntry<bool> HideOverlappingBodies;

    public override void Load()
    {
        Logger = Log;

        MaxPlayers = Config.Bind("General", "MaxPlayers", 8,
            new ConfigDescription("Most players allowed in a lobby you create by inviting friends. Only the host's value matters.",
                new AcceptableValueRange<int>(2, 16)));
        HideOverlappingBodies = Config.Bind("General", "HideOverlappingBodies", true,
            "Hide a crewmate's body while they are in the same spot as you, so two pilots in one seat don't block each other's view.");

        var harmony = new Harmony(Guid);
        int failed = 0;
        foreach (var type in typeof(Plugin).Assembly.GetTypes())
        {
            if (type.GetCustomAttributes(typeof(HarmonyPatch), false).Length == 0) continue;
            try
            {
                harmony.CreateClassProcessor(type).Patch();
            }
            catch (Exception e)
            {
                failed++;
                Logger.LogError($"Could not apply {type.Name}: {e}");
            }
        }

        AddComponent<CrewTicker>();

        if (failed == 0)
            Logger.LogInfo($"{Name} {Version} ready. Friend lobbies hold up to {MaxPlayers.Value} players.");
        else
            Logger.LogError($"{failed} patch(es) failed. The game was probably updated; check for a newer {Name}.");
    }
}
