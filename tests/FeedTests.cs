using System;
using System.Collections.Generic;
using System.Drawing;

namespace PoeChatMacro
{
    // The decision feed (docs/REDESIGN.md section 10). The engine's line stays byte for byte what it was;
    // the feed shows the same decision in columns, its action in Russian, and copies the original line back.
    internal static class FeedTests
    {
        public static void RunAll()
        {
            ActionsReadInRussian();
            TheContextMarkerIsNotShown();
            UnknownWordsAreShownAsTheyAre();
            TheFormattedLineIsUnchanged();
            EntriesRunParallelToLines();
            RowsCarryTheEntryFields();
            GameRowsSayGame();
            TheViewKeepsItsPlace();
            CopyingHandsBackTheLines();
        }

        private static void ActionsReadInRussian()
        {
            TestKit.Suite("Feed: the action column in Russian");

            FeedRow r = FeedList.ShowAction("invite 3/5");
            TestKit.Eq(r.Action, "приглашён", "an invite reads as invited");
            TestKit.Eq(r.Digits, "3/5", "its count rides in the digits");
            TestKit.Eq(r.Tail, null, "and nothing follows them");
            TestKit.Eq(r.Tone, FeedTone.Normal, "an invite is ordinary news");

            r = FeedList.ShowAction("answer ru");
            TestKit.Eq(r.Action, "ответил, ru", "a Russian answer");
            TestKit.Eq(r.Digits, null, "an answer has no digits");
            TestKit.Eq(FeedList.ShowAction("answer en").Action, "ответил, en", "an English answer");

            r = FeedList.ShowAction("needs answer");
            TestKit.Eq(r.Action, "нужен ответ", "a question nobody answered");
            TestKit.Eq(r.Tone, FeedTone.Hi, "is the row that wants a second look");

            r = FeedList.ShowAction("queued");
            TestKit.Eq(r.Action, "в очередь", "a buyer who waits for a slot");
            TestKit.Eq(r.Tone, FeedTone.Normal, "is ordinary news");

            r = FeedList.ShowAction("ignore");
            TestKit.Eq(r.Action, "пропущен", "silence");
            TestKit.Eq(r.Tone, FeedTone.Faint, "is drawn faint");

            r = FeedList.ShowAction("invite 5/5, stop - party full");
            TestKit.Eq(r.Action, "приглашён", "the fifth invite");
            TestKit.Eq(r.Digits, "5/5", "keeps its count next to the word");
            TestKit.Eq(r.Tail, ", стоп: пати полная", "and the stop follows the count");

            r = FeedList.ShowAction("ignore, stop - party full");
            TestKit.Eq(r.Action, "пропущен, стоп: пати полная", "a stop after silence is still shown");
            TestKit.Eq(r.Tone, FeedTone.Normal, "and is not faint: the stop is news");

            r = FeedList.ShowAction("answer ru, invite 2/5");
            TestKit.Eq(r.Action, "ответил, ru, приглашён", "words before the count stay before it");
            TestKit.Eq(r.Digits, "2/5", "the count is still digits");
        }

        private static void TheContextMarkerIsNotShown()
        {
            TestKit.Suite("Feed: the context marker");

            FeedRow r = FeedList.ShowAction("invite 5/5, stop - party full [+2 ctx]");
            TestKit.Eq(r.Action, "приглашён", "the marker does not reach the word");
            TestKit.Eq(r.Digits, "5/5", "nor the digits");
            TestKit.Eq(r.Tail, ", стоп: пати полная", "nor the tail");
            TestKit.Eq(FeedList.ShowAction("answer ru [+1 ctx]").Action, "ответил, ru", "after an answer too");

            TestKit.Eq(DecisionEntry.ContextOf("invite 1/5 [+2 ctx]"), 2, "the entry knows how many whispers were read");
            TestKit.Eq(DecisionEntry.ContextOf("invite 1/5"), 0, "none when there is no marker");
            TestKit.Eq(DecisionEntry.ContextOf("invite 1/5 [+x ctx]"), 0, "something that only looks like one is not one");
            TestKit.Eq(DecisionEntry.WithoutContext("answer ru [+3 ctx]"), "answer ru", "the marker comes off whole");
            TestKit.Eq(DecisionEntry.WithoutContext("answer ru"), "answer ru", "an action without one is left alone");
        }

        private static void UnknownWordsAreShownAsTheyAre()
        {
            TestKit.Suite("Feed: words the mapper does not know");

            FeedRow r = FeedList.ShowAction("something new");
            TestKit.Eq(r.Action, "something new", "an unknown action is shown as it is");
            TestKit.Eq(r.Digits, null, "with no digits made up");
            TestKit.Eq(r.Tone, FeedTone.Normal, "and no tone made up");
            TestKit.Eq(FeedList.ShowAction("invite many/5").Action, "invite many/5", "a malformed invite is not translated");
            TestKit.Eq(FeedList.ShowAction("").Action, "", "an empty action stays empty");

            TestKit.Eq(FeedList.ShowGameAction("stop - the game refused an invite").Action,
                "stop - the game refused an invite", "a game action is the engine's own words");
            TestKit.Eq(FeedList.ShowGameAction("sent: Пати собрана за 1:35").Action,
                "sent: Пати собрана за 1:35", "a Telegram delivery line is shown as it is");
            r = FeedList.ShowGameAction("4 in the party");
            TestKit.Eq(r.Action, "в пати", "the screen's count reads as in the party");
            TestKit.Eq(r.Digits, "4", "with the count as digits");
        }

        // The feed must not cost the file or the tests a single byte.
        private static void TheFormattedLineIsUnchanged()
        {
            TestKit.Suite("Feed: the formatted line is unchanged");

            DecisionLog log = new DecisionLog();
            string line = log.Add(new DateTime(2026, 12, 18, 14, 37, 12), 1.3, true, false,
                "BUY", "Tovar__", "го", "invite 3/5");
            TestKit.Eq(line,
                "14:37:12   --   1.3s  gw  BUY             Tovar__   \"го\"                 -> invite 3/5",
                "Add still returns the same line, column for column");
            TestKit.Eq(log.Lines[0], line, "and keeps it in Lines");
            TestKit.Eq(log.Entries[0].Line, line, "the entry holds that very line");

            string ctx = log.Add(new DateTime(2026, 12, 18, 14, 37, 40), -1.0, false, false,
                "BUY", "Buyer7", "+", "invite 5/5, stop - party full [+2 ctx]");
            TestKit.Ok(ctx.EndsWith("-> invite 5/5, stop - party full [+2 ctx]"),
                "the marker stays in the line and the file");
            TestKit.Eq(log.Text, line + "\r\n" + ctx, "Text is the lines, as before");
        }

        private static void EntriesRunParallelToLines()
        {
            TestKit.Suite("Feed: entries run parallel to lines");

            DecisionLog log = new DecisionLog();
            DateTime t = new DateTime(2026, 12, 18, 14, 0, 0);
            for (int i = 0; i < 250; i++)
                log.Add(t.AddSeconds(i), 1.0, true, false, "BUY", "p" + i, "+", "invite 1/5");

            string[] lines = log.Lines;
            DecisionEntry[] entries = log.Entries;
            TestKit.Eq(entries.Length, DecisionLog.MaxEntries, "the entries stop at the same cap");
            TestKit.Eq(entries.Length, lines.Length, "one entry per line");
            bool same = true;
            for (int i = 0; i < lines.Length; i++) same &= entries[i].Line == lines[i];
            TestKit.Ok(same, "entry i is line i, all the way down");
            TestKit.Eq(entries[0].Name, "p50", "the oldest kept entry is the 51st written");

            log.Clear();
            TestKit.Eq(log.Entries.Length, 0, "Clear empties the entries with the lines");

            DecisionLog gaps = new DecisionLog();
            gaps.Add(new DateTime(2026, 12, 18, 13, 59, 50), 1.0, true, false, "BUY", "a", "+", "invite 1/5");
            gaps.Add(new DateTime(2026, 12, 18, 14, 0, 12), 0.9, false, true, "BUY", "b", "+", "invite 2/5");
            DecisionEntry[] g = gaps.Entries;
            TestKit.Ok(g[0].GapSec < 0, "the first decision has no gap");
            TestKit.Eq(g[1].GapSec, 22.0, "the second keeps the gap the line shows");
            TestKit.Eq(g[1].TookSec, 0.9, "and how long the classifier took");
            TestKit.Ok(!g[1].Gateway && g[1].Failed, "and who decided, and that the gateway failed");
        }

        private static void RowsCarryTheEntryFields()
        {
            TestKit.Suite("Feed: rows carry the entry's fields");

            DecisionLog log = new DecisionLog();
            string line = log.Add(new DateTime(2026, 12, 18, 21, 2, 41), 0.9, true, false,
                "QUESTION:LEVEL", "Quester", "can i\r\npay after?", "needs answer");
            List<FeedRow> rows = FeedList.FromDecisions(log);
            TestKit.Eq(rows.Count, 1, "one row per decision");
            FeedRow r = rows[0];
            TestKit.Eq(r.Time, "21:02:41", "the time is HH:mm:ss");
            TestKit.Eq(r.Who, "Quester", "who wrote");
            TestKit.Ok(!r.Game, "a whisper is not a game row");
            TestKit.Eq(r.Said, "«can i pay after?»", "the whisper, on one line, in guillemets");
            TestKit.Eq(r.Action, "нужен ответ", "what was done, in Russian");
            TestKit.Eq(r.Tone, FeedTone.Hi, "with its tone");
            TestKit.Eq(r.Raw, line, "and the original line for copying");

            TestKit.Eq(FeedList.FromDecisions(null).Count, 0, "no log, no rows");
            TestKit.Eq(FeedList.FromDecisions(new DecisionLog()).Count, 0, "an empty log, no rows");
        }

        private static void GameRowsSayGame()
        {
            TestKit.Suite("Feed: game rows");

            DecisionLog log = new DecisionLog();
            log.Add(new DateTime(2026, 12, 18, 21, 4, 20), -1.0, false, false, "GAME", "", "screen", "3 in the party");
            log.Add(new DateTime(2026, 12, 18, 21, 4, 25), -1.0, false, false, "GAME", "", "telegram", "sent: x");
            log.Add(new DateTime(2026, 12, 18, 21, 4, 30), -1.0, false, false, "GAME", "", "invite-back", "позвал в ответ (#1)");
            List<FeedRow> rows = FeedList.FromDecisions(log);

            TestKit.Eq(rows[0].Who, "игра", "a game event says game, not a player");
            TestKit.Ok(rows[0].Game, "and is marked as one");
            TestKit.Eq(rows[0].Said, "экран", "the screen reads as screen");
            TestKit.Eq(rows[0].Action, "в пати", "its reading");
            TestKit.Eq(rows[0].Digits, "3", "and its count");
            TestKit.Eq(rows[1].Said, "telegram", "every other source keeps the engine's word");
            TestKit.Eq(rows[1].Action, "sent: x", "and its action");
            TestKit.Eq(rows[2].Said, "invite-back", "invite-back too");
            TestKit.Ok(log.Entries[0].Game, "the entry knows it is a game row");
        }

        private static List<FeedRow> Numbered(int from, int count)
        {
            var list = new List<FeedRow>();
            for (int i = from; i < from + count; i++)
                list.Add(new FeedRow { Time = "21:00:00", Who = "p" + i, Said = "«+»", Action = "приглашён", Raw = "line " + i });
            return list;
        }

        // He reads an older row while whispers keep coming: the row must stay where his eyes are.
        private static void TheViewKeepsItsPlace()
        {
            TestKit.Suite("Feed: the view keeps its place");

            FeedList feed = new FeedList { Size = new Size(528, 9 * 18 + 12) };
            TestKit.Eq(feed.VisibleRows, 9, "the pane shows nine rows");

            int followChanged = 0;
            feed.FollowChanged += delegate { followChanged++; };
            feed.SetRows(Numbered(0, 20));
            TestKit.Eq(feed.FirstVisible, 11, "Follow shows the newest nine");

            feed.ScrollRows(-FeedList.WheelRows);
            TestKit.Ok(!feed.Follow, "scrolling up turns Follow off");
            TestKit.Eq(followChanged, 1, "and says so once");
            TestKit.Eq(feed.FirstVisible, 8, "one notch is three rows");

            feed.SelectRows(9, 9);
            List<FeedRow> next = Numbered(1, 20);    // the oldest dropped at the cap, one new row came
            TestKit.Eq(FeedList.ShiftOf(Numbered(0, 20), next), 1, "one row dropped off the front");
            feed.SetRows(next);
            TestKit.Eq(feed.FirstVisible, 7, "the same decisions stay in view");
            TestKit.Eq(feed.SelectionFirst, 8, "the selection stays on the same decision");
            TestKit.Eq(feed.SelectedText(), "line 9", "which is still the one he picked");

            feed.SetFollow(true);
            TestKit.Eq(feed.FirstVisible, 11, "ticking Auto-scroll again jumps to the newest");
            TestKit.Eq(followChanged, 1, "without echoing back to the check box");

            TestKit.Eq(FeedList.ShiftOf(Numbered(0, 5), Numbered(100, 5)), -1, "a different list is not a continuation");
            feed.SetRows(Numbered(100, 5));
            TestKit.Eq(feed.SelectionFirst, -1, "and drops the selection");
            TestKit.Eq(feed.FirstVisible, 0, "five rows fit, nothing to scroll");
            feed.ScrollRows(-3);
            TestKit.Eq(followChanged, 1, "nothing to scroll does not turn Follow off");
        }

        // Ctrl+C and the double-click hand back the original lines; the clipboard itself is not touched here.
        private static void CopyingHandsBackTheLines()
        {
            TestKit.Suite("Feed: copying hands back the lines");

            FeedList feed = new FeedList { Size = new Size(528, 9 * 18 + 12) };
            feed.SetRows(Numbered(0, 4));
            TestKit.Eq(feed.SelectedText(), "", "nothing selected, nothing to copy");
            feed.SelectRows(3, 1);
            TestKit.Eq(feed.SelectedText(), "line 1\r\nline 2\r\nline 3", "a range copies oldest first, one line each");
            feed.SelectRows(2, 2);
            TestKit.Eq(feed.SelectedText(), "line 2", "one row copies one line");
            TestKit.Eq(feed.RowAt(new Point(100, FeedList.PadTop + 18 + 5)), 1, "a click lands on the row under it");
            TestKit.Eq(feed.RowAt(new Point(100, FeedList.PadTop + 5 * 18)), -1, "below the last row is no row");
        }
    }
}
