# Custom vocabulary and per-person context — design

**Date:** 2026-12-18
**Status:** approved in conversation ("давай кастомные темы", "ключевые слова
для инвайта", "хочу контекстное окно с одним человеком")

## Intent

Three asks, one change. Today the classifier's whole vocabulary is compiled
in: six question topics as an `enum`, and the buy / junk / thanks word lists
as `static readonly string[]`. Every time reality disagrees with it — the
measured "место" miss — the owner has to wait for a new build. He wants to
edit it himself. And he wants a person's messages read together, not as
three unrelated requests.

## Goals

1. Question topics are data: add, rename, delete, edit keywords and both
   answers, no rebuild.
2. The word lists are data too, editable the same way, so a missing case
   form is a thirty-second fix.
3. A whisper is classified with that person's recent whispers as context.

## Non-goals

- Per-topic model behaviour, regular expressions, or any matching language
  beyond "contains this substring". He thinks in words and case forms.
- Context across runs or restarts. The window is minutes wide.
- Editing the engine's rules (slot cap, answer rate): those stay fixed.

## Anti-goals

- A vocabulary edit must never be able to make the program *say* something
  he did not type. Keywords choose which of his own answers is sent; they
  never become message text.
- An empty or broken vocabulary must not silence the program: it falls back
  to the shipped defaults rather than classifying everything as junk.

## Constraints

- C# 5, .NET Framework 4.x, in-box `csc.exe`, no third-party libraries.
- `DataContractJsonSerializer` does not run field initialisers, so every new
  member loads as null from an old profile and must be repaired on load.
- Existing profiles carry `AnswerRu` / `AnswerEn` as arrays indexed by the
  old `Topic` enum. His friend is running one. They must keep working.

## Approaches considered

1. **Keep the enum, add a "custom" slot or two.** Smallest change, and it
   caps him at a number I picked. Rejected: the whole point is that I keep
   guessing wrong about his words.
2. **A matching language (regex, prefixes, weights).** More expressive and
   much easier to get silently wrong; a bad regex is a dead classifier he
   cannot debug. Rejected.
3. **Topics and word lists as plain data in the profile, substring match,
   edited in a dialog.** Chosen. Same matching rule he already relies on,
   nothing new to learn, and a broken entry costs one line.

## The shape

`Vocabulary` (new, in `Classifier.cs`): `Buy`, `Junk`, `Thanks` word lists
and a list of `TopicDef { Id, Words, Ru, En }`. `Vocabulary.Default()` is
today's compiled-in content, verbatim, so behaviour is unchanged until he
edits something.

`Verdict.Topic` becomes a `string` id instead of an enum value. `""` is no
topic; `"other"` is the bucket that asks him for an answer. The model prompt
lists the ids from the vocabulary, so a new topic teaches the model without
a rebuild.

**Migration:** a profile with no vocabulary gets the default one, and its
`AnswerRu` / `AnswerEn` arrays are copied onto the matching default topics
by position. His friend's answers survive the upgrade.

**Context window:** the engine keeps, per name, the last `ContextMessages`
whispers seen within `ContextMinutes`. Both classifiers get them:

- the model as a short transcript before the message being judged, so three
  fragments read as one thought;
- the word list only when the message *on its own* matched nothing. Then it
  re-reads the person's recent messages joined together. It can only turn
  silence into an action — a message that matched junk stays junk.

## Left to the builder

Dialog layout, how rows are rebuilt when the topic list changes, and where
the editor button sits.
