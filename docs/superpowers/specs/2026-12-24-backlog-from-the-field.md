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

5. **A second way to put text in chat**, for when clipboard paste is refused by
   the game: walk the chat's own sent-message history with the arrow keys.
6. **A name and an icon for the program.** The partner himself put this last:
   only once the features are done and a new look is being drawn.
7. **An hourly price check on the divine/chaos/exalted ratio**, so the program can
   quote a price in whichever currency and judge whether a buyer is worth taking.
   Rejected for now by the owner.

## Open, not from this list

- **Pay rows beside the party portraits.** The owner's standing ask and the work
  in hand. The panel read itself is fine by his own verdict - the counting is not
  the problem. What is missing is the seating: today the amounts live in a
  separate box, and each buyer's amount has to stand next to his own portrait.
