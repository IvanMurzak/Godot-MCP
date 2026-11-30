/*
┌──────────────────────────────────────────────────────────────────┐
│  Author: Ivan Murzak (https://github.com/IvanMurzak)             │
│  Repository: GitHub (https://github.com/IvanMurzak/Godot-MCP)    │
│  Copyright (c) 2026 Ivan Murzak                                  │
│  Licensed under the Apache License, Version 2.0.                 │
│  See the LICENSE file in the project root for more information.  │
└──────────────────────────────────────────────────────────────────┘
*/
#nullable enable
using System;
using System.IO;
using com.IvanMurzak.Godot.MCP.Connection;
using com.IvanMurzak.Godot.MCP.UI;
using Microsoft.AspNetCore.SignalR.Client;
using Xunit;

namespace com.IvanMurzak.Godot.MCP.Tests
{
    /// <summary>
    /// Pins the pure-managed presentation logic of the connection panel (<see cref="ConnectionPanelView"/>):
    /// the <see cref="HubConnectionState"/> + <c>keepConnected</c> → <see cref="ConnectionStatus"/> reduction,
    /// the label/button-text/disabled/colour mappings, and the server-URL validation rule. The editor
    /// Control wiring (<c>ConnectionPanel.cs</c>, <c>#if TOOLS</c>) instantiates live Godot nodes and is
    /// verified via the headless Godot smoke (test.md Suite 3) — NOT here.
    ///
    /// <para>
    /// Also covers the mode-toggle persistence round-trip via <see cref="GodotMcpConfigStore"/>, which is
    /// exactly what the panel's mode selector triggers (write <c>ConnectionMode</c> → <c>Save()</c>).
    /// </para>
    /// </summary>
    public class ConnectionPanelViewTests
    {
        // --- Reduce: HubConnectionState + keepConnected -> ConnectionStatus ---

        [Fact]
        public void Reduce_Connected_AndKeepConnected_IsConnected()
        {
            Assert.Equal(ConnectionStatus.Connected,
                ConnectionPanelView.Reduce(HubConnectionState.Connected, keepConnected: true));
        }

        [Fact]
        public void Reduce_Connected_ButNotKeepConnected_IsDisconnected()
        {
            // KeepConnected off means the user asked to disconnect; even a momentarily-Connected hub
            // should read as Disconnected (matches the Unity reference's GetConnectionStatusClass).
            Assert.Equal(ConnectionStatus.Disconnected,
                ConnectionPanelView.Reduce(HubConnectionState.Connected, keepConnected: false));
        }

        [Theory]
        [InlineData(HubConnectionState.Connecting)]
        [InlineData(HubConnectionState.Reconnecting)]
        [InlineData(HubConnectionState.Disconnected)]
        public void Reduce_NotConnected_WhileKeepConnected_IsConnecting(HubConnectionState state)
        {
            // KeepConnected on + not yet Connected = the client is trying/retrying => Connecting.
            Assert.Equal(ConnectionStatus.Connecting,
                ConnectionPanelView.Reduce(state, keepConnected: true));
        }

        [Theory]
        [InlineData(HubConnectionState.Connecting)]
        [InlineData(HubConnectionState.Reconnecting)]
        [InlineData(HubConnectionState.Disconnected)]
        public void Reduce_NotConnected_NotKeepConnected_IsDisconnected(HubConnectionState state)
        {
            Assert.Equal(ConnectionStatus.Disconnected,
                ConnectionPanelView.Reduce(state, keepConnected: false));
        }

        // --- Reduce: exhaustive matrix (every HubConnectionState × keepConnected → expected status) ---

        [Theory]
        // keepConnected = true
        [InlineData(HubConnectionState.Connected, true, ConnectionStatus.Connected)]
        [InlineData(HubConnectionState.Connecting, true, ConnectionStatus.Connecting)]
        [InlineData(HubConnectionState.Reconnecting, true, ConnectionStatus.Connecting)]
        [InlineData(HubConnectionState.Disconnected, true, ConnectionStatus.Connecting)]
        // keepConnected = false (the client is not trying to be connected → always Disconnected)
        [InlineData(HubConnectionState.Connected, false, ConnectionStatus.Disconnected)]
        [InlineData(HubConnectionState.Connecting, false, ConnectionStatus.Disconnected)]
        [InlineData(HubConnectionState.Reconnecting, false, ConnectionStatus.Disconnected)]
        [InlineData(HubConnectionState.Disconnected, false, ConnectionStatus.Disconnected)]
        public void Reduce_FullMatrix(HubConnectionState state, bool keepConnected, ConnectionStatus expected)
        {
            Assert.Equal(expected, ConnectionPanelView.Reduce(state, keepConnected));
        }

        // --- GodotLineLabel (the underlined "Godot" label now carries the status) ---

        [Theory]
        [InlineData(ConnectionStatus.Connected, "Godot: connected")]
        [InlineData(ConnectionStatus.Connecting, "Godot: connecting...")]
        [InlineData(ConnectionStatus.Disconnected, "Godot")]
        public void GodotLineLabel_MapsEachStatus(ConnectionStatus status, string expected)
        {
            Assert.Equal(expected, ConnectionPanelView.GodotLineLabel(status));
        }

        [Fact]
        public void GodotLineLabel_SaysWhenThePluginDidNotStart() =>
            Assert.Equal("Godot: not started, see Output", ConnectionPanelView.GodotLineLabel(ConnectionStatus.Disconnected, startFailed: true));

        // --- ButtonText: "Connect" when disconnected, "Stop" otherwise ---

        [Theory]
        [InlineData(ConnectionStatus.Connected, ConnectionPanelView.ButtonTextStop)]
        [InlineData(ConnectionStatus.Connecting, ConnectionPanelView.ButtonTextStop)]
        [InlineData(ConnectionStatus.Disconnected, ConnectionPanelView.ButtonTextConnect)]
        public void ButtonText_MapsEachStatus(ConnectionStatus status, string expected)
        {
            Assert.Equal(expected, ConnectionPanelView.ButtonText(status));
        }

        // --- StatusColor ---

        [Fact]
        public void StatusColor_DistinctPerStatus()
        {
            var connected = ConnectionPanelView.StatusColor(ConnectionStatus.Connected);
            var connecting = ConnectionPanelView.StatusColor(ConnectionStatus.Connecting);
            var disconnected = ConnectionPanelView.StatusColor(ConnectionStatus.Disconnected);

            Assert.Equal(ConnectionPanelView.ColorConnected, connected);
            Assert.Equal(ConnectionPanelView.ColorConnecting, connecting);
            Assert.Equal(ConnectionPanelView.ColorDisconnected, disconnected);

            // The three are visually distinct (green / amber / gray), not accidentally equal.
            Assert.NotEqual(connected, connecting);
            Assert.NotEqual(connecting, disconnected);
            Assert.NotEqual(connected, disconnected);
        }

        // --- IsValidServerUrl ---

        [Theory]
        [InlineData("http://localhost:8080")]
        [InlineData("https://ai-game.dev")]
        [InlineData("http://127.0.0.1:5300")]
        [InlineData("  http://localhost:9000  ")]   // surrounding whitespace trimmed
        [InlineData("\"https://example.com\"")]      // wrapping quotes trimmed
        [InlineData("https://example.com/")]          // trailing slash tolerated
        public void IsValidServerUrl_AcceptsAbsoluteHttpUrls(string url)
        {
            Assert.True(ConnectionPanelView.IsValidServerUrl(url));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData("localhost:8080")]   // no scheme
        [InlineData("ftp://example.com")] // wrong scheme
        [InlineData("not a url")]
        [InlineData("/relative/path")]
        public void IsValidServerUrl_RejectsNonHttpOrRelative(string? url)
        {
            Assert.False(ConnectionPanelView.IsValidServerUrl(url));
        }

        // --- Mode-toggle persistence round-trip (what the panel's mode selector triggers) ---

        [Fact]
        public void ModeToggle_PersistsAndReloads()
        {
            var dir = Path.Combine(Path.GetTempPath(), "godot-mcp-panel-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, "godot-mcp-config.json");
            try
            {
                // Default config is Cloud; the panel flips it to Custom + saves.
                var config = new GodotMcpConfig { ConnectionMode = GodotMcpConnectionMode.Cloud };
                config.ConnectionMode = GodotMcpConnectionMode.Custom;
                GodotMcpConfigStore.Save(path, config);

                var reloaded = GodotMcpConfigStore.Load(path);
                Assert.NotNull(reloaded);
                Assert.Equal(GodotMcpConnectionMode.Custom, reloaded!.ConnectionMode);

                // And back to Cloud.
                reloaded.ConnectionMode = GodotMcpConnectionMode.Cloud;
                GodotMcpConfigStore.Save(path, reloaded);
                var reloaded2 = GodotMcpConfigStore.Load(path);
                Assert.NotNull(reloaded2);
                Assert.Equal(GodotMcpConnectionMode.Cloud, reloaded2!.ConnectionMode);
            }
            finally
            {
                try { Directory.Delete(dir, recursive: true); } catch { /* best-effort */ }
            }
        }

        // --- Timeline circle state (ConnectionStatus -> TimelinePointState) ---

        [Theory]
        [InlineData(ConnectionStatus.Connected, ConnectionPanelView.TimelinePointState.Online)]
        [InlineData(ConnectionStatus.Connecting, ConnectionPanelView.TimelinePointState.Connecting)]
        [InlineData(ConnectionStatus.Disconnected, ConnectionPanelView.TimelinePointState.Disconnected)]
        public void PointState_MapsEachStatus(ConnectionStatus status, ConnectionPanelView.TimelinePointState expected)
        {
            Assert.Equal(expected, ConnectionPanelView.PointState(status));
        }

        // --- AgentLabel ---

        [Fact]
        public void AgentLabel_NoAgent_IsConnectsOnDemand()
        {
            Assert.Equal("AI agent (connects on demand)", ConnectionPanelView.AgentLabel(null, null));
            Assert.Equal("AI agent (connects on demand)", ConnectionPanelView.AgentLabel("", "1.0"));
            Assert.Equal("AI agent (connects on demand)", ConnectionPanelView.AgentLabel("   ", null));
        }

        [Fact]
        public void AgentLabel_NameOnly_OmitsVersionParens()
        {
            Assert.Equal("AI agent: Cursor", ConnectionPanelView.AgentLabel("Cursor", null));
            Assert.Equal("AI agent: Cursor", ConnectionPanelView.AgentLabel(" Cursor ", "  "));
        }

        [Fact]
        public void AgentLabel_NameAndVersion_IncludesParens()
        {
            Assert.Equal("AI agent: Claude (1.2.0)", ConnectionPanelView.AgentLabel("Claude", "1.2.0"));
            Assert.Equal("AI agent: Claude (1.2.0)", ConnectionPanelView.AgentLabel(" Claude ", " 1.2.0 "));
        }

        // --- Alert visibility: Authorization Required (Cloud, no token) ---

        [Theory]
        [InlineData(true, false, true)]    // cloud + no token -> show
        [InlineData(true, true, false)]    // cloud + token -> hide
        [InlineData(false, false, false)]  // custom -> hide regardless
        [InlineData(false, true, false)]
        public void ShowAuthorizationRequired_OnlyCloudWithoutToken(bool cloud, bool hasToken, bool expected)
        {
            Assert.Equal(expected, ConnectionPanelView.ShowAuthorizationRequired(cloud, hasToken));
        }

        // --- Alert visibility: Connection Required (ready but disconnected) ---

        [Theory]
        // Custom mode, disconnected -> show (Custom never needs a cloud token).
        [InlineData(false, false, ConnectionStatus.Disconnected, true)]
        // Custom mode, connecting / connected -> hide.
        [InlineData(false, false, ConnectionStatus.Connecting, false)]
        [InlineData(false, false, ConnectionStatus.Connected, false)]
        // Cloud + token, disconnected -> show.
        [InlineData(true, true, ConnectionStatus.Disconnected, true)]
        // Cloud + token, connected -> hide.
        [InlineData(true, true, ConnectionStatus.Connected, false)]
        // Cloud WITHOUT token -> the Authorization alert owns this; Connection alert stays hidden.
        [InlineData(true, false, ConnectionStatus.Disconnected, false)]
        [InlineData(true, false, ConnectionStatus.Connecting, false)]
        public void ShowConnectionRequired_RespectsModeTokenAndStatus(
            bool cloud, bool hasToken, ConnectionStatus status, bool expected)
        {
            Assert.Equal(expected, ConnectionPanelView.ShowConnectionRequired(cloud, hasToken, status));
        }

        [Fact]
        public void Alerts_AreMutuallyExclusive_InCloudWithoutToken()
        {
            // In Cloud-mode-without-token the Authorization alert shows and the Connection alert must NOT,
            // so the two never stack on the same condition.
            Assert.True(ConnectionPanelView.ShowAuthorizationRequired(true, false));
            Assert.False(ConnectionPanelView.ShowConnectionRequired(true, false, ConnectionStatus.Disconnected));
        }

        // --- Cloud sign-in / account state (mcp-authorize e1 · PR 5) ---

        [Fact]
        public void CloudSignInStatusLabel_ReflectsCredentialPresence()
        {
            Assert.Equal(ConnectionPanelView.SignedInLabel, ConnectionPanelView.CloudSignInStatusLabel(true));
            Assert.Equal(ConnectionPanelView.SignedOutLabel, ConnectionPanelView.CloudSignInStatusLabel(false));
        }

        [Fact]
        public void CloudSignInStatus_TracksStoredCredential_OnTheConfig()
        {
            // The panel derives its signed-in state from whether a cloud credential is stored — proven here on
            // the real GodotMcpConfig: no credential -> signed out; a stored credential -> signed in.
            var config = new GodotMcpConfig();
            Assert.Equal(ConnectionPanelView.SignedOutLabel,
                ConnectionPanelView.CloudSignInStatusLabel(!string.IsNullOrEmpty(config.CloudToken)));

            config.CloudToken = "cloud-jwt-abc123";
            Assert.Equal(ConnectionPanelView.SignedInLabel,
                ConnectionPanelView.CloudSignInStatusLabel(!string.IsNullOrEmpty(config.CloudToken)));
        }

        [Fact]
        public void CloudSignInStatusColor_IsGreenWhenSignedIn_GrayWhenNot()
        {
            Assert.Equal(ConnectionPanelView.ColorConnected, ConnectionPanelView.CloudSignInStatusColor(true));
            Assert.Equal(ConnectionPanelView.ColorDisconnected, ConnectionPanelView.CloudSignInStatusColor(false));
            Assert.NotEqual(
                ConnectionPanelView.CloudSignInStatusColor(true),
                ConnectionPanelView.CloudSignInStatusColor(false));
        }

        [Theory]
        [InlineData(true, true)]    // "Advanced: use access token" on -> the raw token field is revealed
        [InlineData(false, false)]  // default path -> hidden
        public void ShowCloudTokenField_OnlyUnderAdvancedOptIn(bool useAccessToken, bool expected)
        {
            Assert.Equal(expected, ConnectionPanelView.ShowCloudTokenField(useAccessToken));
        }

        [Fact]
        public void ConnectionUrlLabel_FormatsPinnedUrl_EmptyWhenAbsent()
        {
            Assert.Equal("Connection URL: https://ai-game.dev/mcp/p/228b7b4f",
                ConnectionPanelView.ConnectionUrlLabel("https://ai-game.dev/mcp/p/228b7b4f"));
            Assert.Equal("Connection URL: http://localhost:26610/p/228b7b4f",
                ConnectionPanelView.ConnectionUrlLabel("  http://localhost:26610/p/228b7b4f  "));
            Assert.Equal(string.Empty, ConnectionPanelView.ConnectionUrlLabel(null));
            Assert.Equal(string.Empty, ConnectionPanelView.ConnectionUrlLabel(""));
            Assert.Equal(string.Empty, ConnectionPanelView.ConnectionUrlLabel("   "));
        }

        // --- Cloud signed-in predicate + sign-out / sign-in-outcome copy (unified-machine-auth f1) ---

        [Theory]
        [InlineData(true, null, true)]        // machine-store account signed in (F1 golden path)
        [InlineData(true, "legacy-tok", true)] // both
        [InlineData(false, "legacy-tok", true)] // O8 read-fallback window: the legacy sink still counts
        [InlineData(false, null, false)]
        [InlineData(false, "", false)]
        public void IsCloudSignedIn_MachineStoreOrLegacySink(bool accountSignedIn, string? legacyToken, bool expected)
        {
            Assert.Equal(expected, ConnectionPanelView.IsCloudSignedIn(accountSignedIn, legacyToken));
        }

        [Fact]
        public void SignOutConfirmText_NamesTheMachineWideScope()
        {
            // F6.1: the confirmation must say it signs out ALL tools on this machine — a local-sounding
            // confirm in front of a machine-wide delete would be a consent bug.
            Assert.Contains("ALL", ConnectionPanelView.SignOutConfirmText);
            Assert.Contains("machine", ConnectionPanelView.SignOutConfirmText);
        }

        [Fact]
        public void SignInOutcomeMessage_CoversEveryStatus_AndNeverEchoesUnexpectedDetail()
        {
            static GodotAccountSignInResult Make(GodotAccountSignInStatus status, string? detail = null)
                => (GodotAccountSignInResult)Activator.CreateInstance(
                    typeof(GodotAccountSignInResult),
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic,
                    null, new object?[] { status, detail }, null)!;

            Assert.Contains("Signed in", ConnectionPanelView.SignInOutcomeMessage(Make(GodotAccountSignInStatus.SignedIn)));
            Assert.Contains("Partially", ConnectionPanelView.SignInOutcomeMessage(Make(GodotAccountSignInStatus.PartiallyAuthorized)));
            // NotAuthorized: the device-flow status line already rendered the terminal state — no double message.
            Assert.Equal(string.Empty, ConnectionPanelView.SignInOutcomeMessage(Make(GodotAccountSignInStatus.NotAuthorized)));
            Assert.Contains("lock", ConnectionPanelView.SignInOutcomeMessage(Make(GodotAccountSignInStatus.Busy)));
            Assert.Contains("different account", ConnectionPanelView.SignInOutcomeMessage(Make(GodotAccountSignInStatus.SubjectConflict)));
            Assert.Contains("failed", ConnectionPanelView.SignInOutcomeMessage(Make(GodotAccountSignInStatus.Failed)));
            Assert.Contains("exchange refused", ConnectionPanelView.SignInOutcomeMessage(Make(GodotAccountSignInStatus.Failed, "exchange refused")));
        }

        // --- Authorization-rejected presentation (oauth-client-error-hygiene e2 — the silent-red fix) ---

        /// <summary>
        /// THE e2 pin: signed-in + auth-rejected must RENDER the sign-in-required state. Before e2 the
        /// panel handler early-returned for signed-in users (`if (_connection.Account.IsSignedIn) return;`),
        /// so a dead machine-store credential showed NOTHING — the silent-red bug found in review (same as
        /// Unity's). Restoring that early return (deciding <see cref="ConnectionPanelView.AuthRejectedPresentation.None"/>
        /// for the signed-in case) reddens this test.
        /// </summary>
        [Fact]
        public void AuthorizationRejected_CloudSignedIn_RendersSignInRequired()
        {
            Assert.Equal(
                ConnectionPanelView.AuthRejectedPresentation.SignInRequired,
                ConnectionPanelView.AuthorizationRejectedPresentation(isCloudMode: true, accountSignedIn: true));
        }

        /// <summary>Positive control on the same axis: the signed-out (legacy-sink) rejection keeps its
        /// pre-e2 clear-and-prompt behavior — the fix must not have collapsed the two cases.</summary>
        [Fact]
        public void AuthorizationRejected_CloudSignedOut_ClearsLegacyTokenAndPrompts()
        {
            Assert.Equal(
                ConnectionPanelView.AuthRejectedPresentation.ClearLegacyTokenAndPrompt,
                ConnectionPanelView.AuthorizationRejectedPresentation(isCloudMode: true, accountSignedIn: false));
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void AuthorizationRejected_CustomMode_RendersNothing(bool accountSignedIn)
        {
            // A Custom-mode rejection is the Custom token's concern — never the cloud auth row's.
            Assert.Equal(
                ConnectionPanelView.AuthRejectedPresentation.None,
                ConnectionPanelView.AuthorizationRejectedPresentation(isCloudMode: false, accountSignedIn));
        }

        [Fact]
        public void SignInRequiredStatus_IsRecognizedExactly_SoOnlyItIsCleared()
        {
            // The panel clears a now-disproved "sign in required" line (hub Connected / SignedIn edge)
            // ONLY when the status line is exactly that text — unrelated messages must survive.
            Assert.True(ConnectionPanelView.IsSignInRequiredStatus(ConnectionPanelView.SignInRequiredStatusText));
            Assert.False(ConnectionPanelView.IsSignInRequiredStatus(ConnectionPanelView.AuthorizationRejectedPromptText));
            Assert.False(ConnectionPanelView.IsSignInRequiredStatus(ConnectionPanelView.SignedOutStatusText));
            Assert.False(ConnectionPanelView.IsSignInRequiredStatus(string.Empty));
            Assert.False(ConnectionPanelView.IsSignInRequiredStatus(null));
        }

        [Fact]
        public void SignInRequiredStatusText_TellsTheUserWhatToDo()
        {
            // The generic D4 line (reason-class rendering from the pin's SignInRequiredReason is
            // not wired yet): it must name the state AND the action.
            Assert.Contains("Sign in required", ConnectionPanelView.SignInRequiredStatusText);
            Assert.Contains("Authorize", ConnectionPanelView.SignInRequiredStatusText);
        }

        [Fact]
        public void CustomHost_PersistsAndReloads()
        {
            var dir = Path.Combine(Path.GetTempPath(), "godot-mcp-panel-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, "godot-mcp-config.json");
            try
            {
                // The panel writes CustomHost on a valid URL submit, then Save()s.
                var config = new GodotMcpConfig { CustomHost = "http://localhost:5300" };
                GodotMcpConfigStore.Save(path, config);

                var reloaded = GodotMcpConfigStore.Load(path);
                Assert.NotNull(reloaded);
                Assert.Equal("http://localhost:5300", reloaded!.CustomHost);
            }
            finally
            {
                try { Directory.Delete(dir, recursive: true); } catch { /* best-effort */ }
            }
        }

        [Fact]
        public void ConnectionErrorHint_NamesTheDockStopButton_PlainText_RuntimeLeavesItUnset()
        {
            Assert.Contains("\"" + ConnectionPanelView.ButtonTextStop + "\"", ConnectionPanelView.ConnectionErrorHint);
            Assert.Contains("AI Game Developer", ConnectionPanelView.ConnectionErrorHint);
            Assert.DoesNotContain("<", ConnectionPanelView.ConnectionErrorHint); // Godot's Output shows markup raw
            Assert.Null(new GodotMcpConfig().ConnectionErrorHint);
        }
    }
}
