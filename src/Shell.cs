// The window shell of the redesign: chrome row, rail, three pages, status bar, and the collapse to the rail.
// Contract: docs/REDESIGN.md sections 5-7. Reference pixels: tools/mock/Mock.cs Chrome(), Rail(), Collapsed().
//
// How the window is built: BuildUi makes the title bar and calls BuildShell, which builds everything else -
// the engine's status fields (never shown), the tabs, the collapse button (btnLock), the rail with btnStart /
// btnStop, the pages from the page table, and the status bar. Each page builder (Page.*.cs) creates the controls
// it owns and assigns their fields. The legacy builders and their parked pages are gone (phase D).
//
// The shell is also where the rail's model comes from: ReadRail() turns existing fields and the engine into a
// RailModel. RailView only paints it. Two triggers re-read it: RailChanged() at the tail of PackStatusCard (every
// status write and every decision-pane refresh) and one always-on 500 ms timer for what changes on its own.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace PoeChatMacro
{
    internal sealed partial class MainForm
    {
        // ---------------------------------------------------------------- the page table
        // ONE line per page. The overlay window appends its Widgets page here, nowhere else.
        private void RegisterPages()
        {
            AddPage("Session", BuildSessionPage);
            AddPage("Messages", BuildMessagesPage);
            AddPage("Settings", BuildSettingsPage);
            AddPage("Widgets", BuildWidgetsPage);
        }

        private sealed class ShellPage
        {
            public string Caption;
            public Action<Panel> Build;
            public Panel Panel;
        }

        private readonly List<ShellPage> shellPages = new List<ShellPage>();
        private bool shellBuilt;
        private ShadTabs shellTabs;
        private RailView rail;
        private StatusBarView statusBar;

        /// <summary>Raised at the end of a profile load, after the pages are rebuilt.
        /// Promised to the overlay window: its windows refresh from this instead of patching LoadProfile.</summary>
        internal event EventHandler SettingsLoaded;

        private void RaiseSettingsLoaded()
        {
            EventHandler h = SettingsLoaded;
            if (h != null) h(this, EventArgs.Empty);
        }

        private void AddPage(string caption, Action<Panel> build)
        {
            shellPages.Add(new ShellPage { Caption = caption, Build = build });
        }

        /// <summary>The settings BuildUi was called with. Page builders read initial values from here exactly as
        /// the legacy builders read them from their cfg parameter.</summary>
        private Settings shellCfg;

        // ---------------------------------------------------------------- chrome geometry (Mock.cs Chrome())
        private const int TitleToTabs = 24;          // the app name -> the first tab
        private const int TabGap = 22;               // between two tab captions
        private const int ChromeCell = 28;           // collapse / minimise / close: three 28 px cells
        private const int ChromeEdge = 8;            // right of the close cell
        private const int CollapsedNoteRight = Kit.ClientW - 110;   // Mock.cs: Fit(note, ..., W - x - 110)

        /// <summary>Stands in for the tabs while the window is collapsed: the last typed line, 8 pt mono Faint.</summary>
        private Label collapsedNote;
        private string collapsedNoteSource;

        // ---------------------------------------------------------------- rail state
        // RebindHotkeys' four results, stored (REDESIGN.md section 12). Optimistic until the first registration:
        // a form that never gets a handle registers nothing and has nothing to complain about.
        private bool hotkeyStartOk = true, hotkeyStopOk = true;
        private int hotkeyMacrosBound, hotkeyMacrosRefused;

        /// <summary>Macro hotkeys the last RebindHotkeys registered, and how many it found taken by another program.
        /// Stored with the Start/Stop results; the rail shows only those two, the Macros page may show these.</summary>
        private int MacroHotkeysBound { get { return hotkeyMacrosBound; } }
        private int MacroHotkeysRefused { get { return hotkeyMacrosRefused; } }

        private const int RailTickMs = 500;
        private System.Windows.Forms.Timer railTimer;

        private void BuildShell(Settings cfg)
        {
            shellCfg = cfg;
            titleBar.Height = Kit.ChromeH;
            // 1. What the engine writes and nobody sees. First: the Session page's first refresh writes into them.
            BuildStatusFields();

            // 2. The page table and the tabs that switch it. Placed after the app name and sized from the captions
            //    (Mock.cs Chrome()), never from a fixed strip width.
            shellPages.Clear();
            RegisterPages();
            var captions = new string[shellPages.Count];
            for (int i = 0; i < captions.Length; i++) captions[i] = shellPages[i].Caption;
            int tabsX = Kit.PadX + Kit.TextW(titleBar.Text, Theme.FontHead) + TitleToTabs;
            shellTabs = new ShadTabs(captions)
            {
                Location = new Point(tabsX, 0),
                Size = new Size(TabsWidth(captions), Kit.ChromeH)
            };
            Controls.Add(shellTabs);
            shellTabs.BringToFront();

            // 3. The rest of the chrome: the collapse button and the line that replaces the tabs while collapsed.
            BuildCollapse(tabsX);

            // 4. The rail, with the two transport buttons as its children.
            rail = new RailView { Location = new Point(0, Kit.ChromeH) };
            Controls.Add(rail);
            BuildRunButtons();

            // 5. The pages.
            for (int i = 0; i < shellPages.Count; i++)
            {
                ShellPage p = shellPages[i];
                p.Panel = new Panel
                {
                    Bounds = new Rectangle(0, Kit.PageTop, Kit.ClientW, Kit.PageH),
                    BackColor = Color.Transparent,
                    Visible = false
                };
                Controls.Add(p.Panel);
                p.Build(p.Panel);
            }

            // 6. The status bar, and the screen buttons' notes repeated on it.
            statusBar = new StatusBarView { Location = new Point(0, Kit.ClientH - Kit.StatusH) };
            Controls.Add(statusBar);
            MirrorScreenNotes();

            shellTabs.SelectedChanged += delegate { ShowShellPage(shellTabs.SelectedIndex); };
            int start = DebugStartTab();
            if (start > 0 && start < shellPages.Count) shellTabs.SelectedIndex = start;
            shellBuilt = true;
            // A rebuild (a profile load) keeps whatever the collapse button last said; the first build is expanded.
            ApplyCollapse();
            statusBar.Say(pendingStatus);
            // The routine line is not the only one the new bar owes him: a line pinned before the rebuild was
            // written to the bar this one replaces. RestorePin puts it back (see SayPinned).
            RestorePin();
            RailChanged();
        }

        // ---------------------------------------------------------------- the engine's status fields
        // UpdateStatus writes lblState and lblDetail; RefreshDecisionPane writes lblParty, lblFill, lblHealth and the
        // whole decision log into inpDecisions. The rail, the status bar and the feed read them back, and so do the
        // suites. None of them is on screen any more (the status card and the log pane went, docs/REDESIGN.md
        // section 8), so they are made here and never added to a container: no parent, no handle, nothing to paint.
        private void BuildStatusFields()
        {
            lblState = UnshownLine();
            lblParty = UnshownLine();
            lblFill = UnshownLine();
            lblDetail = UnshownLine();
            lblHealth = UnshownLine();
            // The decision log as text, columnar: mono, read-only, never wrapped (what the Basic page's pane was).
            inpDecisions = new ShadInput(true, true);
            inpDecisions.Inner.ReadOnly = true;
            inpDecisions.Inner.WordWrap = false;
        }

        private static Label UnshownLine()
        {
            return new Label { AutoSize = false, UseMnemonic = false, Font = Theme.FontMono };
        }

        private static int TabsWidth(string[] captions)
        {
            int w = 0;
            for (int i = 0; i < captions.Length; i++) w += Kit.TextW(captions[i], Theme.FontHead);
            return w + TabGap * Math.Max(0, captions.Length - 1);
        }

        private void ShowShellPage(int idx)
        {
            // Collapsed, no page is shown whatever the tab says: hidden controls cannot be mis-clicked.
            for (int i = 0; i < shellPages.Count; i++)
                if (shellPages[i].Panel != null) shellPages[i].Panel.Visible = !uiLocked && i == idx;
        }

        // Dev aid for the screenshot harness: POE_REDESIGN_TAB=<n> opens the window on page n. Harmless when unset.
        private static int DebugStartTab()
        {
            int n;
            string v = Environment.GetEnvironmentVariable("POE_REDESIGN_TAB");
            return int.TryParse(v, out n) ? n : 0;
        }

        // Dev aid for the screenshot harness: POE_REDESIGN_COLLAPSED=1 opens the window collapsed to the rail.
        // Harmless when unset; the program itself always opens expanded (the collapse is not persisted).
        private static bool DebugStartCollapsed()
        {
            return Environment.GetEnvironmentVariable("POE_REDESIGN_COLLAPSED") == "1";
        }

        // Called by LayoutPages once the shell exists. The window is a fixed size: nothing to stretch.
        private void LayoutShell()
        {
            if (titleBar != null) titleBar.Height = Kit.ChromeH;
        }

        // ---------------------------------------------------------------- chrome: collapse (section 7)

        private void BuildCollapse(int noteX)
        {
            // The collapse button is the old Lock (btnLock): the free cell left of minimise, a chevron and no caption.
            btnLock = new ShadButton
            {
                Variant = ShadVariant.Ghost,
                Glyph = ButtonGlyph.ChevronUp,
                Text = "",
                Bounds = new Rectangle(Kit.ClientW - ChromeEdge - 3 * ChromeCell, (Kit.ChromeH - ChromeCell) / 2,
                                       ChromeCell, ChromeCell)
            };
            btnLock.Click += delegate
            {
                uiLocked = !uiLocked;
                ApplyCollapse();
            };
            Controls.Add(btnLock);
            btnLock.BringToFront();

            collapsedNote = new Label
            {
                AutoSize = false,
                UseMnemonic = false,
                AutoEllipsis = false,
                BackColor = Color.Transparent,
                ForeColor = Theme.P.Faint,
                Font = Theme.FontStamp,
                TextAlign = ContentAlignment.MiddleLeft,
                Bounds = new Rectangle(noteX, 0, Math.Max(0, CollapsedNoteRight - noteX), Kit.ChromeH),
                Visible = false
            };
            collapsedNoteSource = null;
            // The whole chrome row drags the window; the note sits where the tabs were, so it hands the drag on.
            collapsedNote.MouseDown += delegate(object sender, MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Left && IsHandleCreated) NativeDrag.Begin(Handle);
            };
            // A child of the title bar, not of the form: a transparent label paints its PARENT under itself, and the
            // row it sits in is the title bar's (a child of the form would blank whatever the bar draws there).
            titleBar.Controls.Add(collapsedNote);
            collapsedNote.BringToFront();
        }

        // The old Lock disabled everything but Start and Stop, which left no Start/Stop on screen when locked on a
        // non-Basic tab, and re-enabled Start during a run so that its click reset the round. Collapsing HIDES the
        // pages instead: nothing is disabled, so nothing has to be re-enabled. Start/Stop stay in the rail.
        private void ApplyCollapse()
        {
            if (shellTabs == null || btnLock == null) return;
            bool collapsed = uiLocked;
            wantedClient = new Size(Kit.ClientW, collapsed ? Kit.CollapsedH : Kit.ClientH);

            if (collapsed)
            {
                // Hide first, then shrink: nothing is laid out into a window that is about to lose it.
                shellTabs.Visible = false;
                ShowShellPage(shellTabs.SelectedIndex);
                if (statusBar != null) statusBar.Visible = false;
                ApplyWindowSize();
            }
            else
            {
                ApplyWindowSize();
                shellTabs.Visible = true;
                ShowShellPage(shellTabs.SelectedIndex);
                if (statusBar != null) statusBar.Visible = true;
            }
            ButtonGlyph glyph = collapsed ? ButtonGlyph.ChevronDown : ButtonGlyph.ChevronUp;
            if (btnLock.Glyph != glyph) { btnLock.Glyph = glyph; btnLock.Invalidate(); }
            UpdateCollapsedNote();
        }

        // The window is one fixed size per state and cannot be dragged to another (REDESIGN.md section 5): the
        // minimum and the maximum are the same OUTER size, the frame measured off this very window. Before the
        // handle exists the frame is unknown, so only the client size is recorded; OnHandleCreated comes back here.
        private void ApplyWindowSize()
        {
            if (!IsHandleCreated)
            {
                ClientSize = wantedClient;
                return;
            }
            Size frame = new Size(Width - ClientSize.Width, Height - ClientSize.Height);
            Size outer = new Size(wantedClient.Width + frame.Width, wantedClient.Height + frame.Height);
            // Cleared first: a minimum above the new size (collapsing) or a maximum below it (expanding) would
            // clamp the very change being made. The top-left corner stays where it is.
            MinimumSize = Size.Empty;
            MaximumSize = Size.Empty;
            if (ClientSize != wantedClient) ClientSize = wantedClient;
            MinimumSize = outer;
            MaximumSize = outer;
        }

        // The writer's own snapshot (WriterNow, design v5 5.2): the last line the sender really typed, not
        // whatever news happened to reach the status line last. The status line is the fallback while a run
        // has typed nothing yet - a round that is still waiting for the game window has something to say.
        private string LastTypedLine()
        {
            if (!running) return "";                       // a stopped collapsed row carries no note
            string typedLine = WriterNow().LastTyped;
            return !string.IsNullOrEmpty(typedLine) ? typedLine : (pendingStatus ?? "");
        }

        private void UpdateCollapsedNote()
        {
            if (collapsedNote == null) return;
            string line = LastTypedLine().Replace("\r", " ").Replace("\n", " ");
            if (line != collapsedNoteSource)
            {
                collapsedNoteSource = line;
                collapsedNote.Text = FitLine(line, collapsedNote.Font, collapsedNote.Width - Kit.Gap8);
            }
            // Shown only collapsed, and only with something to say (Mock.cs: the idle collapsed row has no note).
            bool show = uiLocked && collapsedNote.Text.Length > 0;
            if (collapsedNote.Visible != show) collapsedNote.Visible = show;
        }

        // Ellipsised the way Mock.cs Fit() does it: whole characters, then "...".
        private static string FitLine(string s, Font f, int max)
        {
            if (string.IsNullOrEmpty(s) || max <= 0) return "";
            if (Kit.TextW(s, f) <= max) return s;
            const string tail = "...";
            int n = s.Length;
            while (n > 1 && Kit.TextW(s.Substring(0, n).TrimEnd() + tail, f) > max) n--;
            return s.Substring(0, n).TrimEnd() + tail;
        }

        // ---------------------------------------------------------------- the rail: Start and Stop

        private void BuildRunButtons()
        {
            btnStart = new ShadButton
            {
                Variant = ShadVariant.Secondary,
                Glyph = ButtonGlyph.Play,
                Text = "Start",
                Font = Theme.FontBodySemi,
                Radius = Kit.Radius,
                Bounds = RailView.StartRect
            };
            // The legacy BuildBasic handler, plus one guard. The lever is never disabled - a disabled lever cannot
            // look lit - so while the loop runs its click must do nothing rather than start the round over (the
            // shipped Lock defect, REDESIGN.md section 13.1, was exactly that click). F8 is unchanged: WndProc.
            btnStart.Click += delegate
            {
                if (running) return;
                if (chkManual.Checked) ManualCycle(); else StartMacro();
            };
            rail.Controls.Add(btnStart);

            btnStop = new ShadButton
            {
                Variant = ShadVariant.Outline,
                Glyph = ButtonGlyph.Stop,
                Text = "Stop",
                Font = Theme.FontBodySemi,
                Radius = Kit.Radius,
                Bounds = RailView.StopRect,
                Enabled = false
            };
            btnStop.Click += delegate { StopAll(); };
            rail.Controls.Add(btnStop);

            SyncRunButtons();
        }

        // The ONE place Start and Stop take their state from `running` (REDESIGN.md section 7). Start: the lever,
        // lit (Primary) while running, always enabled. Stop: alive only while something runs. RunMacro, LaunchWorker
        // and StopMacro still write Enabled the old way, but each of them ends in UpdateStatus -> PackStatusCard ->
        // RailChanged, which lands here and settles the pair before anything is painted; the rail timer backs it up.
        private void SyncRunButtons()
        {
            if (btnStart == null || btnStop == null) return;
            bool on = running;

            ShadVariant look = on ? ShadVariant.Primary : ShadVariant.Secondary;
            // Dark text on Live gets fatter under ClearType: the lit caption drops one weight (REDESIGN.md 4.3).
            Font face = on ? Theme.FontBodyMedium : Theme.FontBodySemi;
            string startKey = KeyLabel(StartKey());
            bool dirty = false;
            if (btnStart.Variant != look) { btnStart.Variant = look; dirty = true; }
            if (btnStart.Hint != startKey) { btnStart.Hint = startKey; dirty = true; }
            if (!btnStart.Enabled) btnStart.Enabled = true;
            if (!ReferenceEquals(btnStart.Font, face)) btnStart.Font = face;
            if (dirty) btnStart.Invalidate();

            string stopKey = KeyLabel(StopKey());
            if (btnStop.Hint != stopKey) { btnStop.Hint = stopKey; btnStop.Invalidate(); }
            // Stop takes a predicate of its own (design v5, 7.7): there is more to stop than a running cycle
            // now - a sender holding with lines it may still type, and a handover, the countdown to the next
            // round INCLUDED. Keyed on HandoverRunning() and not on HandoverActive(), or the button would go
            // grey the moment Ended(Done) fired, while the countdown he is meant to be able to stop ticks on.
            // Start's own look is left on `running` alone, and this method gains no new call site: the
            // collapse path never calls it, which is what keeps CollapseNeverEnablesStart green.
            bool stoppable = on || WriterNow().Stoppable || HandoverRunning();
            if (btnStop.Enabled != stoppable) btnStop.Enabled = stoppable;
        }

        // The keys RebindHotkeys registers, with its own defaults.
        private Keys StartKey() { return hkStart != null ? hkStart.Key : Keys.F8; }
        private Keys StopKey() { return hkStop != null ? hkStop.Key : Keys.F9; }

        private static string KeyLabel(Keys k)
        {
            return k == Keys.None ? "" : HotkeyBox.KeyName(k);
        }

        // ---------------------------------------------------------------- the rail: its model (section 6)

        private void CreateRailTimer()
        {
            // Always on while the window has a handle: the questions count, the screen reading going stale and the
            // round clock all change with nobody calling UpdateStatus. clockTimer only runs during a Start cycle.
            // Tied to the handle, so a form the test suites build and never show runs no timer at all.
            railTimer = new System.Windows.Forms.Timer();
            railTimer.Interval = RailTickMs;
            // The overlay's strip AND the player list's clock ride this one: clockTimer only runs
            // during a Start cycle, and a trade clock has to count while the round is stopped - the
            // collection happens after the carry, not during the recruiting.
            railTimer.Tick += delegate { RailChanged(); if (overlay != null) overlay.Refresh(); };
            HandleCreated += delegate { railTimer.Start(); };
            HandleDestroyed += delegate { railTimer.Stop(); };
            Disposed += delegate { railTimer.Dispose(); };
            if (IsHandleCreated) railTimer.Start();
        }

        // The common tail: PackStatusCard calls this after every status write and decision-pane refresh, and the rail
        // timer every 500 ms. The rail repaints only when the model differs (RailView.Model ignores an equal one).
        private void RailChanged()
        {
            if (!shellBuilt) return;
            SyncRunButtons();
            if (rail != null) rail.Model = ReadRail();
            if (statusBar != null && lblHealth != null) statusBar.Health = lblHealth.Text;
            UpdateCollapsedNote();
        }

        // 0..1 between the line that has just gone and the one that is due, or < 0 when there is no wait to
        // show: no job desired, no line typed yet, or a deadline already past (the sender is at the gate).
        private static double WaitSoFar(WriterView writer, DateTime now)
        {
            if (writer == null || writer.NextSendNotBefore == DateTime.MinValue) return -1.0;
            if (writer.LastTypedAt == DateTime.MinValue) return -1.0;
            double whole = (writer.NextSendNotBefore - writer.LastTypedAt).TotalMilliseconds;
            if (whole <= 0.0) return -1.0;
            double gone = (now - writer.LastTypedAt).TotalMilliseconds;
            if (gone <= 0.0) return 0.0;
            return gone >= whole ? 1.0 : gone / whole;
        }

        private RailModel ReadRail()
        {
            RailModel m = new RailModel();
            // One reading of the sender, taken once: a snapshot with no side effects (5.11), so the three
            // things the rail asks it can never disagree with each other.
            WriterView writer = WriterNow();
            // One reading of the handover, for the same reason: the word and the mm:ss beside it must come
            // from one view, or the rail can say "следующий набор" with no number under it.
            HandoverView handoverView = HandoverNow();
            m.StartKey = KeyLabel(StartKey());
            m.StopKey = KeyLabel(StopKey());
            m.ChStart = numTradeStart != null ? numTradeStart.Value : 1;
            m.ChMax = numMaxTrade != null ? numMaxTrade.Value : m.ChStart;
            // Nothing stops Start above Max; the sender then goes to the Start channel every round, so that is the
            // whole range. A pointer outside the range is snapped the way InitRun snaps it before the next send.
            if (m.ChMax < m.ChStart) m.ChMax = m.ChStart;
            m.ChNow = tradeNum < m.ChStart || tradeNum > m.ChMax ? m.ChStart : tradeNum;
            // How far along the wait between two lines is, 0..1 (Bands.cs paints the fill): the sender
            // publishes the deadline, the last line it typed says where the wait began. Unknown is < 0,
            // which is what a sender with no job desired reads as.
            m.NextSend = WaitSoFar(writer, DateTime.UtcNow);
            // Side-effect free: a copy of every open question taken under the Questions lock (as HasPhoneLeftovers).
            m.Questions = questions.Expired(DateTime.MaxValue).Length;

            // The engine, read under its lock exactly as RefreshDecisionPane reads it. No engine (auto-invite never
            // switched on) = no party and no clock: both are simply absent.
            double elapsed = -1.0;
            bool clockFull = false, clockOn = false, full = false;
            int seenNow = -1, slots = 0;
            lock (engineLock)
            {
                if (engine != null)
                {
                    DateTime now = DateTime.UtcNow;
                    elapsed = engine.Elapsed(now);
                    clockFull = engine.FillSeconds >= 0;
                    clockOn = engine.ClockRunning;
                    seenNow = engine.ScreenFresh(now) ? engine.Seen : -1;
                    slots = engine.Config.Slots;
                    full = engine.PartyFull;
                }
            }
            // The same test lblParty's "ПАТИ ПОЛНАЯ" uses.
            bool partyFull = slots > 0 && (full || (seenNow >= 0 && seenNow >= slots));
            m.Slots = slots;
            m.PartyFull = partyFull;
            // Only the screen says how many are in the party. Arrived is not a party size (RefreshDecisionPane's own
            // warning: under the word "party" it read 3/5 with nobody there), so without a fresh reading the block is
            // hidden - unless the engine declared the party full, which says N = M by itself.
            if (slots <= 0) m.InParty = -1;
            else if (seenNow >= 0) m.InParty = seenNow;
            else m.InParty = partyFull ? slots : -1;

            // The engine's own words for the clock, the same RefreshDecisionPane writes into lblFill.
            string clock = RuClock(DecisionLog.Clock(elapsed, clockFull, clockOn));
            int cut = clock.LastIndexOf(' ');
            if (cut > 0)
            {
                m.ClockWord = clock.Substring(0, cut);
                m.ClockDigits = clock.Substring(cut + 1);
            }

            // The sender says so itself now: its last attempt met no game in front, and WriterNow carries
            // the reason as well (the title test, or a window that is not the game's own).
            bool waitingForGame = writer.WaitingForGame;
            string fault = HotkeyFault();
            // The other fault: the LAST line the sender tried to send threw - a failure older than the last
            // line that really went out is answered and says nothing. Only while nothing runs, and never
            // over a hotkey fault, which is about keys the owner cannot use at all.
            if (fault.Length == 0 && !running && writer.LastFailedAt > writer.LastTypedAt)
                fault = "Строка не ушла";
            if (running)
            {
                m.Run = waitingForGame ? RailRun.WaitingForGame : RailRun.Running;
                m.Word = waitingForGame ? "Ждёт окно игры" : "Работает";
            }
            else if (fault.Length > 0)
            {
                m.Run = RailRun.Fault;
                m.FaultText = fault;
                m.Word = fault;
            }
            // The handover (design v5, 7.7). It goes above "Пати полная" because during a commit the party
            // IS full and `running` is false - the handover took the run away itself - so the full-party word
            // would hide the thing that is actually happening.
            else if (HandoverActive())
            {
                m.Run = RailRun.Handover;
                m.Word = "Передаёт пати";
            }
            else if (handoverView.Step == HandoverStep.NextRoundWaiting && handoverView.NextRoundIn >= 0)
            {
                m.Run = RailRun.NextRound;
                m.Word = "Следующий набор";
                m.ClockWord = "через";
                m.ClockDigits = RailClock(handoverView.NextRoundIn);
            }
            // The spam is stopped and the sender still has lines it may type: an answer or an /invite behind
            // the owner's own box. "Отвечает", and not a live pixel - nothing is going round.
            else if (writer.Stoppable)
            {
                m.Run = RailRun.Answering;
                m.Word = "Отвечает";
            }
            else if (partyFull)
            {
                m.Run = RailRun.PartyFull;
                m.Word = "Пати полная";
            }
            else if (chkManual != null && chkManual.Checked)
            {
                m.Run = RailRun.Manual;
                m.Word = "По кнопке";
            }
            else
            {
                m.Run = RailRun.Idle;
                m.Word = "Ожидание";
            }
            return m;
        }

        // m:ss, for the countdown to the next round. Whole seconds in, so what the rail paints and what the
        // overlay's strip says are the same number (HandoverView.NextRoundIn).
        private static string RailClock(int seconds)
        {
            if (seconds < 0) seconds = 0;
            int m = seconds / 60, s = seconds % 60;
            return m.ToString(System.Globalization.CultureInfo.InvariantCulture) + ":"
                + s.ToString("00", System.Globalization.CultureInfo.InvariantCulture);
        }

        // A Start or Stop key that RebindHotkeys could not register, in RebindHotkeys' own words - the one
        // sentence builder both use (Program.cs HotkeyTaken), so the rail and the status bar never disagree.
        // Only a key the owner really CHOSE can be held by another program: one he cleared is not a fault and
        // is not named here (Program.cs RebindHotkeys, E2E settings S7).
        private string HotkeyFault()
        {
            Keys ks = StartKey(), kp = StopKey();
            return HotkeyTaken(ks, ks != Keys.None && !hotkeyStartOk, kp, kp != Keys.None && !hotkeyStopOk);
        }

        // ---------------------------------------------------------------- status bar (section 5.2)

        // The pinned line, kept where it outlives the bar it was written to. BuildUi throws the whole window away
        // (Controls.Clear) and BuildShell makes a NEW StatusBarView whose pinned text is empty - so a pin written
        // before that rebuild reached a bar nobody would ever see again. The one that matters is the auto-invite
        // sentence: AdoptInviteSettings pins it at the TOP of BuildUi, where a profile load begins, and the owner
        // then read only 'Profile "X" loaded.' - exactly the silence the pin exists to prevent (E2E settings S4,
        // profile-notice-lost-on-rebuild). Every pin goes through SayPinned and comes back with RestorePin.
        private string pinnedLine = "";
        private DateTime pinnedUntil = DateTime.MinValue;

        /// <summary>Pins a line in the status bar and remembers it, so the next rebuild can put it back.</summary>
        private void SayPinned(string text, int pinMs)
        {
            pinnedLine = text ?? "";
            pinnedUntil = DateTime.Now.AddMilliseconds(pinMs);
            if (statusBar != null && !statusBar.IsDisposed) statusBar.SayPinned(pinnedLine, pinMs);
        }

        /// <summary>Puts the remembered pin on the bar BuildShell has just made, for the time it has left.
        /// A pin whose time is up is dropped instead: the rebuild must not bring back yesterday's line.</summary>
        private void RestorePin()
        {
            if (statusBar == null || pinnedLine.Length == 0) return;
            int left = (int)(pinnedUntil - DateTime.Now).TotalMilliseconds;
            if (left <= 0) { pinnedLine = ""; return; }
            statusBar.SayPinned(pinnedLine, left);
        }

        // The screen buttons report into lblScreen, which lives on Settings, and SayScreen pins each note to the
        // status bar itself, so a calibration or a hand-over can be followed from Session too. A note written into
        // the label by any other hand is repeated here - routine, not pinned: one note, one pin, in one place.
        private void MirrorScreenNotes()
        {
            Label screen = lblScreen;
            if (screen == null) return;
            screen.TextChanged += delegate
            {
                if (screen != lblScreen || statusBar == null || statusBar.IsDisposed) return;
                statusBar.Say(screen.Text);
            };
        }
    }
}
