# Automatic party handover, and one sender that can hold

Date: 2026-12-22. Branch `feat/remote-pc-s1`. Status: design, not built.

Evidence this rests on (all read-only investigations of HEAD 4e28b8d..c4bf699, kept outside git):
the writer-path map, the engine round map and its adversarial check, the PoE2 command research, and the
owner's live journal of 1.14.0 from a second machine. Where a number below came from one of them it
says so; where nothing has been measured it says "unverified".

## 1. Intent

The owner recruits buyers into a party and sells the run to a runner. Today he does the last part by
hand: invite the runner, make him leader, tell the party who to pay, leave. The program has to do it:

1. the party of buyers is full;
2. type `/invite <runner>`;
3. the runner is in the party;
4. make the runner the leader (the read-before-click path that exists: `Promote.Aim`);
5. say so in party chat;
6. leave the party;
7. optionally open the next round.

Every typed line in steps 2, 5 and 6 happens while the spam cycle is STOPPED, and today only the spam
cycle's worker drains the chat inbox. So the first thing to build is a way to type while the cycle is
stopped that is not a second writer.

Decisions the owner has made (his words, 2026-12-22):
- "делай автоматику, свою печать сейчас" - build it here, do not wait for the overlay session;
- after Stop the bot may keep inviting and answering, **as a checkbox, off by default**;
- "Refill when somebody leaves" must act **only during an F8 run**;
- the advert may carry the party count: `{party}`;
- the party counter itself is not to be rebuilt (he reduced the chat's size and considers it fixed).

## 2. Goals, non-goals, anti-goals

Goals
- One thread types into the game, in every state. No second concurrent writer, by construction.
- Lines an owner or an automatic handover asked for are typed while the cycle is stopped.
- The handover runs unattended, stops at the first thing it cannot confirm, and says why.
- Nothing changes for a user who ticks none of the new boxes.

Non-goals
- Rebuilding `PartyPanel.Count` / calibration. The handover takes its own reading instead (section 6).
- Inviting the runner by account. `/invite` is documented for a character name only (command table of
  PoE2 1.0.0.5.3: "/invite invites someone to your party by name"; input hint "Enter a character
  name..."). Whether `Name#1234` works is unverified and not relied on.
- Recovering from a wrong promotion. It is detected and reported; the owner sorts it out.

Anti-goals - a failure even if everything else works
- A click made from position. A KICK. Two things typing at once.
- A handover started on a false "party full". Measured live on 1.14.0: a calibration that locked onto
  the chat text produced "Party full - 5 on screen" five times in one minute.
- `/leave` typed in the wrong round because it sat in the queue (a queued line lives 90 s and
  `StartMacro` keeps the queue).
- Typing into a window that is not the game, including when "Only send while this window is active" is
  unticked (`GameFocused` returns true for any window then).
- A handover that keeps going after the owner pressed Stop, F9 or the panic key.
- A Stop after which queued lines are still typed (measured: three lines begun after `StopMacro`
  returned, 1.63 s).

## 3. Constraints

- C# 5, .NET Framework 4.x, no libraries. `src/GameText.cs` is vendored and never edited.
- Source-shape tests pin bodies by text: `ApplyInviteAction` (its `ResumeCycle` branch must say
  `PostResume` and not `ResumeMacro`), `PostResume`, `StartMacro` (`NewRound(` and `screenSeen = -1`
  before `DrainEngine(`), `PollPanel` (`count == screenSeen`), `WatcherLoop` (`PollInvites(`,
  `PollPanel(`). The suite's `Call` matches a method by NAME AND ARGUMENT COUNT only: no new overload of
  `PostChatLine` with 1 or 2 parameters, none of `StopMacro` with 0 or 1.
- Three tests call `DrainInbox` with `workerRunning` false and expect it to type.
- Two other sessions build on this: the overlay (`feat/poe-overlay`) needs `PostDirect`, `HoldTyping` /
  `ReleaseTyping`, `typedHook`; the redesign (`feat/poe-redesign`) reads a snapshot of the writer and
  rewrites the bodies of `Build*`. Every new control and Settings field is named in the commit subject.
- The watcher thread must never be made to throw: an exception there ends the watcher for the session.
- `engineLock` is a leaf lock and stays one. Never hold a lock across `Invoke`.

## 4. Approaches

A. **A second thread that types while the cycle is stopped.** It would have to be STA, hold a gate for
   a whole line, share the clipboard borrow with the cycle, and be excluded whenever any `worker` is
   alive. `workerRunning` cannot serve as that exclusion: measured, it is false while the old worker is
   still typing and true after it has ended. Rejected: every one of those obligations is new code that
   can be wrong, and "one writer" becomes a proof about locks.

B. **Keep the one sender alive and stop it spamming** (the writer map's recommendation). The engine's
   stop stays pending; while it is pending the sender types no step and only serves the inbox.
   Thread, clipboard borrow, Stop and focus gate stay as they are. It covers the handover but not the
   owner's two other decisions: typing after an F9 stop, and direct lines when no cycle ever ran.

C. **B, generalised: one sender, two modes.** The same `worker` thread either CYCLES (steps and the
   inbox, as today) or HOLDS (the inbox only). It is launched on demand in hold mode when an eligible
   line is posted and no sender is alive, and it ends when there is no reason to keep it. Chosen: it
   keeps B's guarantee - one thread - and gives each of the owner's decisions a place.

## 5. The sender

### 5.1 Modes and flags

| flag | meaning after this change |
|---|---|
| `workerRunning` | the sender thread should stay alive (loop flag). Nothing else. |
| `running` | the spam cycle is on (what the Start/Stop buttons and F8 show). |
| `spamOff` (new, volatile) | the live sender types no step of the cycle - it holds. |
| `senderAlive` (new, under `senderLock`) | a sender thread exists and has not passed its exit check. |

`KeepSender()` - a reason to hold instead of ending: a handover is active, or a direct line is queued,
or (`typeWhenStopped` and the auto-invite watcher is on).

Start, resume, wake and the thread's own exit all decide under `senderLock`, which closes the two
measured holes: a Start that is swallowed because the old thread is still finishing, and a late queued
`StopMacro` that kills a round that has just started.

- `StartMacro` / `ResumeMacro`: `spamOff = false`, `workerRunning = true`; launch a thread only if
  `!senderAlive`. A holding sender simply starts cycling on its next pass.
- `StopMacro(reason)`: `running = false`, clear `stopPending` and `stopReason` (a stop that has happened
  is not pending). Then `KeepSender() ? spamOff = true : workerRunning = false`.
- `WakeSender()` (posted to the UI thread when an eligible line is queued and `!senderAlive`):
  `spamOff = true`, launch.
- The thread's exit: under `senderLock`, if `workerRunning` was set again meanwhile, go round again;
  otherwise `senderAlive = false`. It posts a stop only when IT decided to end (panic key, no steps),
  never when the flag was cleared for it - that removes the doubled `StopMacro` (journal: 6 of 6).
- Panic key: ends the cycle, aborts a handover and sets `typingSuspended` until the next Start.

### 5.2 Lines

`InboxLine` gains `Source` (`Engine` | `Direct`) and an optional `Ticket` (queued, typed, dropped as
stale, withdrawn). The queue becomes a list, because a hold must be able to take a direct line that
sits behind engine lines it may not type.

- `PostChatLine(line)` / `(line, when)`: unchanged signatures, source `Engine`.
- `LineTicket PostDirect(string line)`: source `Direct`; wakes a sender.
- `DrainInbox(c)`: unchanged meaning - everything, FIFO (cycle mode, and what the tests call).
- `ServeHeld(c)`: ONE eligible line per call. Eligible in a hold: `Direct` always; `Engine` only when
  `typeWhenStopped`. The loop around it re-checks the flag, the panic key and the typing hold between
  lines, so a Stop lets at most the line in flight finish.
- Stale lines (90 s) are pruned wherever they sit, and their tickets say so.
- `WithdrawDirect()`: when a handover aborts, and at the top of `StartMacro` before `DrainEngine(`.

### 5.3 One gate for synthetic input

`inputGate` is taken around a whole chat line in `Emit`, around each right-click ... click-or-Escape
block of the handover, and around the old click-based invite-back. `MacroWorker` is routed through
`Emit`, which also puts it under the `sendSink` seam. The gate is never taken on the UI thread except
by `HoldTyping`, and `Snapshot()` (a blocking `Invoke`) is never called while holding it.

`HoldTyping(reason)` / `ReleaseTyping()`: a counter. `HoldTyping` raises it, then takes and releases
`inputGate`, so it returns only when no line is in flight. While the counter is above zero no sender
starts a line - cycle, hold and macro alike, also with the focus box unticked. Lines age as usual.

`typedHook` (`Action<string>`, null-safe, in try/catch, on the typing thread): called after every line
that really went out, and on the `sendSink` path.

### 5.4 Focus and clipboard

A hold types only when `GameFocused(c)` AND `StillTheGame()` are true - the second ignores the focus
box.

Cycle mode keeps today's borrow: once at launch, given back at the stop. Two changes: the sender gives
the clipboard back itself, on its way out, after its last line (today the UI thread does it while a
line may be in flight); and it gives back only if the clipboard still holds our last pasted line -
otherwise the owner copied something and it is his. In a hold the borrow is per burst: taken before
the first line, given back when nothing has been typed for 1.5 s.

### 5.5 What other code reads

`WriterNow()` returns a snapshot with no side effects: waiting for the game window; mode (none, cycle,
manual cycle, macro, hold); "next send not before"; lines queued (its own count - `InboxCount()` prunes
and writes to the status line); the last typed line and when; whether typing is held and why.

`TgTypingBlocked` stops refusing on `!workerRunning`: a phone button is the owner's own action and goes
out as a direct line. The update guard reads `running || handoverActive`, not `workerRunning`.

## 6. Who is on the panel: rows by names

The handover does not trust the panel count. It reads the panel itself.

A party member's row carries a name that starts at one fixed column right of the portrait; chat lines
and HUD labels start further left (seen on the 13 strips of the live run). `PartyRows.Find` takes the
ink lines that start at the name column in the upper part of the screen, merges a name with the line
under it into one row, and reads each name with the general profile. No calibration is involved.
Constants come from the measurement of the owner's frames; they are checked against every saved strip
before anything relies on them.

It gives the handover three things: how many members there are (twice, a second apart, before
anything is typed), which row is the runner's, and where to right-click - on the name that was just
read, so the thing clicked is the thing read.

## 7. The handover

A controller on its own background thread. It types only through `PostDirect`, clicks only under
`inputGate`, checks a cancel flag between steps and inside every wait, and waits on conditions with
time limits - never on a delay.

| step | does | confirms by | gives up after |
|---|---|---|---|
| arm | `PartyFilled` posts to the UI thread; gates: switch on, runner's character set, eyes open, `roundOpen`, once per round, Slots <= 4 | - | - |
| game in front | waits | `StillTheGame()` | 120 s |
| really full | reads rows twice | buyers (rows that are not the runner) >= Slots both times | at once |
| invite | `/invite <runner>` unless he is already a row | the line's ticket says typed | 20 s |
| runner in | reads rows and the notice stack | a row named as the runner, or "<runner> has joined your party." | 120 s |
| promote | right-click the runner's name, `Promote.Aim`, click | PROMOTE TO LEADER read twice; the account line if an account is configured | one retry |
| leader | reads the notice stack | one more "has become a leader of your party" than before the click | 8 s |
| announce | the owner's text, as given (he writes the `%` himself) | ticket typed | 20 s |
| leave | `/leave` | "You have left the party." or no rows, twice | 10 s |
| next round | `StartMacro` if he asked for it and has not pressed Stop | - | - |

While it is active: the engine is not allowed to refill (`SeeParty(count, now, runOn: false)`), so a
count disturbed by the open menu (measured: an open menu added a row) or by the owner leaving cannot
restart the spam; `KeepSender()` is true, so the stop the engine asked for becomes a hold.

Any failure leaves the owner in the party as its leader - the safe state - withdraws the handover's
queued lines, sends Escape only if it opened a menu, journals the step and the reason, and tells him
on the screen line and, if Telegram is set up, on the phone. A missing confirmation after the promote
click or after `/leave` also keeps a screenshot: the game has strings for "Promote {0} to Party
Leader?" and "Are you sure you want to leave the party?", and when it shows them is unverified.

Cancelled by: Stop, F9, the panic key, Start pressed by hand, the form closing.

### 7.1 What the overlay's party strip reads

The overlay asked (2026-12-22) for the handover's states, to show one item in its strip above the party.
`HandoverNow()` on the form returns an immutable `HandoverView`, replaced whole on every change (one
volatile reference, so any thread may read it): `Step`, `Why` (empty unless `Failed`), `Since` (UTC, when
the step began, for "жду бегуна 0:42"). The journal keeps its English lines; the strip words below are a
proposal the owner has not seen yet.

| Step | means | strip words (proposal) |
|---|---|---|
| `Off` | switch off or no runner's character | item hidden |
| `Armed` | waiting for the party to fill | ждёт полную пати |
| `WaitGame` | full; waiting for the game in front (120 s) | жду окно игры |
| `Inviting` | `/invite` queued, waiting for its ticket | зову бегуна |
| `RunnerComing` | waiting for the runner to join (120 s) | жду бегуна |
| `Promoting` | menu, PROMOTE, the leader notice (8 s) | передаю лидерку |
| `Announcing` | the party line | пишу в пати |
| `Leaving` | `/leave` and its confirmation | выхожу из пати |
| `Done` | handed over; shown until the next round arms | передано |
| `Failed` | stopped at the first step it could not confirm | не вышло: `Why` |

`Why` is one of a closed list, each with its strip words: game not in front (игра не впереди), runner
did not join (бегун не пришёл), runner not in the menu (бегун не найден), promote not confirmed (нет
подтверждения лидерки), did not leave (не вышел из пати), stopped by the owner (остановлено), eyes not
available (нет читалки).

## 8. The engine

- `SeeParty(count, now, runOn)`: the refill branch only when `runOn`. The form passes
  `roundOpen && !handoverActive`. `ResumeMacro` checks `roundOpen` again, for the press that lands in
  the same instant. This is the owner's "refill only during F8" (journal of 1.14.0, twice: `stop`,
  then 0.3 s later `resume - 0 of 5 on screen`).
- `PollPanel` tells the engine about every reading, not only a changed one, so `ScreenFresh` means
  "read in the last 15 s" as the engine's own tests assume. The journal still writes on a change only
  (`count == screenSeen` stays in the body).
- `{party}` in a step or in the advert becomes `<seen>/<slots>` while the screen is fresh, and nothing
  when it is not. `Arrived` is never used for it: it only grows.

## 9. Settings and controls (PARTY section)

| setting | control | default for an old profile |
|---|---|---|
| `AutoHandover` | chkAutoHandover - "Hand over automatically when the party is full" | off |
| `RunnerChar` | inpRunnerChar - "Runner's character" | empty: the automatic path refuses to arm |
| `RunnerNick` (exists) | inpRunner - "Runner's account (Name#1234)" | empty: no header check |
| `HandoverSay` | inpHandoverSay - "Say in chat after the handover" | null = the built-in line; "" = say nothing |
| `AutoNextRound` | chkAutoNextRound - "Start the next round after leaving" | off |
| `TypeWhenStopped` | chkTypeWhenStopped - "Keep inviting and answering while the spam is stopped" | off |

Also in this section: "Full party = only the game says so" is renamed to what it does - the invite
count stops nothing - because with screen counting on, the screen decides before the game does. The
manual "Hand over the party" button stays and uses the same controller from the promote step on.

## 10. Order of work

Each step is test-first and leaves the suite green.

1. Fixes that stand alone: refill only during F8; the suite's own stray sender
   (`ScreenSettingsSurvive` launches a real sender with the default window title); every panel reading
   reaches the engine; `{party}`; Upload log sends the last three days; the renamed checkbox.
2. The sender: `senderLock` and modes; `InboxLine` source and ticket; `PostDirect`; `ServeHeld`;
   `inputGate`, `HoldTyping`, `typedHook`; the clipboard changes; `WriterNow()`; `TypeWhenStopped`.
3. `PartyRows`, measured and validated on the saved frames and strips.
4. The handover controller, its settings and controls.

## 11. What only a live run can settle

- the offset of the member menu from the right-click point (searched, then remembered);
- whether right-clicking a member's NAME on the panel opens the member menu, as right-clicking the row did;
- whether `/leave` or the promote click raise a confirmation dialog;
- whether a `%` line reaches party chat whatever channel the box was left on;
- whether the party notices are switched on in the owner's "Notification Popups";
- what the game shows when the runner is offline, already in a party, or the party has no seat.

Until then each of these ends in a named failure with a screenshot, not in a guess.
