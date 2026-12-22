# Payment collection: a party ledger, a panel, and trades taken by the program

**Date:** 2026-12-23
**Status:** design, not built. Approved approach: A, in two stages (section 4).
**Branch:** none yet. Build in its own worktree (section 0).
**Evidence:** code read at `d09a424`; the owner's real `Client.txt` (174,350 lines); web sources for
PoE2 1.0. Everything marked *unconfirmed* is listed again in section 15.

## 0. Parallel-execution coordination

- The main tree `Desktop\projects\poe-chat-macro` belongs to the coordinator window and keeps moving.
  Build this in a separate worktree on a new branch (suggested `feat/poe-pay`), never in the main tree.
- New code goes into new files. Shared places (`Settings`, `RebindHotkeys`, `WndProc`, the page table,
  `run-tests.cmd` NEW lines, README's csc line) are add-only.
- Never edit `src/GameText.cs` or `model.bin`. Reader requests go to
  `poe-craft/ocr/reader/CONTRACT.md` as dated entries.
- Never open or print `poe-chat-macro.json` (it holds a live key). Never quote a player's name in the
  repo, a test, a commit or a report; evidence frames stay git-ignored.
- This design CONSUMES the single holding sender from
  `2026-12-22-auto-handover-design.md` section 5 (`PostDirect`, `HoldTyping`, `inputGate`). It is not
  built yet (no such names in `src`). My call: this plan builds it as its first task, in this
  feature's worktree, exactly as that spec's section 5 describes; that section rewrites existing
  sender bodies, which is the one allowed exception to add-only. Before starting, ask the coordinator
  window whether it is already in flight; if it is, build on top of that branch instead. Never add a
  second writer.
- Tests run only through `tools\quiet\quiet.ps1`. UI changes need `tools\shots\shots.ps1` screenshots
  and a real launch.

## 1. Intent

The owner sells Trial of the Sekhemas carries: the program recruits a party, the boss is killed, each
buyer takes the last two Ascendancy points and pays in Divine Orbs through the trade window. Today
the payment is collected by hand, 10-20% of buyers leave without paying, and nobody keeps count.

His words:

> «игроки должны заплатить деньги в конце сервиса я хочу сделать это автоматически»
> «я хочу чтоб у каждого игрока писался визуальный интерфейс от проги с его никнеймом и галочкой
> оплатил он или нет ... и так же какую цену он должен заплатить»
> «программа по никнеймам сверху вниз по списку пати раскидывает трейды если человек не сует x время
> ничего мы отменяем трейд ... и переходим к следующему ... потом пробуем по кругу x раз»
> «пусть панелька сама исправляется типо чисто визуал а она сама себя программа исправляет без
> человека»

This reverses two written non-goals ("taking payment", "judging whether a buyer actually paid" in
`2026-12-18-auto-invite-design.md:59-60`, and «не принимает оплату» in `READ-ME-FIRST.txt:103`).
Both texts must be updated when this ships.

## 2. Goals, non-goals, anti-goals

**Goals**

1. A ledger of the current party: every invited player, the price that player owes, what they have
   paid, and a state. It exists from the moment of the invite.
2. A panel over the game that shows the ledger. Display only. The program keeps it right by itself.
3. A price per player: the base price for a normal buyer, the haggled price for a haggler.
4. A rule for taking hagglers without the owner's click.
5. One bind that collects payment from everyone, before or after the boss - the program does not need
   to know which.
6. Trades the program did not start (a controller player's request, a request the owner accepted by
   hand) are still counted and attributed.
7. A permanent list of debtors, shown when a debtor whispers again.
8. The ledger travels to a runner's copy of the program when the party is handed over.
9. A calm automatic answer to "I did not get my points".

**Non-goals**

- Any currency other than Divine Orb. Other items are accepted with the trade and not counted.
- Starting collection without the bind (the owner may ask for it later).
- Answering a haggler with a counter-offer.
- Kicking a non-payer. The program only shows who has not paid; the owner decides (my call - the
  owner did not ask for a kick, and the program does not know whether the boss is dead).
- A second resolution or UI scale beyond what the eyes already support (1920x1080, his UI scale).

**Anti-goals** - the feature has failed if any of these happens, even if everything else works:

- The program accepts a trade while anything lies on OUR side of the window.
- A row shows "paid" because of the program's own click. Only the game's `Trade accepted.` line
  may complete a payment.
- A payment is credited to the wrong player.
- The owner has to correct the panel by hand in the normal case.
- A second chat writer, or mouse input that races the typing.

## 3. Constraints (what is true today)

Verified in code or in his log unless marked otherwise.

**Log**
- `: Trade accepted.` (20 in his log) and `: Trade cancelled.` (7) exist and **name nobody**. Nothing
  is logged when a trade request is sent, received, declined or expires, and nothing about joining,
  leaving or kicking in the party. `: <name> has joined the area.` / `has left the area.` exist.
- The parser drops the trade lines before the engine (`ChatLog.cs`, `HearLine` in
  `MainForm.LogEngine.cs:313-325`). A new line kind needs an exact-match rule in `IsTheGamesOwn`
  (`ChatLog.cs:329-349`).
- System lines follow the client language. The parser knows English only. The Russian wording of the
  trade lines was not found anywhere and must be captured from a real log.

**Ledger**
- There is no price per buyer. `IsUnderAsk` sums the offer in a whisper and returns only yes/no
  (`Classifier.cs:646-685`). The one price is `Settings.AskPriceDiv`.
- A Haggle verdict does nothing (`InviteEngine.cs:337`); the owner invites by hand.
- The engine remembers bare names (`_invited`, `_invitedEver`, `_arrived`) and Start wipes them
  (`NewRound`). Players taken by invite-back never reach the engine. The program does not know who
  is in the party; `PartyPanel` reads a count.
- Nothing about buyers survives a restart. `IgnoreList` is the only per-name memory.

**Hands**
- Chat lines are typed only by the spam-cycle `WorkerLoop`; a full party stops the cycle, and queued
  lines older than 90 s are dropped. So after the boss nothing can be typed today. The holding sender
  (gate G2) is designed and not built.
- `PoeMouse` has `MoveTo` and a zero-delay `ClickAt`. There is no hover-and-wait helper and no
  Ctrl+C-and-read helper. The clipboard is used from an STA worker with retries.
- The panic key (Pause/Break) is not checked inside click sequences. There is no cancel flag for them.
- Binds are `RegisterHotKey` ids handled in `WndProc`.

**Eyes**
- Capture is `Graphics.CopyFromScreen` converted to grey; colour is discarded. Windowed fullscreen
  only.
- Vendored reader pair is r6. `ReadName`, `FindExpected` and `ReadContaining` exist only in the
  unreleased r9 pair.
- The member-menu caption `TRADE` reads 10/10 on its own button, but `Promote.TextRuns` would discard
  it (53 px of ink, `MinRun` is 60), it sits 161 px below PROMOTE, and the entry is absent when the
  member is in another instance.
- **No frame exists** of a trade-request plate, a pending-request pop-up, the trade window in any
  state, or a currency stack inside it.

**Game (web sources, PoE2 1.0)**
- `/tradewith <character>` exists. Whether it works in the trial's boss room is *unconfirmed*.
  An undocumented `/accept` exists; what it accepts is *unconfirmed*. There is no `/decline`.
- Items offered by the other side must be hovered before Accept works (several guides; no GGG text).
- Ctrl+C copies a hovered item; the text follows the client language (`Stack Size: 3/20`,
  `Размер стопки:`). Working on the partner's side of the trade window is *unconfirmed*; the owner
  believes it works.
- Controller players can in theory accept a request, but it is reported broken; the owner's rule
  "they can only send" stands.

**Window and overlay**
- The Session page is full to the pixel and `docs/REDESIGN.md` is binding. The overlay's cores are
  merged and not wired; gate G3 (overlay UI contract) is open; `OverlayWindow.Show()` takes focus
  (known defect). The planned party strip is "text and digits only", which fits this panel.

**Policy**
- GGG's developer docs: "Macros must be invoked manually by the user (automated invocations such as
  ... reacting to file changes, or from reading the screen are not allowed)" and "may only perform
  one action that interacts with the game". Stage 2 is outside these rules, as the spam cycle and
  auto-invite already are. The owner knows; stage 1's bind (one press, one `/tradewith`) is inside
  them.

## 4. Approaches

**A. Chat and log first; eyes only on the trade window. (chosen)**
Open a trade by typing `/tradewith <name>`, as the program already does with `/invite`. Read the
amount with Ctrl+C on each hovered item. Confirm from the log. Read the screen only where nothing
else can tell: the incoming-request plate and the trade window. Fewest screen states; needs frames
of those states from the owner.

**B. By mouse, as a person does.**
Right-click the portrait, click TRADE. More screen states, a new way to find a short caption, and no
TRADE entry when the member is elsewhere. Kept only as the fallback for opening a trade if
`/tradewith` fails in the boss room.

**C. A helper: one press, one action.**
The bind sends `/tradewith` to the next player; the owner hovers and accepts himself; the panel counts
from the log. Least risk, not the automation he asked for.

**Choice (the owner's, 2026-12-23):** A, in two stages. Stage 1 is everything that needs no trade-window
frames and behaves like C. Stage 2 is the full automation and starts when the frames exist.

## 5. The ledger

One ledger per party. A row: character name (compared case-insensitively), price in Divine Orbs,
paid so far, state, attempts, time of invite, how the player got in.

**Who gets a row** - every invite the program knows about, at the moment it is made:
- the engine's own invite after a Buy verdict ("+"): the base price `AskPriceDiv`;
- a haggler taken by the rule in section 6: the price the player named;
- an invite by the owner's hand (overlay [+], or a typed `/invite` the program sees): the price the
  player named in a recent whisper if there was one, otherwise the base price;
- invite-back (the plate flow): the base price;
- on the runner's side: the rows of a received `pay>` line (section 8);
- during collection (stage 2), an unknown name on an incoming trade-request plate or in the trade
  window: a new row at the base price - someone who comes to pay is never ignored (my call).

An unknown name in a `has joined the area` line does NOT create a row: strangers appear in towns and
hideouts, and an invite typed by hand in the game is invisible to the program until that player
trades.

**Prices are whole Divine Orbs** (only Divine Orbs count as payment). An offer that is not a whole
number of divines, or that mixes in other currency, is never taken by the haggle rule; if the owner
invites such a player by hand, the price is the offer rounded up to a whole divine.

**States:** invited -> in party (seen `has joined the area`, or counted on the panel) -> during
collection: queued / request sent / trade open / paid `n/price` / underpaid `n/price` / no answer /
left the area. A row is complete when paid >= price.

**Lifetime (my call):** Start and Stop do not touch the ledger. A ledger is closed when the owner
presses Start after its collection has finished, or when Start is pressed and the ledger is older
than 60 minutes with no collection run. Closing writes every incomplete row to the debtors list
(section 7) and the next invite begins a new ledger. The panel keeps showing a finished ledger until
the next one begins.

A handover is the third way a ledger ends: when the `pay>` line has been sent (section 8), the
recruiter's ledger is archived at once under a short id and writes NO debtors - collection is now the
runner's. The next invite begins a new ledger, so the next party never inherits these rows.

**Persistence:** the open ledger is saved to a file next to the logs on every change, so a restart of
the program in the middle of a run loses nothing. Not in the settings file.

## 6. Taking hagglers

The offer is parsed from the whisper (the sum `IsUnderAsk` already computes must be returned, not
thrown away). Discount = base price - offer.

- Discount <= allowed discount (default 1 div):
  - recruiting has run longer than N minutes (default 3) -> invite at the offered price;
  - otherwise -> invite with a chance (default 25%). The dice are rolled **once per player per
    ledger**; a repeated whisper does not re-roll before the N minutes pass. After N minutes a player
    who lost the roll is taken on their next whisper.
- Discount larger than allowed -> as today: shown to the owner, no invite.

"Recruiting has run" is counted from the Start that began this ledger, excluding time stopped.

The classifier prompt hard-codes "asking price of 3 divine orbs" (`Classifier.cs:950`) while the word
list uses `AskPriceDiv`; the advert templates hard-code "3div". Fix both so one number rules.

## 7. Debtors

A permanent file: name, date, price, paid. A row is added only when a ledger CLOSES with the row
incomplete (my call). `has left the area` alone is not final: the row shows "ушёл из зоны", stays in
the queue for later rounds, and returns to "в пати" on `has joined the area` - a party walks through
several rooms, and a buyer may step out and come back to pay.

When a debtor whispers again: the decision feed shows the note (for example «кинул 23.12 на 4 div»),
and the program does not invite them by itself. The owner still can. If the owner invites a debtor,
the new row's price is the normal one; clearing an old debt is editing the file (my call; ask if a
control is wanted).

## 8. The ledger travels to the runner

The program runs on the runner's PC too. When the party is handed over, the recruiter's copy whispers
the runner one line the runner's copy understands, and a person can read:

`pay> #k7 4: NameA, NameB  3: NameC`

(`#k7` is the ledger's short id; the result line repeats it, so a late result can never be applied to
a different party.)

- Sent at the handover step that says "who to pay" (automatic handover), and by a button/bind for a
  handover done by hand.
- The runner's copy accepts such a line only from character names listed in its setting "accept
  ledgers from". Anything else with this prefix is ignored and noted in the journal.
- If the names do not fit one chat line, send two; each line stands alone.
- A received line replaces the runner's open ledger; rows start as "in party".
- When the runner's collection finishes, the runner's copy whispers the result back
  (`paid> #k7 NameA 4/4, NameC 0/3`) and the recruiter's copy, trusting only its configured runner,
  writes the incomplete names of the archived ledger `#k7` to its debtors (my call: the recruiter is
  the one who invites, so he needs the debtors). If no result line ever arrives, nobody from that
  ledger becomes a debtor: "unknown" is not "did not pay".

Whisper delivery can fail (`Failed to send whisper to <name>` is in the log). On that line, retry
once, then show the failure on the panel's head line.

## 9. The panel

A separate overlay window, text and digits only, no input. Approved look (the owner: «да конфетка
все так»):

```
Набор · 3 из 5                      Сбор оплаты · круг 1 из 3
 Name1    4 div   в пати             Name1    4 div   ✓ 4/4
 Name2    3 div   в пати             Name2    3 div   … трейд открыт
 Name3    4 div   приглашён          Name3    4 div   2/4 недоплатил
                                     Name4    4 div   ☐ в очереди
                                     Name5    4 div   ✗ ушёл из зоны
```

- It appears with the first invite and changes its head line when the bind is pressed.
- It is registered with `OverlayShield` so it never appears in the program's own screen grabs, and it
  must never take focus (fix or avoid the `Show()` defect).
- Position: outside every band the program reads or the game uses - the party count band (x 0-159,
  y 0-899), the member-menu band right of the portraits, the notice stack (x 1330-1889, y 595-808),
  the chat box (x 0-701, y 560-829), and wherever the trade window and the request plate turn out to
  be. The builder picks a default, shows the owner a real screenshot, and makes it a setting.
- This window is wired by this work; it does not wait for the chat overlay. Its look above is its
  contract for gate G3 purposes; new Russian read-out words go into REDESIGN section 11.

## 10. Stage 1: collection without eyes

Needs: the holding sender, the ledger, the two trade log lines.

- The bind sends `/tradewith <name>` to the next incomplete row, top to bottom; each press goes to
  the next one, and wraps.
- The owner hovers and accepts himself.
- `Trade accepted.` within the wait after a `/tradewith` credits the row that was last addressed. With
  no way to read the amount, the row shows `✓ трейд` (traded, amount not read) and counts as
  complete. `Trade cancelled.` returns the row to the queue. A second press of the bind inside the
  wait is ignored.
- Accepted limit of stage 1 (my call): if the owner accepts ANOTHER player's request by hand while a
  `/tradewith` is pending, the trade is credited to the wrong row and stage 1 cannot notice. The
  `✓ трейд` mark says exactly this: "a trade happened, not verified". Stage 2 removes the limit by
  reading the window.
- A `Trade accepted.` with no `/tradewith` before it (the owner took a request by hand) cannot be
  attributed in stage 1: the head line shows "1 трейд не распознан". This is the one place stage 1
  falls short of "corrects itself"; stage 2 closes it.
- Leaving players, debtors, the runner transfer, the haggle rule and the auto-answers all work in
  stage 1.

## 11. Stage 2: the program takes the trades

One controller on its own thread. It types only through the holding sender, moves and clicks only
under `inputGate`, checks the cancel flag and the panic key in every wait, and waits on conditions,
never on fixed sleeps. Pressing the bind again, the panic key, or losing the game window stops it;
an open trade window is then left to the owner.

**Where facts come from**
- who the window is with: the name read from the trade window (*needs a frame to confirm it is
  shown*); if it cannot be read, the last thing the program did (its `/tradewith` target, or the
  plate it accepted);
- what was offered: Ctrl+C on each occupied cell of the partner's grid;
- that the trade happened: only the log line.

**The loop**
1. Take the next incomplete row. Type `/tradewith <name>`.
2. Wait for a trade window (default 12 s). None -> "no answer", next row.
3. Window open, partner's grid empty: wait (default 25 s). Still empty -> click Cancel, wait for
   `Trade cancelled.`, next row.
4. Items seen: hover each occupied cell, clear the clipboard, Ctrl+C, read it. Sum the Divine Orbs.
   Check that our side is empty. Click Accept.
5. Wait for `Trade accepted.` (default 30 s) while watching the partner's grid. If the grid changes,
   read again and accept again. On the log line: credit the sum from the last complete read.
   On timeout: Cancel, next row.
6. After the last row, start the next round over incomplete rows (default 3 rounds). Then finish:
   incomplete rows stay as they are and go to debtors when the ledger closes.

**Incoming requests.** Throughout collection the program reads the notice area for a trade-request
plate. A sender that matches an incomplete row is accepted as soon as no trade window is open, ahead
of the queue; a pending outgoing request is abandoned. A sender not in the ledger is ignored. A name
that does not match exactly is accepted only if it is within one character of exactly one row.

**Trades the owner makes by hand.** The window watcher runs for the whole collection, not only for
trades the program opened: any trade window is identified and counted, and its `Trade accepted.` is
credited the same way.

**Underpayment.** Whatever is offered is accepted. Sum < price -> the row shows `n/price`, one
whisper reminder is sent, the row stays in the queue for the next round. No second reminder.

**Messages (drafts; RU or EN by the player's own last message, EN when unknown)**
- at start, to party chat (my call, a setting, on): "Payment time. I'll send each of you a trade
  request in turn. On a controller: send the trade request to me instead."
- to a "no answer" player, once: "Send me a trade request, or accept mine - {price} div."
- underpaid, once: "You paid {paid} of {price} div. Please trade the remaining {left}."

**Safety rules**
- Before every Accept, our grid must match its empty baseline. If not: Cancel, stop, tell the owner.
- The cursor never enters the inventory area during collection. Ctrl is pressed only while the
  cursor rests on the partner's grid.
- An occupied cell that gives an empty clipboard twice is "unread": it is not counted and the row
  shows `?` next to the sum.
- A sum is credited only from a read made after the last change of the grid; otherwise the row is
  `✓ ?`.
- Every screen test used here (window open, cell occupied, Accept available, our side empty) is
  measured on both classes of real frames before it is relied on, and watches the narrowest region
  that carries the signal. If a state is shown only by colour, capture that region in colour.
- On a client whose system lines are not in a known language, collection refuses to start and says
  why.

## 12. "I did not get my points"

- Read both whispers and party chat (`%`) from ledger members; answer always by whisper.
- Checked BEFORE the existing `points` topic: today "не получил очки" matches its keyword "очк" and
  would get the wrong canned answer.
- Word list first, the model when reachable; the model only picks the topic, it never writes text.
- One answer per player (the existing one-per-topic limit).

Text (the owner's facts: enter side is west; newcomers run deeper into the room):

> EN: "The points come from the Altar of Ascendancy, not from the kill itself. Walk up to the altar
> from the entrance (west) side and left-click it - on a controller, the interact button. Don't run
> deeper into the room."
>
> RU: «Очки даёт алтарь, а не само убийство босса. Подойди к алтарю со стороны входа (с запада) и
> нажми на него ЛКМ, на геймпаде — кнопкой взаимодействия. Вглубь комнаты бежать не надо.»

The classifier prompt change is a separate small task at build time: the asking price comes from the
setting, the new topic is added with an explicit priority over `points`, and "unsure" stays a
permitted answer.

## 13. Settings

| Setting | Control | Default for an old profile |
|---|---|---|
| Base price | existing "Asking price, div" | unchanged |
| Allowed discount, div | number | 1 |
| Take hagglers after, min | number | 3 |
| Chance to take a haggler at once, % | number | 25 |
| Collect payment bind | key | none (off) |
| Rounds | number | 3 |
| Wait for the window, s | number | 12 |
| Wait for items, s | number | 25 |
| Wait for their accept, s | number | 30 |
| Announce in party chat | tick | on |
| Accept ledgers from (names) | text | empty |
| Runner to send the ledger to | reuse the handover's runner | - |
| Panel position | x, y | builder's default |
| Message texts | RU/EN pairs like `TopicDef` | the drafts above |

The serializer skips field initialisers: defaults go in `NormaliseInvite` or as inverted bools, and
every field must round-trip (`WiringTests.CaptureRoundTrip`). A new Settings section is a REDESIGN
contract change - list it for the owner before building.

## 14. Order of work

**Stage 1**
1. The holding sender (from the handover spec), with the panic key and a cancel flag honoured in
   click sequences.
2. Trade log lines in the parser, English; the Russian wording when captured.
3. The ledger, its file, and rows from every invite path.
4. Offer parsing and the haggle rule; the single asking price in prompt and adverts.
5. Debtors and the feed note.
6. The panel window.
7. The bind: one press, one `/tradewith`; crediting from the log.
8. The points answer; party-chat reading for ledger members.
9. The `pay>` / `paid>` lines.

**Stage 2** (after the owner's frames)
10. Frames into the evidence set; each screen test measured on both classes.
11. Reader r9 vendored (for `ReadName`), hashes in `docs/READER.md`.
12. Window watcher: open, whose, grid, our side, Accept, Cancel.
13. Hover + Ctrl+C reading.
14. The loop, rounds, incoming requests, hand-made trades.
15. Messages.

## 15. What only a live run or the owner's screenshots can settle

In-game checks (a minute each):
1. `/tradewith <name>` inside the boss room, before and after the kill.
2. Ctrl+C on the partner's item in the trade window; paste the text. Same on a Russian client.
3. What `/accept` does with a trade request pending.
4. How long an unanswered request lives; whether the "pending" pop-up has a Cancel; whether a new
   `/tradewith` replaces a pending one.
5. Whether changing the offer resets an Accept already pressed.
6. The Russian wording of `Trade accepted.` / `Trade cancelled.` / the area lines (from a real log).
7. Whether a request plate can be accepted while another trade window is open.

Screenshots needed for stage 2 (1920x1080, his UI settings, windowed fullscreen):
the trade-request plate; the pending-request state; the trade window empty; with one Divine stack;
with several items; with the cursor on an item; after our Accept; after their Accept; with something
on our side; the "trade cancelled" state.

## 16. Left to the builder

File and class names; the ledger file format; how occupied cells are found; dwell times; the exact
default panel position; how the window watcher is scheduled against the invite-back and party-count
grabs; test layout (pure deciders over `IScreenText`, positive and negative frames, as today).
