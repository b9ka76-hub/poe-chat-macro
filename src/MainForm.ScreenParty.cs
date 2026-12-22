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
        // Written on the UI thread (a calibration, a profile load) and read
        // on the watcher thread every two seconds. A five-field struct is not
        // assigned atomically: without this lock the watcher can read a Y0
        // from one calibration and a Pitch from the next and count a party
        // that is not there, confidently and with readable = true.
        private readonly object panelLock = new object();

        private PanelShape PanelNow()
        {
            lock (panelLock) { return panel; }
        }

        private void SetPanel(PanelShape shape)
        {
            lock (panelLock) { panel = shape; }
        }

        private bool PanelReady()
        {
            PanelShape p = PanelNow();
            return screenOn && p.Pitch > 0 && p.Edge > 0;
        }

        // "Калибровать": finds the panel's geometry on whatever monitor and UI
        // scale this is, so nothing is hardcoded to the owner's 1920x1080.
        // Every press answers, and every answer is different from the last one:
        // a refusal used to repeat the same sentence word for word, so from his
        // side the button looked dead. The counter is what proves it fired, and
        // Describe is what tells us WHY it refused on a machine we cannot see.
        private int calPresses;

        private void CalibratePanel()
        {
            calPresses++;
            string tag = " #" + calPresses;

            // The game, and nothing else. GreyStrip takes the top-left corner
            // of the SCREEN, so with another window in front it measures that
            // window - and on 2026-12-22 it did: a press that reported "row
            // 264, pitch 57, 3 in the party" had measured Visual Studio Code,
            // and SetPanel then saved that geometry for the round to count
            // people by. PollPanel has always checked this; calibration, which
            // is the one that writes the setting down, never did.
            if (!StillTheGame())
            {
                string wrong = "окно игры не впереди - переключись в "
                    + WindowTitleWanted() + " и нажми ещё раз" + tag;
                SayScreen(wrong);
                LogGameSaid("screen", "calibrate" + tag + " refused: not the game");
                J(Journal.Calib, "press" + tag + " refused: foreground is \""
                    + ScreenGrab.ForegroundTitle() + "\", not the game");
                return;
            }

            int w, h;
            string error;
            byte[] grey = ScreenGrab.GreyStrip(0, 0, ScreenBandW, ScreenBandH,
                out w, out h, out error);
            if (grey == null)
            {
                string dead = "не вышло снять экран: " + error + tag;
                SayScreen(dead);
                LogGameSaid("screen", "calibrate" + tag + ": " + dead);
                J(Journal.Calib, "press" + tag + " no capture: " + error);
                return;
            }

            string seen = PartyPanel.Describe(grey, w, h);
            PanelShape got = PartyPanel.Calibrate(grey, w, h, out error);
            // Every press keeps its strip, whatever came of it: a calibration
            // that locked onto scenery is only provable from the picture.
            KeepShot("calibrate" + tag, grey, w, h);
            if (got.Pitch <= 0)
            {
                J(Journal.Calib, "press" + tag + " refused: " + error + " | " + seen);
                string refused = error + tag + " | " + seen;
                SayScreen(refused);
                // Into the decision feed as well, so it survives the next press
                // and he can scroll back to the reading that explains it.
                LogGameSaid("screen", "calibrate" + tag + " refused: " + seen);
                return;
            }

            SetPanel(got);
            bool readable;
            int count = PartyPanel.Count(grey, w, h, got, PanelRows, out readable);
            J(Journal.Calib, "press" + tag + " settled: row=" + got.Y0 + " pitch=" + got.Pitch
                + " x=" + got.X0 + ".." + got.X1 + " edge=" + got.Edge
                + " count=" + (readable ? count.ToString(CultureInfo.InvariantCulture) : "?")
                + " | " + seen);
            SayScreen("готово: строка " + got.Y0 + ", шаг " + got.Pitch
                + ", сейчас в пати " + (readable ? count.ToString() : "?")
                + tag + " | " + seen);
            SaveQuietly();
        }
        private int invitesBack;

        // Everything this feature does or refuses to do, in the feed he reads
        // when he asks why it did nothing.
        private void SayInviteBack(string what)
        {
            LogGameSaid("invite-back", what);
        }

        // Close the Social panel on the way out. Best effort: if the key
        // itself will not send there is nothing further to try, and leaving
        // the panel open is a cosmetic problem, not a dangerous one.
        private void ClosePanel(int scan)
        {
            if (scan == 0) return;
            // Not if he has alt-tabbed: the key would be typed into whatever
            // he switched to. Checked here rather than at every call site, so
            // there is one place that can get it wrong.
            if (!StillTheGame()) return;
            try { PoeInput.Tap((ushort)scan); }
            catch (Exception) { }
        }

        private void GiveUp(int scan, string why)
        {
            ClosePanel(scan);
            SayInviteBack(why);
        }

        // Wait until a piece of text is on screen, by looking again - not by
        // sleeping for however long the game usually takes. Re-grabs the box
        // every LookEveryMs until the deadline, and the box is small because
        // a whole-frame search is about 1.6 thousand million comparisons.
        //
        // The box is in screen pixels; what comes back is in screen pixels
        // too, so the caller never has to add an origin back on and get it
        // wrong.
        private bool WaitForText(Stencil want, int bx, int by, int bw, int bh, int msMax,
                                 out int foundX, out int foundY, out int score)
        {
            foundX = 0;
            foundY = 0;
            score = 0;
            if (want.W <= 0 || bw <= 0 || bh <= 0) return false;

            int deadline = Environment.TickCount + msMax;
            while (true)
            {
                int w, h;
                string error;
                byte[] grey = ScreenGrab.GreyStrip(bx, by, bw, bh, out w, out h, out error);
                if (grey != null)
                {
                    int fx, fy, sc;
                    if (Stencil.Find(grey, w, h, want, 0, 0, w - 1, h - 1, out fx, out fy, out sc))
                    {
                        foundX = bx + fx;
                        foundY = by + fy;
                        score = sc;
                        return true;
                    }
                }

                // Out of time, or he left: either way stop looking.
                if (Environment.TickCount >= deadline) return false;
                if (!StillTheGame()) return false;
                Thread.Sleep(InviteBack.LookEveryMs);
            }
        }

        // Inviting back by reading: the plate is found by its caption, the
        // inviter's character is read off it, and "/invite <name>" goes into
        // the ordinary chat queue - the one writer types it between the lines
        // of the cycle. No mouse, no social panel, no calibration. The click
        // sequence below stays only for a program whose eyes are shut.
        private readonly Dictionary<string, DateTime> invitedBack = new Dictionary<string, DateTime>();

        private bool PollInvitesByReading(DateTime now)
        {
            if (screenEyes == null || screenEyes.Blind.Length > 0) return false;
            if (!InviteBack.MayRun(inviteBackOn, RoundLive(), PartyIsFull(), StillTheGame(),
                                   true, now, lastInviteTry,
                                   InviteBack.InviteBackEverySeconds)) return true;
            lastInviteTry = now;

            string account;
            string name = InviteNotice.Find(screenEyes, ScreenGrab.ScreenWidth, ScreenGrab.ScreenHeight,
                out account, delegate(string line) { J(Journal.Screen, "invite notice: " + line); });
            if (name == null) return true;      // nobody is inviting us; the common case

            if (!InviteNotice.MayRepeat(invitedBack, name, now)) return true;
            invitedBack[name.ToLowerInvariant()] = now;

            lock (engineLock)
            {
                if (engine != null && engine.IsIgnored(name))
                {
                    J(Journal.Invite, "refused back: " + name + " is on the ignore list");
                    return true;
                }

                // The engine did not choose him, so it would take his arrival
                // for a stranger's and his later "+" for a fresh request. Told
                // here, under the same lock and before the line is queued, his
                // walking in counts as the arrival it is.
                if (engine != null) engine.InvitedBack(name);
            }

            PostChatLine("/invite " + name);
            invitesBack++;
            J(Journal.Invite, "sent back by /invite to " + name
                + (account.Length > 0 ? " (" + account + ")" : "") + " #" + invitesBack);
            SayInviteBack("позвал в ответ через /invite (#" + invitesBack + ")");
            return true;
        }

        private void InviteBackSequence(DateTime now)
        {
            int backX, backY;
            bool haveCursor = PoeMouse.Where(out backX, out backY);
            int scan = 0;
            string error = "";

            try
            {
                scan = InviteBack.ScanForKey(socialKey);
                if (scan == 0)
                {
                    SayInviteBack("не понял клавишу соц. панели: \"" + socialKey + "\"");
                    return;
                }

                int sw = ScreenGrab.ScreenWidth, sh = ScreenGrab.ScreenHeight;

                // Open the panel. If he already has it open this closes it,
                // which is why the next step OBSERVES the header rather than
                // assuming the panel is up: a closed panel simply misses and
                // the next pass, four seconds later, opens it again.
                try { PoeInput.Tap((ushort)scan); }
                catch (Exception ex)
                {
                    SayInviteBack("не нажалась клавиша соц. панели: " + ex.Message);
                    return;
                }

                // 1. the list header. Everything else is measured from it.
                int lx0 = InviteBack.Scale(InviteBack.ListBoxX0, InviteBack.RefW, sw);
                int ly0 = InviteBack.Scale(InviteBack.ListBoxY0, InviteBack.RefH, sh);
                int lx1 = InviteBack.Scale(InviteBack.ListBoxX1, InviteBack.RefW, sw);
                int ly1 = InviteBack.Scale(InviteBack.ListBoxY1, InviteBack.RefH, sh);

                Stencil listText = Stencil.FromText(Stencil.ListText);
                int headerX, headerY, headerScore;
                if (!WaitForText(listText, lx0, ly0,
                                 lx1 - lx0 + 1, ly1 - ly0 + 1, InviteBack.PanelWaitMs,
                                 out headerX, out headerY, out headerScore))
                {
                    GiveUp(scan, "не нашёл \"Invitation Received\" - панель не открылась?");
                    return;
                }

                // 2. the first invite row, a measured offset below the header.
                //    Only the FIRST row, ever: a second pending invite is the
                //    next pass's problem, and counting rows is how a party
                //    member gets right-clicked instead.
                int rowX, rowY;
                Stencil.RowBelowHeader(headerX, headerY, sh, InviteBack.RefH, out rowX, out rowY);

                if (!PoeMouse.ClickAt(rowX, rowY, true, out error))
                {
                    GiveUp(scan, "не вышло нажать по строке: " + error);
                    return;
                }

                // 3. INVITE TO PARTY, in the menu that just opened at the
                //    cursor. Hunted around the point we clicked, not at a
                //    fixed place: the menu follows the cursor.
                int mx0 = rowX - InviteBack.MenuLeftOfClick;
                int my0 = rowY - InviteBack.MenuAboveClick;
                if (mx0 < 0) mx0 = 0;
                if (my0 < 0) my0 = 0;
                int mw = InviteBack.MenuLeftOfClick + InviteBack.MenuRightOfClick;
                int mh = InviteBack.MenuAboveClick + InviteBack.MenuBelowClick;

                Stencil inviteText = Stencil.FromText(Stencil.InviteText);
                int inviteX, inviteY, inviteScore;
                if (!WaitForText(inviteText, mx0, my0, mw, mh,
                                 InviteBack.MenuWaitMs,
                                 out inviteX, out inviteY, out inviteScore))
                {
                    GiveUp(scan, "не нашёл \"INVITE TO PARTY\" в меню");
                    return;
                }

                // 4. THE gate, again, in the instant before the invite goes
                //    out. Everything above took time; the party may be full by
                //    now, and a sixth invite is a slot he paid for.
                if (!InviteBack.MayRun(inviteBackOn, RoundLive(), PartyIsFull(), StillTheGame(),
                                       true, now, DateTime.MinValue, 0))
                {
                    GiveUp(scan, "пати заполнилась, пока открывалось меню - не зову");
                    return;
                }

                if (!PoeMouse.ClickAt(inviteX, inviteY, false, out error))
                {
                    GiveUp(scan, "не вышло нажать \"INVITE TO PARTY\": " + error);
                    return;
                }

                invitesBack++;
                SayInviteBack("позвал в ответ (#" + invitesBack + ")");

                // 5. DECLINE, so the handled invite leaves the list and does
                //    not push every row below it down next time. Scoped to the
                //    row's own box: DECLINE is on screen twice while a notice
                //    is up, and a whole-frame search would refuse.
                int dx0 = headerX + InviteBack.DeclineRightOfHeader;
                int dy0 = headerY + InviteBack.DeclineBelowHeader;
                Stencil declineText = Stencil.FromText(Stencil.DeclineText);
                int declineX, declineY, declineScore;
                if (!WaitForText(declineText, dx0, dy0,
                                 InviteBack.DeclineSpanX, InviteBack.DeclineSpanY,
                                 InviteBack.RowWaitMs,
                                 out declineX, out declineY, out declineScore))
                {
                    GiveUp(scan, "позвал, но не нашёл \"DECLINE\" - приглашение осталось в списке");
                    return;
                }

                if (!PoeMouse.ClickAt(declineX, declineY, false, out error))
                {
                    GiveUp(scan, "позвал, но не вышло убрать приглашение: " + error);
                    return;
                }

                ClosePanel(scan);
            }
            catch (Exception ex)
            {
                // The watcher thread must survive anything that happens here.
                J(Journal.Error, "invite-back sequence failed: " + ex);
                SayInviteBack("сорвалось: " + ex.Message);
            }
            finally
            {
                // The cursor goes back on every way out of this method,
                // including a throw - except one: the moment the game stopped
                // being the window in front, the cursor is his again. He
                // alt-tabbed and has moved it himself since, so putting it
                // back where it was would be fighting him. That exception is
                // decided here, once, and this is the only place in the
                // program that moves the cursor without clicking.
                if (haveCursor && StillTheGame())
                    PoeMouse.MoveTo(backX, backY, out error);
            }
        }
        private GameEyes eyes;
        private ScreenEyes screenEyes;
        private DateTime lastPromoteTry = DateTime.MinValue;
        private volatile bool promoteBusy;
        private int handovers;

        // The reader is loaded exactly once, at start-up, and a failure is
        // visible rather than fatal: no model.bin means the program runs with
        // its eyes shut and says so, it does not fall over.
        private void LoadEyes()
        {
            try
            {
                eyes = GameEyes.Load(GameEyes.DefaultModelPath());
                screenEyes = new ScreenEyes(eyes, StillTheGame);
                if (eyes.Available)
                    J(Journal.Screen, "eyes loaded from " + GameEyes.DefaultModelPath());
                else
                {
                    J(Journal.Error, "eyes off: " + eyes.Why);
                    SayScreen("чтение экрана выключено: " + eyes.Why);
                }
            }
            catch (Exception ex)
            {
                eyes = null;
                screenEyes = null;
                J(Journal.Error, "eyes failed to load: " + ex);
                SayScreen("чтение экрана выключено: " + ex.Message);
            }
        }

        // The heartbeat, so eyes that quietly stopped seeing are visible as
        // such instead of looking like a party that never fills.
        private string EyesNote()
        {
            return eyes == null ? "глаза не созданы" : eyes.Heartbeat(DateTime.Now);
        }

        // Somebody other than him is on the panel. It does NOT mean the runner
        // is there - only reading the name can say that, and that is what Aim
        // does before anything is clicked.
        private bool PartyHasOthers()
        {
            return PanelReady() && screenSeen > 0;
        }

        private void SayPromote(string what)
        {
            LogGameSaid("promote", what);
        }

        // Every button that has to look at the screen goes through here: the
        // press itself put this window in front, so the work waits until he
        // has switched back to the game, and is abandoned if he does not.
        private void AfterSwitchToGame(string what, Action work)
        {
            if (StillTheGame()) { work(); return; }

            SayScreen(what + ": переключись в " + WindowTitleWanted()
                + " - жду " + (GameFocus.WaitMs / 1000) + " с");
            J(Journal.Calib, what + ": waiting for the game to come forward");

            var wait = new Thread(delegate()
            {
                bool came = GameFocus.WaitFor(StillTheGame, GameFocus.WaitMs, GameFocus.StepMs);
                try
                {
                    BeginInvoke(new Action(delegate()
                    {
                        if (came) work();
                        else
                        {
                            SayScreen(what + ": игра так и не вышла вперёд - ничего не делал");
                            J(Journal.Calib, what + ": the game never came forward");
                        }
                    }));
                }
                catch (Exception) { }
            });
            wait.IsBackground = true;
            wait.Start();
        }

        private void HandOver()
        {
            if (promoteBusy) { SayPromote("передача уже идёт"); return; }

            if (!promoteOn)
            {
                SayPromote("передача лидерства выключена - поставь галочку");
                return;
            }
            string who = runnerNick == null ? "" : runnerNick.Trim();
            if (who.Length == 0)
            {
                SayPromote("не указан аккаунт бегуна - впиши его в поле рядом");
                return;
            }
            string blind = screenEyes == null ? "глаза не загружены" : screenEyes.Blind;
            if (blind.Length > 0)
            {
                SayPromote("не могу читать экран: " + blind);
                return;
            }
            if (!PanelReady())
            {
                SayPromote("панель пати не откалибрована - нажми Calibrate");
                return;
            }
            if (!PartyHasOthers())
            {
                SayPromote("на панели никого нет, некому передавать");
                return;
            }

            promoteBusy = true;
            var t = new Thread(delegate() { HandOverWorker(who); });
            t.IsBackground = true;
            t.Start();
        }

        private void HandOverWorker(string who)
        {
            int backX = 0, backY = 0;
            bool haveCursor = PoeMouse.Where(out backX, out backY);
            string error = "";

            try
            {
                PanelShape p = PanelNow();
                int rows = screenSeen;
                if (rows > PanelRows) rows = PanelRows;

                // How many "has become a leader" notices are on screen BEFORE
                // anything is clicked. The handover is confirmed by this
                // number going up, so a stale notice from an earlier round
                // cannot pass for this one.
                int leadersBefore = Promote.LeaderNotices(screenEyes,
                    ScreenGrab.ScreenWidth, ScreenGrab.ScreenHeight, null);
                J(Journal.Screen, "handover: " + leadersBefore + " leader notice(s) on screen before the click");

                J(Journal.Party, "handover: looking for \"" + who + "\" among "
                    + rows + " row(s), panel row=" + p.Y0 + " pitch=" + p.Pitch);

                for (int row = 0; row < rows; row++)
                {
                    if (!StillTheGame())
                    {
                        SayPromote("игра перестала быть активным окном - остановился");
                        return;
                    }

                    // Only occupied rows are right-clicked. An empty slot is
                    // not part of the panel's picture, so a click there would
                    // land in the game world, where the right button is a
                    // skill.
                    int cx = (p.X0 + p.X1) / 2;
                    int cy = p.Y0 + row * p.Pitch + p.Pitch / 2;

                    if (!PoeMouse.ClickAt(cx, cy, true, out error))
                    {
                        SayPromote("не вышло открыть меню участника: " + error);
                        return;
                    }
                    J(Journal.Party, "handover: right-clicked row " + row + " at " + cx + "," + cy);

                    int sw = ScreenGrab.ScreenWidth, sh = ScreenGrab.ScreenHeight;
                    int atRow = row;
                    PromoteAim aim = Promote.Aim(screenEyes, cx, cy, sw, sh, promoteDy, who,
                        delegate(string line) { J(Journal.Screen, "handover row " + atRow + ": " + line); });

                    if (!aim.Found)
                    {
                        J(Journal.Party, "handover: row " + row + " refused - " + aim.Reason
                            + " (прочитано прямоугольников: " + aim.Looks + ")");
                        CloseMenu();
                        continue;
                    }

                    // The gate again, in the instant before the click: every
                    // reading above took time, and he may have alt-tabbed.
                    if (!Promote.MayRun(promoteOn, who.Length > 0,
                                        screenEyes.Blind.Length == 0, StillTheGame(),
                                        true, DateTime.Now, DateTime.MinValue, 0))
                    {
                        J(Journal.Party, "handover: gate closed while the menu was opening");
                        CloseMenu();
                        return;
                    }

                    if (!PoeMouse.ClickAt(aim.ClickX, aim.ClickY, false, out error))
                    {
                        SayPromote("нашёл кнопку, но не вышло нажать: " + error);
                        CloseMenu();
                        return;
                    }

                    handovers++;
                    lastPromoteTry = DateTime.Now;

                    // The offset from the right-click to the plate is now
                    // known: the next handover costs a couple of readings
                    // instead of up to a hundred.
                    if (promoteDy != aim.Dy)
                    {
                        promoteDy = aim.Dy;
                        J(Journal.Screen, "handover: menu offset learned, dy=" + aim.Dy);
                        try { BeginInvoke(new Action(SaveQuietly)); }
                        catch (Exception) { }
                    }

                    J(Journal.Party, "handover: clicked PROMOTE TO LEADER at "
                        + aim.ClickX + "," + aim.ClickY + " for \"" + aim.Who
                        + "\" (#" + handovers + ")");
                    // The notice arrives after a server round trip, so the
                    // stack is read again until the count has gone up or the
                    // time is out - the notice itself is the only thing there
                    // is to wait on.
                    bool told = false;
                    int until = Environment.TickCount + HandoverCheckMs;
                    while (!told && Environment.TickCount - until < 0)
                    {
                        int now = Promote.LeaderNotices(screenEyes, sw, sh,
                            delegate(string line) { J(Journal.Screen, "handover notice " + line); });
                        told = now > leadersBefore;
                    }
                    J(Journal.Party, told
                        ? "handover CONFIRMED by a new leader notice"
                        : "handover NOT confirmed: no new leader notice within "
                          + (HandoverCheckMs / 1000) + " s");
                    SayPromote(told
                        ? "передал лидерство (#" + handovers + ") - игра подтвердила"
                        : "нажал \"" + Promote.LeaderCaption + "\" (#" + handovers
                          + "), но подтверждения в оповещениях не увидел - проверь сам");
                    return;
                }

                SayPromote("ни у кого из " + rows + " в пати аккаунт не \"" + who + "\" - ничего не нажимал");
                J(Journal.Party, "handover: nobody on the panel is the runner, nothing clicked");
            }
            catch (Exception ex)
            {
                J(Journal.Error, "handover failed: " + ex);
                SayPromote("сорвалось: " + ex.Message);
            }
            finally
            {
                promoteBusy = false;
                if (haveCursor && StillTheGame())
                    PoeMouse.MoveTo(backX, backY, out error);
            }
        }

        // Escape, and only after a right-click that was meant to open a menu.
        // Whether it closes PoE's context menu rather than opening the game's
        // own menu has NOT been checked in a live game - it is written down
        // here so the first run can check it.
        private void CloseMenu()
        {
            try
            {
                PoeInput.Tap(PoeInput.SC_ESC);
                J(Journal.Party, "handover: Escape sent to close the menu");
            }
            catch (Exception ex) { J(Journal.Error, "handover: Escape failed: " + ex); }
        }

        // How long the notice stack is watched after the click. The check
        // itself is Promote.LeaderNotices, before and after.
        public const int HandoverCheckMs = 5000;

        // ---- learning the invite notification -----------------------------
        //
        // The notification sits in the top-right band, above the minimap, and
        // notices stack there - so where it lands depends on what else just
        // happened. Nothing can be baked for it. The button below is pressed
        // twice: once with no invite on screen, which remembers the band, and
        // once with an invite up, which diffs the two and keeps what appeared.
        //
        // The baseline is deliberately NOT saved to the profile: a background
        // from last week is a background of another zone, another time of day
        // and another notice stack. One press to take it costs him nothing.
        private const int NoticeBandW = 560;
        private const int NoticeBandH = 320;

        private byte[] noticeBaseline;
        private int noticeBaseW, noticeBaseH;
        private int invCalPresses;

        // The right-hand band, in screen pixels. Taken from the real screen
        // size rather than 1920 so another monitor samples its own corner.
        private bool NoticeBand(out int x, out int y, out int w, out int h)
        {
            int sw = ScreenGrab.ScreenWidth, sh = ScreenGrab.ScreenHeight;
            w = NoticeBandW;
            h = NoticeBandH;
            x = sw - w;
            y = 0;
            if (sw <= 0 || sh <= 0 || x < 0) { x = 0; y = 0; w = 0; h = 0; return false; }
            if (h > sh) h = sh;
            return true;
        }

        private void CalibrateInvites()
        {
            invCalPresses++;
            string tag = " #" + invCalPresses;

            int bx, by, bw, bh;
            if (!NoticeBand(out bx, out by, out bw, out bh))
            {
                SayScreen("не видно экрана" + tag);
                return;
            }

            int w, h;
            string error;
            byte[] grey = ScreenGrab.GreyStrip(bx, by, bw, bh, out w, out h, out error);
            if (grey == null)
            {
                string dead = "не вышло снять экран: " + error + tag;
                SayScreen(dead);
                LogGameSaid("invite-back", "calibrate" + tag + ": " + dead);
                return;
            }

            if (noticeBaseline == null || noticeBaseW != w || noticeBaseH != h)
            {
                noticeBaseline = grey;
                noticeBaseW = w;
                noticeBaseH = h;
                string said = "запомнил фон " + w + "x" + h
                    + ". Теперь пусть кто-нибудь позовёт тебя в пати - и нажми ещё раз"
                    + tag;
                SayScreen(said);
                LogGameSaid("invite-back", "calibrate" + tag + ": baseline taken");
                return;
            }

            Stencil got = InviteBack.Harvest(noticeBaseline, grey, w, h,
                InviteBack.NoticeChange, out error);
            if (got.W == 0)
            {
                // The baseline is kept: he can press again with the invite up
                // without re-taking the background.
                string refused = error + tag;
                SayScreen(refused);
                LogGameSaid("invite-back", "calibrate" + tag + " refused: " + error);
                return;
            }

            stencilNotice = Stencil.ToText(got);
            noticeBaseline = null;      // the next press starts a fresh pair
            SayScreen("приглашение запомнено: " + got.W + "x" + got.H + tag);
            LogGameSaid("invite-back", "calibrate" + tag + ": learnt "
                + got.W + "x" + got.H);
            SaveQuietly();
        }

        // The notice the program actually looks for: the one he harvested if
        // there is one, otherwise the one baked in at 1920x1080. The baked one
        // is what makes the feature work out of the box - he should not have
        // to press anything before it does its job on the owner's own monitor.
        private Stencil NoticeStencil()
        {
            if (!string.IsNullOrEmpty(stencilNotice))
            {
                Stencil mine = Stencil.FromText(stencilNotice);
                if (mine.W > 0) return mine;
            }
            return Stencil.FromText(Stencil.NoticeText);
        }

        private string ScreenStatus()
        {
            if (screenNote.Length > 0) return "Экран: " + screenNote;
            if (panel.Pitch <= 0) return "Экран: не откалибровано.";
            return "Экран: строка " + panel.Y0 + ", шаг " + panel.Pitch + ", готово.";
        }
    }
}
