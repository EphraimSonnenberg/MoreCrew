using System;
using Steamworks;
using UnityEngine;

namespace MoreCrew;

/// <summary>Slow background checks that have no single game event to hang on.</summary>
public class CrewTicker : MonoBehaviour
{
    private const float Interval = 0.5f;

    private float nextTick;
    private int knownPlayers;
    private float resendPageAt = -1f;
    private int resendsLeft;
    private bool? lobbyOpen;

    public CrewTicker(IntPtr pointer) : base(pointer) { }

    private void Update()
    {
        if (Time.unscaledTime < nextTick) return;
        nextTick = Time.unscaledTime + Interval;
        try
        {
            Crew.Track();
            Lobby.Refresh();
            ModCheck.Announce();
            if (Crew.IsServer) HostTick();
            else Forget();
            if (Crew.InMenu) RefreshRoleNames();
            else SeparateOverlappingCrew();
        }
        catch (Exception e)
        {
            Plugin.Logger.LogError(e);
        }
    }

    private void Forget()
    {
        knownPlayers = 0;
        resendsLeft = 0;
        lobbyOpen = null;
        GuestWelcome.Reset();
        MenuPage.Reset();
        PuzzleSeed.Renew();
    }

    private void HostTick()
    {
        int players = Crew.Connections().Count;
        bool joined = players > knownPlayers, left = players < knownPlayers;
        knownPlayers = players;

        if (Crew.InMenu)
        {
            if (left) MenuPage.ResendRoles();
            ShowPageToLateJoiners(joined && players > Crew.VanillaPlayers);
            GuestWelcome.Update();
        }
        else
        {
            GuestWelcome.Reset();
            MenuPage.Reset();
            if (left && Crew.IsBigFlight) RoleLost.Check();
            ReadyGate.Update();
        }

        SpawnWhenEveryoneLoaded.Update();
        UpdateLobbyDoor();
        PuzzleSeed.HostUpdate();
    }

    /// <summary>Someone joined after the first pair: show them the page the host is on. Twice, in case they load slowly.</summary>
    private void ShowPageToLateJoiners(bool joined)
    {
        if (joined)
        {
            resendsLeft = 2;
            resendPageAt = Time.unscaledTime + 2f;
        }
        if (resendsLeft == 0 || Time.unscaledTime < resendPageAt) return;
        resendsLeft--;
        resendPageAt = Time.unscaledTime + 3f;
        MenuPage.Resend();
    }

    /// <summary>The game can't add players mid-flight, so close the lobby while flying.</summary>
    private void UpdateLobbyDoor()
    {
        bool open = Crew.InMenu;
        if (lobbyOpen == open) return;
        if (!Lobby.IsHost || Lobby.Id is not CSteamID lobby) return;
        if (!SteamMatchmaking.SetLobbyJoinable(lobby, open)) return;
        lobbyOpen = open;
        Plugin.Logger.LogInfo(open ? "Lobby open." : "Lobby closed while flying.");
    }

    /// <summary>
    /// The first time the role page opens, the game's translation script writes "Not Selected" over names that were already
    /// there. Someone joining late would never see who has which role.
    /// </summary>
    private static void RefreshRoleNames()
    {
        if (!Crew.IsBigCrew) return;
        var ui = FindObjectOfType<MainMenuTerminalUIController>();
        if (ui == null) return;
        if (IsStale(ui.pilotButton, ui.pilotPlayerName) || IsStale(ui.towerButton, ui.towerPlayerName)) ui.ApplyRoleSelectionUI();
    }

    private static bool IsStale(RoleSelectButton button, string name) =>
        !string.IsNullOrEmpty(name) && button != null && button.playerNameText != null && button.playerNameText.text != name;

    /// <summary>People sharing a role start in the same spot, so they shouldn't block each other's view or push each other.</summary>
    private static void SeparateOverlappingCrew()
    {
        if (!Crew.IsBigFlight) return;
        var local = Crew.LocalPlayer();
        if (local == null) return;
        var here = local.transform.position;
        var myBody = local.GetComponent<CharacterController>();
        foreach (var other in FindObjectsOfType<Player>())
        {
            if (other.Pointer == local.Pointer || other.playerRole != local.playerRole) continue;

            var body = other.GetComponent<CharacterController>();
            if (myBody != null && body != null && myBody.enabled && body.enabled) Physics.IgnoreCollision(myBody, body, true);

            if (!Plugin.HideOverlappingBodies.Value) continue;
            bool hide = (other.transform.position - here).sqrMagnitude < 0.8f * 0.8f;
            foreach (var renderer in other.GetComponentsInChildren<Renderer>(true)) renderer.forceRenderingOff = hide;
        }
    }
}
