# Backlog from the field (2026-12-24)

Requests from the partner who runs carries with this macro, recorded verbatim in
intent and ranked by the owner. Nothing here is implemented unless a line says so.

The owner's ruling on the list: the hourly currency-ratio price checker is out
("это хуйня ебаная", "точно не сегодня"). The two he wants first are the
full-party paste and the post-boss paste.

## Today (small, the ground is already laid)

> **Done 2026-12-24** - items 1, 2 and 3, in `src\Pastes.cs`,
> `src\Page.SettingsPastes.cs` and a new Settings section called "Pastes";
> the window bind is in Settings -> Typing and window. Suite:
> `tests\PasteWiringTests.cs`. Item 2 ships with an EMPTY trigger list -
> Zarokh's death lines could not be established from any source (see below).
> Item 4 is untouched.

1. **Auto-paste when the party fills.** When the party reaches its full size,
   send the newcomer briefing to party chat. Sent as several messages, one
   sentence each, not one wall - "каждое предложение отдельно так же и паста".
   Text is owner-editable.
2. **Auto-paste after the boss dies.** The boss speaks one of five fixed lines on
   death; the chat log carries them. On any of the five, send the "can come in"
   paste, again sentence by sentence.

   **FOUND 2026-12-24** on poe2db (the owner supplied the page): the group is
   `ZarokhBoss_Death` and it holds SIX lines, not five. RU: "Кто ты такой, чтобы
   бросать вызов судьбе?", "Мне было предначертано иное!", "Невозможно... Мой час
   ещё не настал...", "Последние крупицы моего песка... утекают...", "Пески
   приходят в движение, талжари...", "Из тебя бы вышла достойная Сехема..." (the
   last one is id `_Sorc` - class-conditional, so one kill yields ONE line, not
   all six).

   **EN, VERBATIM** - the owner pasted the page's own table on 2026-12-24, so
   these are exact, GGG's typo included ("forseen", not "foreseen"):

   - `_Random` Ugh... who are you to overthrow your fate?
   - `_2`      Ugh, this is not the future I had forseen!
   - `_3`      This cannot be... it is not my time...
   - `_4`      My sand... runs out...
   - `_5`      The sands shift, Taljari...
   - `_Sorc`   You would have made a worthy {Sekhema}...

   TRIGGERS ARE FRAGMENTS, NOT WHOLE LINES. Two reasons, both from the page:
   one wrong comma in a whole-line trigger never fires (and `forseen` shows how
   easily that happens), and several of Zarokh's lines are spoken by the
   HOURGLASS DECORATION IN A HIDEOUT - group `ZarokhHourglassHideout` repeats
   "The hour grows late.", "Eternity awaits you.", "Time distorts.", "Your fate
   binds you.". A careless fragment would paste the briefing into party chat
   while the owner stands in his hideout. The death group does not overlap the
   hideout group, so the fragments are taken only from it and only where they
   are unique to it: "overthrow your fate", "had forseen", "it is not my time",
   "sand... runs out", "sands shift", "worthy" + "Sekhema". NOT bare "Ugh" -
   `ZarokhBoss_Knockdown` starts with it too ("Ugh... a temporary setback!").

   The RU lines below are still summary-derived; a real kill confirms which
   language the client actually logs. Superseded below:

   **The five lines were not found.** poedb.tw's NPCTextAudio dump for
   "Zarokh, The Temporal" has 88 voice lines in five groups - mirage anomaly,
   mirage rescue, emerge, mirage skills and `ZarokhBoss_Godvoice_Sekhema` - and
   NO death or defeat group at all; `ZarokhBoss_Death` / `Zarokh_Death` match
   nothing. poe2wiki.net is behind bot protection and could not be read. The one
   five-line set he does have is `TimeRewindMTX_*` ("Return to nothing.", "Back
   you flow.", "Return!", "Eternity awaits you.", "Time unwinds.") - tagged as
   cosmetic, so not shipped as a trigger. The lines ARE localised: the RU dump
   names him "Зарок, Вечный" and uses "ё" and an en dash, which is why the
   matcher normalises both. **To finish this: one `Client.txt` from a real kill.**
   Paste his last lines into the box, one a line; the feature is inert until then.
3. **A bind that opens the program's window.** One hotkey raises the panel, with
   the bind itself settable like the others.
4. **A wider trigger vocabulary for the auto-invite**, so the plain cases never
   need the classifier: more Russian and English phrasings, plus wrong-layout
   typing - "го" typed on a latin layout arrives as "uj".

## Later (needs design or measurement first)

5. **Linking an item into chat** - the real link, with the item's NAME and its
   ICON as the game draws them, sent alongside an ordinary written line. The
   gesture is Ctrl+Alt+left-click on the item (GGG's own wording).
6. **(Was a separate item here; it is not one.)** "Name and icon" was recorded
   as "a name and an icon for the program". That was my misreading, corrected by
   the owner on 2026-12-24: it means the ITEM's name and icon in the chat link -
   his words, "она увидит в чате этот предмет, а если точнее его название и
   иконку". Items 5 and 6 are ONE request, cut in half by that misreading.
   The arrow-key history is its MECHANISM, not a separate feature: link the item
   by one click in the first message, then recall that message with the Up arrow
   instead of clicking again. Design: `2026-12-24-item-link-design.md`
   (approved); the mechanism is blocked on five in-game checks, because the
   sent-message history is documented NOWHERE on the public web - two agents
   searched on 2026-12-24 and the only first-party fact is the gesture itself.
   The two unknowns that decide the design: does a re-sent line jump back to the
   top of the history (so a fixed number of Up presses is a moving target), and
   does a recalled link stay LIVE - name, icon, tooltip - or decay to plain text,
   including after the item is moved in the inventory or the client restarts.
7. **An hourly price check on the divine/chaos/exalted ratio**, so the program can
   quote a price in whichever currency and judge whether a buyer is worth taking.
   Rejected for now by the owner.

## Open, not from this list

- **Pay rows beside the party portraits.** The owner's standing ask and the work
  in hand. The panel read itself is fine by his own verdict - the counting is not
  the problem. What is missing is the seating: today the amounts live in a
  separate box, and each buyer's amount has to stand next to his own portrait.
