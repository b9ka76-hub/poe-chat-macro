# PoE Chat Macro

Works with **Path of Exile 1 and Path of Exile 2** - the chat commands and the key
sequence are identical, and the default window filter `Path of Exile` matches both
(PoE 2 titles its window `Path of Exile 2`).

Rotates Path of Exile trade channels and posts a message in each one, and - with
**Auto-invite** on - reads the game's own chat log to invite the buyers who answer.
A single .NET Framework 4.x WinForms binary, no dependencies, no injection — it only
synthesizes keystrokes with `SendInput`, the same thing AutoHotkey and Awakened PoE
Trade do.

## Run

Run `PoEChatMacro.exe` (it asks for Administrator — without elevation the keystrokes
silently do not reach the game, because PoE runs at a higher integrity level).

## The window

One small fixed window, 560 x 518, with three tabs - **Session** (what you watch while
selling: auto-invite, the decision feed, who waits, what needs an answer), **Messages**
(what gets typed: the message pool and the macros) and **Settings** (a list of
sections). Above the tabs' pages sits the rail: **Start** / **Stop** with their real
hotkeys, the state word, the party, the channel sweep and the round clock. The chevron
in the title row collapses the window to the rail alone (560 x 96); Start and Stop keep
working there.

| Control | Where | Meaning |
|---|---|---|
| Message | Messages -> Pool | The paste of the active slot. Keep the leading `$` — that is PoE's trade-chat tag, so the line lands in trade whatever tab is focused. |
| Trade channels `N to M` | Messages -> Pool | First and highest channel of the rotation; it wraps back to the first after the highest. |
| Delay between channels | Settings -> Chat and timing | Wait after a full cycle before moving to the next channel. |
| Manual mode | Messages -> Pool | F8 posts exactly one cycle and advances the channel. No timer. |
| Start / Stop | the rail | Also `F8` / `F9` globally (or the keys bound in Settings -> Typing and window). `Pause`/`Break` is a panic stop that works while the game has focus. |

## Steps and placeholders (Settings -> Chat and timing)

Steps are one chat message per line: `text|delay_ms`.

```
/trade {t}|1000
${msg}|2500
```

Placeholders:

- `{msg}` — the active slot's message (Messages -> Pool)
- `{t}` — current trade channel, +1 each cycle, wraps at max
- `{n}` — free counter, start value and step are configurable (this is the "command with a
  number that goes +1 on every send")
- `{max}` — the configured max channel

A line starting with `#` is a comment. If a line has no trailing `|number`, it gets 1000 ms.

Other settings: delays around opening chat and pressing Enter and random jitter added to every
wait (Chat and timing); clipboard-vs-typing mode, `Ctrl+A` pre-clear, `Escape` after sending,
and the window title the macro requires to be focused (Typing and window). Messages -> Pool
shows the round's lines exactly as they will be typed, and how long a round and a full sweep
take.

Press **Save** to write `poe-chat-macro.json` next to the script; it is reloaded
at startup.

### Updates

**Check for updates** asks GitHub for the newest published release of
`b9ka76-hub/poe-chat-macro`, compares its tag with the version shown beside the
button, and - after you confirm - downloads `PoEChatMacro.zip`, closes the
program, unpacks the new build over the folder and starts it again.

The release zip deliberately does **not** contain `poe-chat-macro.json`, so an
update never overwrites settings, profiles or the gateway key.

**The unpacking happens inside the running program**, not in the script. It
used to be a `powershell -Command Expand-Archive` line in a hidden console
that ran after the program had already closed: on another machine that is one
more thing which can be missing, blocked by policy or stopped by an antivirus,
and when it failed there was no window to say so in, no log, and the script
deleted itself. Reported on 2026-12-18: the program closed and never came
back, and the folder still held the old build.

Now the program unpacks the zip itself while it still has a window - a failure
is a message he can read - checks the folder is writable before closing, and
the script only waits, `xcopy`s and starts the exe, using nothing but cmd
built-ins. It writes `update-log.txt` next to the program at every step, and
if the new build does not come up it says so in a console window that stays
open instead of disappearing. The button
declines while the macro or the watcher is running: a restart mid-cycle would
drop the invites still queued.

Publishing a release:

This project lives inside the `projects` monorepo and is mirrored to its own
repository as a subtree, so publishing goes:

```
# from the monorepo root, after committing
git branch -f poe-export $(git subtree split --prefix=poe-chat-macro)
git push https://github.com/b9ka76-hub/poe-chat-macro.git poe-export:main
git tag -f v1.2.0 poe-export
git push -f https://github.com/b9ka76-hub/poe-chat-macro.git v1.2.0
gh release create v1.2.0 <zip> --repo b9ka76-hub/poe-chat-macro -t v1.2.0 -F notes.md
```

The zip holds exactly these twelve files and nothing else:

```
PoEChatMacro.exe
READ-ME-FIRST.txt
model.bin
fonts\IBMPlexSans-Regular.ttf
fonts\IBMPlexSans-Medium.ttf
fonts\IBMPlexSans-SemiBold.ttf
fonts\IBMPlexSans-OFL.txt
fonts\MartianMono-CnRg.ttf
fonts\MartianMono-CnMd.ttf
fonts\MartianMono-CnBd.ttf
fonts\MartianMono-NrBd.ttf
fonts\MartianMono-OFL.txt
```

`model.bin` is what the eyes read with (`docs/READER.md`); without it the app
says so on the screen line and runs blind. The seven `.ttf` files are every
font `Theme.Register` loads - it registers every `*.ttf` it finds in `fonts\`,
so a missing one is a silent fall back to Segoe UI and Consolas. The two
`-OFL.txt` files are the licences those fonts ship under and have to travel
with them.

Build it from a staging folder, never by zipping the working tree: the working
tree holds `poe-chat-macro.json` with the gateway key, and shipping that in a
release would publish the key and overwrite every user's settings.

`Updater.Version` in `src/Updater.cs` must equal the tag, otherwise the new
build keeps offering itself the same update.

## Topics and words

Everything the program decides by is data in the profile, edited from
**Settings -> Auto-invite -> Edit topics and words**, not compiled in:

- **Question topics.** Each has an id, its keywords, and a Russian and an
  English answer. Add, rename and delete them freely. The id travels into the
  model prompt, so it is reduced to letters, digits and dashes.
- **Word lists.** Buy, junk, thanks and "somebody is selling to me", plus the
  two whole-word lists. Entries are substrings, so `мест` matches `место`,
  `места` and `есть ещё место`. The weak words (`я`, `да`, `me`) stay compiled
  in: they only count in a whisper of two words or fewer, and one careless
  entry there would read every long question as a request to join.

An edit takes effect on the next whisper - the system prompt is rebuilt per
call, so the watcher does not have to be restarted. A list emptied entirely
keeps its words rather than matching nothing, and a vocabulary that fails to
load falls back to the shipped one.

A profile written before this feature is migrated on load: its six answers
move onto the matching topics.

## When the game says the party is full

**It is written, but it is not enough on its own.** The owner's decision feed
on 2026-12-20 shows it arriving and doing its job: a `GAME "party full" -> stop`
row, with the Telegram push right behind it. The catch is when it arrives - the
game refuses an invite only when the macro tries to add somebody to a party
that is already full, so a round where nobody writes after the last man joins
never produces the line at all. That is why arrivals (above) are the primary
signal and this one is the backstop.

An earlier version of this file said the line did not exist. That was wrong: it
was written from a log that ended before any sixth invite was attempted, so the
line could not have appeared in it.


`Failed to send invitation because your party is already full.` is written to
`Client.txt` like any other client message, so the macro reads it and takes it
as the truth about the party - above its own invite count, which cannot know
about somebody invited by hand or left over from the last run.

On that line it stops the spam cycle and stops inviting. Questions are still
answered, and anybody who writes meanwhile keeps his place in the queue and is
invited first when the next round opens. Only pressing Start clears it.

The counters line says PARTY FULL while it holds.

The party also counts as full when **enough invited players have actually
arrived** - `Arrived >= Slots`. Measured on a real evening (2026-12-19): with
the switch below on, the owner's party filled and he was told nothing, because
the game only refuses an invite when the macro tries to add somebody to a party
that is already full, and nobody wrote after the last man joined. Arrivals are
the honest measure in either mode: invites are not players.

**Keep inviting until the party is full** (Settings -> Party and screen)
decides whether the invite count may end a round. Off, the default, it does:
**Party slots** on Session decides, and the Nth invite stops the spam cycle and
parks everyone after it on the waiting list. On, that count stops nothing -
invites keep going out until the party is really full. With **Count the party
off the screen** on, the screen decides: it sees the last man join before the
game has anybody to refuse. Without it, the game's own refusal or
`Arrived >= Slots` does. Five invites are not five players: somebody declines
and somebody never clicks, and the round ends with a half-empty party and a
macro that thinks it is done. Each name is still invited once, so the switch
cannot spam one person. The switch used to be called "Full party = only the
game says so"; the profile keeps its old key, `InviteOnlyGameFull`, so a saved
setting survives the rename.

## The run clock

The rail runs a clock, bottom right. Start starts
it, it ticks while the run is on (`running 1:30`), and it freezes:

- on Stop, as `остановлен 1:30`;
- when the party fills, as `party full in 0:45` - the fifth invite or the
  game's own refusal, whichever came first.

It is one clock, started once per round, so the number after a full party is
how long that party took to fill. The next Start clears it.

The detection needs both halves of the sentence - "failed to send invit" and
"party is already full" - because the same log also carries `Failed to join
requested chat channel because it is full.`, which is a different thing. A
whisper is parsed first, so a buyer cannot stop the macro by typing the
sentence at him.

## Telegram when the party is full

He is AFK with his phone while the macro spams, so the one thing worth a push
is that the party is done. Settings -> Telegram has a switch, a box for a bot token
and a **Find my chat** button.

Setting it up once: @BotFather -> `/newbot` -> paste the token -> write anything
to the bot (a bot may not write first) -> press the button. The program reads
the newest chat id out of `getUpdates`, keeps it, and sends a test message.
A **Как настроить** button next to it prints those steps in full, including
what `Unauthorized` means; the text is `Tg.Howto`, so it sits next to the code
it describes and a test holds it to naming every step.

The chat holds **at most two messages**, by design:

- **The round.** One message, created once and edited in place for ever. It
  reads `Круг идёт 4:12` / `Позвано: 3 из 5, в пати: 2`, resets to the new
  round on Start and freezes on the result. Editing raises no notification,
  which is the point: he pressed Start himself and does not need telling - and
  the message is created silent too, so the only thing that ever buzzes is the
  push below. With "Keep inviting until the party is full" on, invites are
  unbounded and the party size is what ends the round, so the limit moves to
  the number it limits: `Позвано: 6, в пати: 4 из 5`.
- **The party.** `Пати собрана за 1:12`, once per round, at the moment the run
  clock stops - so both the slot count and the game's own refusal trigger it,
  and neither triggers it twice. This is the one push. It is deleted when the
  next round starts. No names: he said no names.

The two message ids live in `poe-chat-macro.json`, so a restart mid-evening
edits the same message instead of starting a third. The round message is
rewritten at most once every 15 s and only when the text changed: Telegram
tolerates about one request a second per chat and documents no limit for edits
at all. Two answers are not errors and are handled as facts - a message that is
gone (deleted by hand, or older than the 48 h a bot may reach back), which
starts a new one, and an edit Telegram refuses because nothing changed, which
means the message already says the right thing.

`InviteEngine` says this with `ActionKind.PartyFilled`, which carries the span
in seconds and nothing about Telegram; the form decides what to do with it. The
send runs on its own background thread with an 8 s timeout, because this is on
the watcher's path, and the result - sent or the reason it was not - goes into
the decision feed.

The bot token is a secret: it lives in `poe-chat-macro.json` next to the
gateway key, which is git-ignored and absent from every release archive.
Telegram refuses TLS 1.0, so the same explicit TLS 1.2 the gateway needs is set
here too. Measured from the owner's machine on 2026-12-18: the API answers in
0.37 s, and a bad token comes back as `Unauthorized` through the error path
rather than as an exception.

## Measured on a real week

A seller's own `Client.txt`, 2026-11-26 to 2026-12-20, read with the shipped
word list: **1451 whispers**, 863 of them a request to join, 192 a question,
42 haggling, 311 nothing worth answering.

Two numbers from it shaped the code:

- **23% of whispers land within five seconds of the one before**, and the
  busiest ten seconds held six. Read one at a time at a median 4 s a call, the
  sixth buyer waits half a minute - which is the pool below.
- The log carries the game's refusal **30 times** over those weeks, so that
  line is real; but it only ever appears where the macro tried to invite into a
  party that was already full, which is why arrivals decide the round.

The word list gained `зов`, `прими`/`принима`, `кидай`, `кинь` from the same
pass - every one of them somebody asking to be let in, in his own words, and
every one previously ignored. The junk list gained `не кидай`, `не зови`,
`не прими`, `не надо`, `не нужно`, checked first, because "спс не кидай пати
мне" is in that log too and reading it as a request would spend a slot.

## Counting the party from the screen

The log can only count people the program invited and saw walk into the area.
It cannot see a player the owner invited by hand, and it cannot see one who
leaves. The party panel at the top-left of the screen knows both, exactly, and
reading it is passive: a screenshot, no injection and no memory access.

Measured on the owner's machine (1920x1080, Windowed Fullscreen):

- a 160x900 strip grabs in 11-18 ms, and counting it costs 1-2 ms;
- the portrait frames give sharp horizontal edges - occupied rows measured
  3997..5160 on the top edge against 1430 for the hottest empty one, over four
  live frames at party sizes 0, 1, 2 and 5 and scene brightness from 23 to 57;
- the panel lists the OTHER members, so a full six-man party is five rows -
  exactly his `Slots = 5`.

**The grid is re-locked on every frame**, not taken from the calibration. In
the Trial of the Sekhemas the panel sits about half a row lower than in the
hideout, and a fixed anchor read that as nonsense: the "bottom" window landed
on the next frame's top line. Live, the locked row wandered between 200 and 204
even between two readings in the same hideout.

**Calibrate** (Settings -> Party and screen) finds the first row, the pitch, the band and the
threshold from a frame with at least two people in the party, so nothing is
hardcoded to one monitor or one UI scale. It refuses, in plain Russian, rather
than inventing a pitch from a single row.

Two rules keep a bad frame from doing damage:

- The panel is read only while a round is live and only while the game is the
  foreground window. Alt-tab to read Telegram and the capture holds whatever is
  on screen instead - believing that frame would say the party emptied.
- A black capture (what exclusive fullscreen gives), an uncalibrated shape, or
  a gap in the run - a later row occupied while an earlier one is not, which
  means a window is covering the panel - all report "cannot tell", and the last
  count stands. Only a frame that is genuinely readable may say zero.

**It outranks the arrivals counter, and nothing else.** Once a readable count
has arrived this round, `Arrived >= Slots` stands down: that counter can only
grow, so two players who joined and left would still be counted and the round
would end with three people in the party. The game's own refusal keeps working
either way - it is the game's truth, not a count of ours - and the invite cap
stays whatever the owner set it to.

What it decides: `count >= Slots` ends the round, exactly as the log signals
do. Somebody leaving does **not** restart it - his call - unless **Refill when
somebody leaves** is on, and then the invite budget is set to what
is actually in the party rather than to what the old counter said.

The rail carries the count where he looks: `3/5` with a pip per seat and the word
`пати`, all of it lit together with the state word `Пати полная` when the round is done. It reads the screen when the
screen is watching and the arrivals counter when it is not.

## Inviting back the people who invite you

Some buyers do not whisper: they send a party invite straight at the seller.
Those people were lost, because the macro never saw them. `Client.txt` does not
record an incoming party invite at all - not the event, not the name - so the
only place the invite exists is the screen.

Accepting it would be the wrong move: it puts the seller inside *their* party
and he stops being the leader. So the program does what a human does instead -
`J`, right-click the row in **Invitation Received**, **INVITE TO PARTY** - and
the invite goes out through the ordinary path, counting against the slots and
respecting the ignore list like any other.

**It never reads anybody's name.** The only things it recognises are four fixed
strings of the game's own UI font, matched pixel-for-pixel against a greyscale
grab. Names are never decoded, never logged and never sent anywhere.

**It moves the mouse.** This is the only feature in the program that does. It is
off until you turn it on, it only runs while a round is live and the game is the
window in front, and the cursor goes back where it was on every way out -
including a failure - with one exception: if the game stopped being the
foreground window mid-sequence, the cursor is yours again and it is left alone.

Nothing is ever clicked at a position somebody typed. Every click goes to a
point that a stencil matched on the frame being looked at right then; a step
that does not find what it expects inside its timeout stops, closes the panel,
writes what was missing to the decision feed and tries no sooner than four
seconds later. The decision to invite is taken twice - once before the panel
opens and again in the instant before the click - because the party can fill
while the context menu is opening, and a sixth invite is a slot you paid for.

Only the first pending invite is handled per pass. A second one is the next
pass's business; counting rows is how a party member gets right-clicked by
mistake.

### What you have to do

Three of the four strings ship with the program, and the fourth - the invite
notification in the top-right band - ships cropped from a real 1920x1080 frame,
so on a 1080p monitor the feature works with nothing pressed at all.

On any other resolution or UI scale, teach it the notification yourself:

1. Turn on **Invite back whoever invites me** in Settings -> Party and screen.
2. With **no** party invite on screen, press **Calibrate invites**. It
   says it has remembered the background.
3. Get somebody to invite you, and with the notification up press it again. It
   diffs the two frames and keeps whatever appeared - that region *is* the
   notification. It refuses, in plain Russian, if nothing changed or if half
   the band changed (that is the game doing something else).

The background is deliberately not saved to the profile: a background from last
week is another zone, another time of day and another notice stack. One press
costs nothing.

**Social panel key** is the key that opens the Social panel, `J` unless you
rebound it. Leave it empty for `J`. It is sent as a physical scancode, so a
Russian keyboard layout does not matter.

### Known limits

- The search boxes are measured at 1920x1080 and scaled for another screen.
  PoE's UI does not scale linearly with resolution, so at another size a box is
  a starting point - a miss shows up in the decision feed as "not found", never
  as a click in the wrong place.
- `DECLINE` is genuinely on screen twice while a notification is up: once on the
  panel row and once in the notice. Every search is therefore scoped to a small
  box - which is also why a whole-frame search is not an option, at about 1.6
  thousand million byte comparisons.

## Several buyers at once

Whispers are read by a pool of up to ten threads, because the reading is a
gateway call: a median 4 s, up to the 12 s timeout. Read one at a time, the
second buyer of a busy minute waited out the first one's call, and a buyer kept
waiting goes with somebody else. Measured: ten whispers that each cost a 1 s
call take 1.06 s in all, not ten.

Two rules keep it honest.

One person's lines are never read at the same time, or out of order: they are
one conversation, and the context window is built from what he wrote a moment
ago. The pool always takes the oldest waiting line whose writer is not already
being read.

Everything that is not a whisper - a join, a leave, the game's refusal - stays
on the watcher thread. It is cheap, and its order against the other lines is
what the round is counted from.

What a reading cost and what it decided travels with that line rather than
sitting in a field, or the feed would show one buyer's timing beside another
buyer's words; the file the feed is appended to is written under a lock, or two
threads landing together would lose a row to a sharing violation. .NET allows
two connections per host by default, which would have queued ten readers behind
two, so the limit is raised at the same place TLS 1.2 is set.

## "Waiting for a slot" is a record, not a queue

Whoever writes while the party is full is written down there and **never
invited automatically** - not when the next round opens, not when the slot
count goes up. A round belongs to whoever is asking now; inviting somebody who
asked half an hour ago would spend a slot on a player who has long since gone
with somebody else.

If one of them still wants in he writes again and is invited like anybody
else, and comes off the list at that moment. The list holds the last 60 names
and is cleared by **Reset counters**.

## Following the decision feed

The feed scrolls to the newest line by default. Untick **Auto-scroll** beside
its caption to read something further up without being pulled back down on
every whisper; ticking it again jumps to the newest line at once. The position
is restored with `EM_LINESCROLL` rather than `ScrollToCaret`, which scrolls the
minimum needed and therefore does nothing when the caret is already on screen.
The switch travels in the profile, inverted (`DecisionsNoFollow`), because a
profile written before it deserializes every bool as false and false has to
mean "follow".

## The gateway call is off the engine lock

Only the watcher thread feeds the engine, so one whisper is handled in three
steps: read that person's context under the lock, classify outside it, apply
the verdict under the lock again. The classification can take the whole
gateway timeout, and the UI thread waits on the same lock to refresh its panes
or to save an edited vocabulary.

Measured with a gateway stubbed to take 3 s: with the call inside the lock the
UI waited **2612 ms** for it; outside, **0 ms**. `WiringTests` keeps a
shortened version of that measurement.

An ignored name is recognised before classifying, so it never costs a call.

## Context window

A whisper is classified together with what the same person wrote in the last
few minutes - at most 4 messages, forgotten after 3 minutes and on every
Start. The model gets them as a short transcript; the word list re-reads them
only when the message on its own matched nothing, so context can turn silence
into an action but never the other way round. `[+2 ctx]` in the decision log
marks a decision that used it.

## Auto-invite

Reads the game's own `logs\Client.txt` - never the screen - and sorts each incoming
whisper into buy / question / haggle / thanks / junk.

| Control | Meaning |
|---|---|
| Auto-invite (Session) | Starts and stops the watcher. `F9` and the Stop button stop it too, and untick it. |
| Game log (Settings -> Auto-invite) | Path to `Path of Exile\logs\Client.txt`. `Browse` picks it. |
| Party slots (Session) | How many invites one round may send. The cap counts invites **sent**, not arrivals. |
| Asking price, div (Session) | Your advertised price. A smaller offer is haggling; the same price in a question is a price question. |
| Classifier model / API key / Use the model (Settings -> Auto-invite) | The gateway that sorts whispers. Off, or unreachable, and the built-in word list decides instead. |
| Never invite these (Settings -> Auto-invite) | One name per line. Wins over everything else. |
| Edit topics and words (Settings -> Auto-invite) | Your own words per topic, Russian and English. The model never writes text - it only picks the topic. |
| Decisions (Session) | One row per whisper and what was done about it; beside the head, the round tally `позвано N/M`, `зашло N`. |
| Waiting for a slot (Session) | The queue. |
| Needs an answer (Session) | Whispers nothing was written for. Click a line, pick a topic, press **Make a topic**. |

A buy gets `/invite <name>`, built directly and never through a placeholder. A question
is answered, **not** invited - with only five invites to spend, one must not go to
somebody still deciding; the buyer writes `+` after the answer, and that `+` is the
invite. Haggling, thanks and junk get silence. Russian or English is chosen by the
whisper itself: one Cyrillic letter picks the Russian answer.

The same topic is answered to the same person once, at most three auto-answers go out
per minute, and a name is re-invited at most twice in a row.

On the last invite the spam cycle stops itself and says `Party full - N invited.` - but
only after that last `/invite` has actually been typed. Invites queue up while the game
is not focused and are dropped once they are more than 90 seconds old: a stale invite is
worse than none.

**The API key lives in the config file (`poe-chat-macro.json`) and in profiles, never in
this repository and never in any committed file.** Replacing it is a one-line edit in the
app, not a rebuild.

## Build and test

```
C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe /target:winexe /platform:x64 /optimize+ ^
  /out:PoEChatMacro.exe /win32manifest:src\app.manifest ^
  /reference:System.dll,System.Drawing.dll,System.Windows.Forms.dll,System.Runtime.Serialization.dll,System.ServiceModel.Web.dll,System.IO.Compression.dll,System.IO.Compression.FileSystem.dll ^
  src\ChatFeed.cs src\Taught.cs src\OverlayModel.cs src\OverlayWindow.cs src\OverlayShield.cs src\Debtors.cs src\Ledger.cs ^
  src\Program.cs src\Theme.cs src\Controls.cs src\ChatLog.cs src\Classifier.cs src\InviteEngine.cs src\DecisionLog.cs src\Updater.cs src\Telegram.cs src\ScreenGrab.cs src\PartyPanel.cs src\VocabEditor.cs ^
  src\OverlayHost.cs src\MainForm.Handover.cs src\MainForm.LogEngine.cs src\MainForm.ScreenParty.cs src\MainForm.Sender.cs src\MainForm.Settings.cs src\MainForm.Telegram.cs src\MainForm.Typing.cs ^
  src\Journal.cs src\Questions.cs src\Stencil.cs src\InviteBack.cs src\GameText.cs src\GameEyes.cs src\Promote.cs src\InviteNotice.cs src\PartyRows.cs ^
  src\Kit.cs src\Bands.cs src\FeedList.cs src\Shell.cs src\Page.Session.cs src\Page.Messages.cs src\Page.Settings.cs src\Page.SettingsMore.cs ^
  src\Haggle.cs src\PartyNotices.cs src\ChatSender.cs src\HandoverRun.cs src\PayPanelModel.cs src\PayPanel.cs
```

Every `src\*.cs` belongs to that ONE continued command: append a new source to the
LAST line, never on a line of its own. A line without a trailing `^` ends the command,
cmd takes the rest for commands of its own - and says nothing at all when the file it is
handed exists, so the recipe exits 0, writes no exe, and only csc's `CS0246` says why.

```
tests\run-tests.cmd
```

builds and runs both suites - the macro suite against a real window that does not exist,
and the offline suites for the log parser, the classifier, the invite engine and the
settings wiring. Neither needs the game running, and neither types anything.

## Why the send sequence looks like this

Per chat line: `Enter` → `Ctrl+A` → `Ctrl+V` → `Enter` → `Escape`.

- This is the sequence in [awakened-poe-trade](https://github.com/snosme/awakened-poe-trade),
  `main/src/shortcuts/text-box.ts:18-50`.
- **Text goes through the clipboard, not typed keystrokes.** Awakened never synthesizes the
  message text at all. For a Cyrillic paste this is the route with evidence behind it;
  `KEYEVENTF_UNICODE` typing is kept as a fallback checkbox but is unverified in PoE.
- **`Ctrl+A` first** because the chat box keeps whatever was in it last time. Every tool
  works around this differently (Awakened uses `Ctrl+A`, POE-Trades-Companion sends `/` then
  backspace, POE_TradeMessageSpammer sends two backspaces).
- **Keys are sent by scancode**, not virtual key, so a non-QWERTY layout does not break them.
- Delays default to ~130 ms within a cycle and 2500 ms between channels, following
  `nidark/Poe-Companion` (`PoeCompanion.ahk:128, 771-776`). Awakened throttles overlapping
  sends with the comment *"This throttling helps against disconnects from 'Too many actions'"*
  (`HostClipboard.ts:101-104`) — that is the one hard constraint on speed that any source
  states, so do not drop the channel delay below ~2000 ms.
- A held physical `Shift` is released before each send, so the line cannot land as a
  modified keypress (`Guruds/PoE_MultiScript` does the same).

## Known unknowns

These were not answerable from any source and need a hand test in-game:

- Whether `Enter` closes the chat box after sending (inferred from community macros, not
  documented). The `Escape` step makes it not matter.
- Whether Cyrillic survives `Ctrl+V` into the chat box in the current patch — some old forum
  posts claim `Ctrl+V` does not work in PoE chat at all, while Awakened relies on it today.
  Test with one channel before running a full rotation.
- The server's actual message rate limit. No source states a number.
- The real maximum trade channel index. Channels are league-scoped and sparse; `Trade 820`
  exists. That is why max is a setting, not a constant.

## First run checklist

1. Set **Max trade channel** to `1` and leave Manual mode on.
2. Focus PoE, press `F8` once, and check the line arrived intact in trade chat.
3. Only then raise the channel count and switch to the timer.

## The exe

`PoEChatMacro.exe` is a native WinForms binary built from `src/` with the .NET Framework
compiler that ships with Windows - no PowerShell wrapper, no runtime to install. The
build line is under **Build and test** above.

The manifest requests `requireAdministrator`, so Windows shows a UAC prompt on launch -
that is deliberate: PoE runs at a higher integrity level and drops `SendInput` from a
lower one.

### Look

The UI is drawn by hand in one dark palette whose colours come from the game itself
(the currency tan for digits, the Normal-item grey for text, the Rare yellow for a buyer
waiting on you); every value lives in `src/Theme.cs`. The rules are in `docs/FRONTEND.md`,
the contract in `docs/REDESIGN.md`.

`fonts/` holds IBM Plex Sans (text) and Martian Mono (digits), both OFL, with their
licence texts. They are registered with `AddFontResourceEx(..., FR_PRIVATE)` at startup -
loaded for this process only, nothing is installed into Windows. Keep the `fonts/` folder
next to the exe; without it the app falls back to Segoe UI and Consolas and still runs.
