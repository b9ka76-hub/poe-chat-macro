using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace PoeChatMacro
{
    internal sealed partial class MainForm : Form
    {
        private void SaveProfile()
        {
            string name = ProfileStore.Sanitise(inpProfileName.Text);
            if (name.Length == 0) name = ProfileStore.Sanitise(selProfile.SelectedItem);
            if (name.Length == 0)
            {
                UpdateStatus("Type a profile name first.");
                return;
            }
            try
            {
                currentProfile = name;
                ProfileStore.Save(name, CaptureSettings());
                RefreshProfiles();
                UpdateStatus("Profile \"" + name + "\" saved.");
            }
            catch (Exception ex)
            {
                J(Journal.Error, "could not save profile: " + ex.Message);
                UpdateStatus("Could not save profile: " + ex.Message);
            }
        }

        private void DeleteProfile()
        {
            string name = ProfileStore.Sanitise(selProfile.SelectedItem);
            if (name.Length == 0) name = ProfileStore.Sanitise(inpProfileName.Text);
            if (name.Length == 0 || !ProfileStore.Exists(name))
            {
                UpdateStatus("Pick an existing profile to delete.");
                return;
            }
            if (MessageBox.Show("Delete profile \"" + name + "\"?", "PoE Chat Macro",
                                MessageBoxButtons.YesNo) != DialogResult.Yes) return;
            try
            {
                ProfileStore.Delete(name);
                if (string.Equals(currentProfile, name, StringComparison.OrdinalIgnoreCase)) currentProfile = "";
                RefreshProfiles();
                UpdateStatus("Profile \"" + name + "\" deleted.");
            }
            catch (Exception ex)
            {
                J(Journal.Error, "could not delete profile: " + ex.Message);
                UpdateStatus("Could not delete profile: " + ex.Message);
            }
        }

        private void SaveQuietly()
        {
            try { CaptureSettings().Save(); }
            catch (Exception ex) { J(Journal.Error, "settings not saved: " + ex.Message); }
        }

        // What a profile load says when it switches the auto-invite off. The
        // owner's own words, and the only line he sees about it: the status
        // bar is narrow, so the profile's name stays in the selector.
        internal const string AutoInviteOffByProfile = "автоинвайт выключен — так сохранено в профиле";

        // Long enough to survive the two routine lines a profile load writes
        // after this one (RebindHotkeys, then 'Profile "X" loaded.').
        private const int AutoInviteOffPinMs = 12000;

        // Settings -> live state, including the one value the classifier reads
        // from a static. Called by BuildUi, so the ctor, a theme switch and a
        // profile load all go through it.
        private void AdoptInviteSettings(Settings cfg)
        {
            if (cfg == null) return;
            cfg.NormaliseInvite();
            bool wasOn = inviteOn;
            inviteOn = cfg.InviteOn;
            if (!inviteOn && !feedWanted && watcherRunning) StopWatcher(null);   // nobody is left who wants the log

            // Loading a profile that carries the auto-invite off used to switch
            // it off in silence: he read 'Profile "X" loaded.' and then waited
            // for invites that were never coming. Keyed on the switch itself,
            // not on the watcher - that may stay up for the overlay's feed, and
            // a theme switch adopts what was just captured, so it never fires
            // there.
            if (wasOn && !inviteOn)
            {
                J(Journal.App, "profile loaded: " + AutoInviteOffByProfile);
                // Through the form's own SayPinned (Shell.cs), never straight at the bar: this runs at the TOP
                // of BuildUi and the bar it would write to is replaced further down the same call.
                SayPinned(AutoInviteOffByProfile, AutoInviteOffPinMs);
            }
            inviteSlots = cfg.InviteSlots;
            onlyGameFull = cfg.InviteOnlyGameFull;
            // The two message ids belong to one bot and one chat. A profile
            // saved on another evening carries ids that may point at nothing,
            // or at somebody else's chat - so they are only adopted when the
            // bot or the chat actually changes, or when there is nothing live
            // to keep.
            bool sameChat = string.Equals(tgToken ?? "", cfg.TgToken ?? "", StringComparison.Ordinal)
                         && string.Equals(tgChat ?? "", cfg.TgChat ?? "", StringComparison.Ordinal);
            tgOn = cfg.TgOn;
            tgDaily = cfg.TgDaily;
            tgQuestions = cfg.TgQuestions;
            tgSummaryDay = cfg.TgSummaryDay == null ? "" : cfg.TgSummaryDay;
            tgToken = cfg.TgToken;
            tgChat = cfg.TgChat;
            if (!sameChat || (tgStatusId == 0 && tgFullId == 0))
            {
                tgStatusId = cfg.TgStatusId;
                tgFullId = cfg.TgFullId;
            }
            // The overlay: the switch and the place he put the window. Only the mirrors are set here
            // - a profile load must not conjure a window onto his screen while he is reading a
            // settings page. ApplyOverlay (OnShown, and the check box itself) opens it.
            overlayOn = cfg.OverlayOn;
            overlayBounds = OverlayChatWindow.Repair(
                new Rectangle(cfg.OverlayX, cfg.OverlayY, cfg.OverlayW, cfg.OverlayH));
            ReadWidgetSettings(cfg);
            ReadCollectSettings(cfg);
            payOffset = new Point(cfg.PayDx, cfg.PayDy);
            screenOn = cfg.ScreenOn;
            resumeOnLeave = cfg.ResumeOnLeave;
            typeWhenStopped = cfg.TypeWhenStopped;
            SyncTypeWhenStopped();
            inviteBackOn = cfg.InviteBackOn;
            promoteOn = cfg.PromoteOn;
            runnerNick = cfg.RunnerNick == null ? "" : cfg.RunnerNick;
            // The automatic handover (section 9). A profile load is one of the owner actions that cancel a
            // live run (LoadProfile does it before this runs), so nothing here can change a run in flight.
            autoHandover = cfg.AutoHandover;
            runnerChar = cfg.RunnerChar == null ? "" : cfg.RunnerChar;
            handoverSay = cfg.HandoverSay;
            // The two pastes and the key that raises the window (backlog items 1-3). Mirrors only,
            // and set HERE because AdoptInviteSettings runs before BuildShell: the panes and the
            // bind box are built from these fields further down the same call, so a profile load
            // shows the loaded text and not the last profile's.
            pastePartyFullOn = cfg.PastePartyFullOn;
            pastePartyFullText = cfg.PastePartyFull;
            pastePartyFullDelaySec = cfg.PastePartyFullDelayKnown
                ? Pastes.ClampDelay(cfg.PastePartyFullDelaySec)
                : Pastes.PartyFullDelayDefault;
            pasteBossDeadOn = cfg.PasteBossDeadOn;
            pasteBossDeadText = cfg.PasteBossDead;
            bossLinesText = cfg.BossLines == null ? Pastes.BossLinesDefault : cfg.BossLines;
            showKey = (Keys)cfg.ShowKey;
            pastePartyFullKey = (Keys)cfg.PastePartyFullKey;
            pasteBossDeadKey = (Keys)cfg.PasteBossDeadKey;
            autoNextRound = cfg.AutoNextRound;
            nextRoundMinutes = cfg.NextRoundMinutes;
            promoteDy = cfg.PromoteOffsetKnown ? cfg.PromoteDy : Promote.Unknown;
            socialKey = cfg.SocialKey == null ? "" : cfg.SocialKey;
            stencilNotice = cfg.StencilNotice == null ? "" : cfg.StencilNotice;
            PanelShape shape = new PanelShape();
            shape.Y0 = cfg.ScreenY0;
            shape.Pitch = cfg.ScreenPitch;
            shape.X0 = cfg.ScreenX0;
            shape.X1 = cfg.ScreenX1;
            shape.Edge = cfg.ScreenEdge;
            SetPanel(shape);
            gameLogPath = cfg.GameLogPath;
            characterName = cfg.CharacterName;
            ignoreList = cfg.IgnoreList;
            apiKey = cfg.ApiKey;
            apiModel = cfg.ApiModel;
            apiOn = cfg.ApiOn;
            vocab = (cfg.Words == null ? new Vocabulary() : cfg.Words).Repaired();
            wordsDeclined = Vocabulary.Clean(cfg.WordsDeclined);
            askPriceDiv = cfg.AskPriceDiv;
            // Through the same zero-is-the-default reading as ToInviteConfig: a
            // profile from before section 6 must come up at 1 div / 3 min / 25%,
            // not at "no discount, no wait, never".
            haggleDiscountDiv = Settings.Clamp(cfg.HaggleDiscountDiv,
                InviteConfig.HaggleDiscountMin, InviteConfig.HaggleDiscountMax,
                InviteConfig.DefaultHaggleDiscountDiv);
            haggleAfterMinutes = cfg.HaggleAfterMinutes > 0
                ? Math.Min(cfg.HaggleAfterMinutes, InviteConfig.HaggleAfterMinutesMax)
                : InviteConfig.DefaultHaggleAfterMinutes;
            haggleChancePercent = Settings.Clamp(cfg.HaggleChancePercent,
                InviteConfig.HaggleChanceMin, InviteConfig.HaggleChanceMax,
                InviteConfig.DefaultHaggleChancePercent);
            followDecisions = !cfg.DecisionsNoFollow;

            // Loading a profile used to set the live vocabulary but leave the
            // running engine holding the previous one, so a whisper was
            // LABELLED by the new topics and ANSWERED from the old: a topic
            // the new profile has and the old one does not came back with no
            // answer at all. SyncEngineConfig puts both behind the same lock.
            SyncEngineConfig();
        }

        private Settings CaptureSettings()
        {
            return new Settings
            {
                Message = presets[0].Text,
                Presets = presets,
                ActivePreset = activePreset,
                RotatePool = chkRotate.Checked,
                ChannelCommand = inpCommand.Text,
                MessageTag = inpTag.Text,
                AlwaysOnTop = chkTop.Checked,
                StartKey = (int)hkStart.Key,
                StopKey = (int)hkStop.Key,
                Steps = inpSteps.Text,
                MaxTrade = numMaxTrade.Value,
                TradeStart = numTradeStart.Value,
                CycleDelayMs = numCycle.Value,
                JitterMs = numJitter.Value,
                CharDelayMs = numCharDelay.Value,
                OpenChatDelay = numOpenDelay.Value,
                PreSendDelay = numPreSend.Value,
                UseClipboard = chkClipboard.Checked,
                ClearChatBox = chkClear.Checked,
                CloseChatAfter = chkClose.Checked,
                Counter = numCounter.Value,
                CounterStep = numCounterStep.Value,
                OnlyWhenFocused = chkFocus.Checked,
                WindowTitle = inpWindow.Text,
                WindowWidth = ClientSize.Width,
                WindowHeight = ClientSize.Height,
                LastProfile = currentProfile,
                Macros = macros,
                ManualMode = chkManual.Checked,
                DarkTheme = true,

                // Anything added above and forgotten here is lost on a theme
                // switch - WiringTests asserts every one of these round-trips.
                InviteOn = inviteOn,
                InviteSlots = inviteSlots,
                InviteOnlyGameFull = onlyGameFull,
                TgOn = tgOn,
                TgDaily = tgDaily,
                TgQuestions = tgQuestions,
                TgSummaryDay = tgSummaryDay ?? "",
                TgToken = inpTgToken != null ? inpTgToken.Text : tgToken,
                TgChat = tgChat,
                TgStatusId = tgStatusId,
                TgFullId = tgFullId,
                OverlayOn = overlayOn,
                OverlayX = OverlayBounds.X,
                OverlayY = OverlayBounds.Y,
                OverlayW = OverlayBounds.Width,
                OverlayH = OverlayBounds.Height,
                PayDx = PayOffset.X,
                PayDy = PayOffset.Y,
                // The Widgets page (overlay brief 1.6). Stored INVERTED, so a profile written before
                // this page existed reads back as "everything shown" - which is what the window has
                // always drawn. Forgotten here, the four boxes, the channel, the glass and the scale
                // were lost on every save and every theme switch.
                FeedHideMine = !FeedFilterNow.Mine,
                FeedHideWhispersOut = !FeedFilterNow.WhispersOut,
                FeedHideWhispersIn = !FeedFilterNow.WhispersIn,
                FeedHideOthers = !FeedFilterNow.Others,
                FeedOthersGlobal = FeedFilterNow.OthersChannel == FeedChannel.Global,
                OverlayGlass = OverlayGlass,
                OverlayScale = OverlayScale,
                CollectKey = CollectKeySaved,
                CollectRounds = CollectRoundsSaved,
                CollectRemind = CollectRemindSaved,
                ScreenOn = screenOn,
                ResumeOnLeave = resumeOnLeave,
                TypeWhenStopped = typeWhenStopped,
                InviteBackOn = inviteBackOn,
                PromoteOn = promoteOn,
                RunnerNick = runnerNick,
                AutoHandover = autoHandover,
                RunnerChar = runnerChar,
                HandoverSay = handoverSay,
                PastePartyFullOn = pastePartyFullOn,
                PastePartyFull = pastePartyFullText,
                PastePartyFullDelayKnown = true,
                PastePartyFullDelaySec = Pastes.ClampDelay(pastePartyFullDelaySec),
                PasteBossDeadOn = pasteBossDeadOn,
                PasteBossDead = pasteBossDeadText,
                BossLines = bossLinesText,
                ShowKey = ShowKeySaved,
                PastePartyFullKey = PastePartyFullKeySaved,
                PasteBossDeadKey = PasteBossDeadKeySaved,
                AutoNextRound = autoNextRound,
                NextRoundMinutes = nextRoundMinutes,
                PromoteOffsetKnown = promoteDy != Promote.Unknown,
                PromoteDy = promoteDy == Promote.Unknown ? 0 : promoteDy,
                SocialKey = socialKey,
                StencilNotice = stencilNotice,
                ScreenY0 = panel.Y0,
                ScreenPitch = panel.Pitch,
                ScreenX0 = panel.X0,
                ScreenX1 = panel.X1,
                ScreenEdge = panel.Edge,
                GameLogPath = gameLogPath,
                CharacterName = characterName,
                IgnoreList = ignoreList,
                ApiKey = apiKey,
                ApiModel = apiModel,
                ApiOn = apiOn,
                Words = vocab,
                WordsDeclined = wordsDeclined,
                DecisionsNoFollow = !FollowingDecisions(),
                AskPriceDiv = askPriceDiv,
                HaggleDiscountDiv = haggleDiscountDiv,
                HaggleAfterMinutes = haggleAfterMinutes,
                HaggleChancePercent = haggleChancePercent
            };
        }

        private void SaveSettings()
        {
            try
            {
                CaptureSettings().Save();
                UpdateStatus("Настройки сохранены");
            }
            catch (Exception ex)
            {
                J(Journal.Error, "settings not saved: " + ex.Message);
                UpdateStatus("Не удалось сохранить настройки: " + ex.Message);
            }
        }
    }
}
