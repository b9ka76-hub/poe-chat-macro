using System;
using System.Globalization;
using System.IO;

namespace PoeChatMacro
{
    // The party ledger: who owes what, what has been paid, and a state the
    // program can always defend. No window, no typing, no screen - the rows
    // and the file only. Every name in here is invented.
    internal static class LedgerTests
    {
        private static readonly DateTime T0 = new DateTime(2026, 12, 23, 18, 0, 0, DateTimeKind.Utc);

        public static void RunAll()
        {
            Rows();
            Duplicates();
            Membership();
            Payments();
            TradedIsNotPaidInFull();
            Stickiness();
            Attribution();
            Rounds();
            Closing();
            Handover();
            FileRoundTrip();
            FileHostile();
            FileIsWrittenWholeOrNotAtAll();
        }

        private static Ledger Three()
        {
            Ledger l = Ledger.Begin("k7", T0);
            l = l.WithInvite("Astramira", 3, JoinWay.Engine, T0);
            l = l.WithInvite("Berenkar", 4, JoinWay.Haggle, T0.AddSeconds(30));
            l = l.WithInvite("Corvethil", 3, JoinWay.InviteBack, T0.AddSeconds(60));
            return l;
        }

        // ------------------------------------------------------------ rows

        private static void Rows()
        {
            TestKit.Suite("Ledger: a row per invite");

            Ledger l = Three();
            TestKit.Eq(l.Count, 3, "three invites, three rows");
            TestKit.Eq(l.Id, "k7", "the ledger carries its short id");
            TestKit.Eq(l.Round, 1, "collection starts on round one");

            LedgerRow r = l.Row("Berenkar");
            TestKit.Eq(r.Price, 4, "the haggled price is the one the player named");
            TestKit.Eq(r.Paid, 0, "nothing paid at the invite");
            TestKit.Eq(r.State, PayState.Invited, "a fresh row is invited");
            TestKit.Eq(r.Way, JoinWay.Haggle, "how the player got in is kept");
            TestKit.Eq(r.InvitedAt, T0.AddSeconds(30), "the time of the invite is kept");
            TestKit.Ok(!r.Complete, "an unpaid row is not complete");

            TestKit.Ok(l.Row("astramira") != null, "names are matched case-insensitively");
            TestKit.Ok(l.Row("  Astramira ") != null, "surrounding spaces do not hide a row");
            TestKit.Ok(l.Row("Dornavel") == null, "an unknown name has no row");
            TestKit.Eq(l.Rows()[0].Name, "Astramira", "rows keep the order they were invited in");
            TestKit.Eq(l.Rows()[2].Name, "Corvethil", "the last invite is last");

            // A row the program cannot defend is never made.
            TestKit.Eq(Ledger.Begin("k8", T0).WithInvite(null, 3, JoinWay.Engine, T0).Count, 0,
                "no name, no row");
            TestKit.Eq(Ledger.Begin("k8", T0).WithInvite("   ", 3, JoinWay.Engine, T0).Count, 0,
                "a blank name makes no row");
            TestKit.Eq(Ledger.Begin("k8", T0).WithInvite("Bad\tName", 3, JoinWay.Engine, T0).Count, 0,
                "a name with a tab makes no row: the file is tab separated");
            TestKit.Eq(Ledger.Begin("k8", T0).WithInvite("Astramira", -1, JoinWay.Engine, T0).Count, 0,
                "a negative price makes no row");

            // A price of 0 is a caller's bug, not a free invite: Complete needs
            // price > 0, so such a row could never leave the queue and would
            // reach the debtors file owing nothing. It must not be made at all.
            TestKit.Ok(LedgerRow.Make("Astramira", 0, JoinWay.Engine, T0) == null,
                "a price of 0 makes no row");
            Ledger free = Ledger.Begin("k8", T0).WithInvite("Astramira", 0, JoinWay.Engine, T0);
            TestKit.Eq(free.Count, 0, "and no invite of one lands in the ledger");
            TestKit.Eq(free.Incomplete().Length, 0, "so nothing sits in the queue for ever");
            TestKit.Eq(free.Debtors().Length, 0, "and nobody reaches the debtors owing 0");
            TestKit.Ok(LedgerRow.Make("Astramira", 1, JoinWay.Engine, T0) != null,
                "one divine is the smallest price a row can hold");
        }

        private static void Duplicates()
        {
            TestKit.Suite("Ledger: one row per player");

            Ledger l = Three();
            Ledger again = l.WithInvite("ASTRAMIRA", 9, JoinWay.Hand, T0.AddMinutes(5));
            TestKit.Eq(again.Count, 3, "a second invite of the same player adds no row");
            TestKit.Eq(again.Row("Astramira").Price, 3, "and does not move the price");
            TestKit.Ok(ReferenceEquals(l, again), "nothing changed, so the ledger is not rebuilt");

            // The ledger it was built from is untouched by every edit.
            Ledger paid = l.WithPayment("Astramira", 3);
            TestKit.Eq(l.Row("Astramira").Paid, 0, "the old ledger still reads zero paid");
            TestKit.Eq(paid.Row("Astramira").Paid, 3, "the new one carries the payment");
        }

        private static void Membership()
        {
            TestKit.Suite("Ledger: in the party, out of the zone, back again");

            Ledger l = Three().WithJoined("Astramira", T0.AddMinutes(1));
            TestKit.Eq(l.Row("Astramira").State, PayState.InParty, "a join puts the row in the party");

            Ledger gone = l.WithLeft("Astramira", T0.AddMinutes(2));
            TestKit.Eq(gone.Row("Astramira").State, PayState.LeftArea, "leaving the area shows on the row");
            TestKit.Ok(!gone.Row("Astramira").Complete, "leaving is not paying");
            TestKit.Eq(gone.Incomplete().Length, 3, "a player who left stays in the queue");

            Ledger back = gone.WithJoined("Astramira", T0.AddMinutes(3));
            TestKit.Eq(back.Row("Astramira").State, PayState.InParty, "and comes back on a join");

            Ledger done = Three().WithPayment("Astramira", 3).WithLeft("Astramira", T0.AddMinutes(2));
            TestKit.Eq(done.Row("Astramira").State, PayState.Paid,
                "a paid row is not dragged back by a leave");

            TestKit.Eq(l.WithJoined("Dornavel", T0).Count, 3,
                "a stranger joining the area gets no row");
        }

        // -------------------------------------------------------- payments

        private static void Payments()
        {
            TestKit.Suite("Ledger: what has been paid");

            Ledger l = Three();

            Ledger part = l.WithPayment("Berenkar", 2);
            TestKit.Eq(part.Row("Berenkar").Paid, 2, "part of the price is credited");
            TestKit.Eq(part.Row("Berenkar").State, PayState.Underpaid, "and the row says underpaid");
            TestKit.Ok(!part.Row("Berenkar").Complete, "an underpaid row is not complete");

            Ledger rest = part.WithPayment("Berenkar", 2);
            TestKit.Eq(rest.Row("Berenkar").Paid, 4, "a second trade adds to the first");
            TestKit.Eq(rest.Row("Berenkar").State, PayState.Paid, "paid in full");
            TestKit.Ok(rest.Row("Berenkar").Complete, "and the row is complete");

            Ledger over = l.WithPayment("Astramira", 5);
            TestKit.Eq(over.Row("Astramira").Paid, 5, "more than the price is kept as it was given");
            TestKit.Eq(over.Row("Astramira").State, PayState.Paid, "and still counts as paid");

            TestKit.Ok(ReferenceEquals(l, l.WithPayment("Astramira", 0)),
                "nothing offered, nothing credited");
            TestKit.Ok(ReferenceEquals(l, l.WithPayment("Astramira", -3)),
                "a negative payment is refused");

            // Stage 1 cannot read the amount: the trade is marked, not counted.
            Ledger traded = l.WithTraded("Corvethil");
            TestKit.Eq(traded.Row("Corvethil").State, PayState.Traded, "a trade with no amount read");
            TestKit.Eq(traded.Row("Corvethil").Paid, 0, "and no divines invented for it");
            TestKit.Ok(traded.Row("Corvethil").Complete, "it still completes the row");
        }

        // A trade mark on a row that has ALREADY part-paid. The owner's answer
        // (2026-12-23, on record in handoff\STATE.md and in the overlay notes):
        // the two facts are separate. He is never sent another trade - that part
        // stays - but his row keeps saying what it is, «2/4 недоплатил» and not a
        // tick, it stays in the debtors file with the 2 div he still owes, and
        // the sum is never invented. Before this, the mark settled the row: the
        // panel showed «✓ трейд», the row left Incomplete() and the 2 div never
        // reached debtors.txt.
        private static void TradedIsNotPaidInFull()
        {
            TestKit.Suite("Ledger: a trade mark does not settle an underpaid row");

            Ledger part = Three().WithJoined("Berenkar", T0.AddMinutes(1)).WithPayment("Berenkar", 2);
            Ledger traded = part.WithTraded("Berenkar");
            LedgerRow r = traded.Row("Berenkar");

            TestKit.Eq(r.Paid, 2, "the sum that was read is the sum that stands");
            TestKit.Eq(r.Price, 4, "against the price he was invited at");
            TestKit.Eq(r.State, PayState.Underpaid, "the row still says underpaid, not traded");
            TestKit.Ok(!r.Complete, "2 of 4 is not paid in full");
            TestKit.Eq(PayPanelModel.StateText(new PayRowView(r.Name, r.Price, r.Paid, r.State)),
                "2/4 недоплатил", "and the panel says it in his own words");

            TestKit.Eq(traded.Debtors().Length, 1, "he is the one debtor of this ledger");
            TestKit.Eq(traded.Debtors()[0].Name, "Berenkar", "by name");
            TestKit.Eq(traded.Debtors()[0].Left, 2, "owing the 2 div that never came");

            // ...and the half that stays: he is never sent another trade.
            TestKit.Ok(r.TradeDone, "the trade itself is on record");
            TestKit.Ok(r.AsksNothingMore, "so nothing more is ASKED of him");
            LedgerRow[] ask = traded.ToAsk();
            for (int i = 0; i < ask.Length; i++)
                TestKit.Ok(ask[i].Name != "Berenkar", "and he is not in the queue of who to ask");
            TestKit.Eq(ask.Length, 2, "the two who have not traded still are");
            TestKit.Eq(traded.Incomplete().Length, 3, "while the ledger still knows he owes");

            // A round can still end: Finished asks who is left to ASK, not who
            // is left owing, or a traded-and-short row would hold collection
            // open for ever on a player nobody may ask again.
            Ledger shortOne = Ledger.Begin("k6", T0)
                .WithInvite("Dornavel", 4, JoinWay.Engine, T0)
                .WithJoined("Dornavel", T0.AddMinutes(1))
                .WithPayment("Dornavel", 2)
                .WithTraded("Dornavel");
            TestKit.Ok(shortOne.Finished, "nobody left to ask, so the round is over");
            TestKit.Eq(shortOne.Incomplete().Length, 1, "though the 2 div are still owed");
            TestKit.Eq(shortOne.Debtors().Length, 1, "and he closes the ledger as a debtor");

            // The mark survives a restart, or the collector would send him the
            // second trade request the moment the program came back.
            string dir = Temp();
            try
            {
                TestKit.Ok(Ledger.Save(dir, traded), "the ledger saves");
                Ledger back = Ledger.Load(dir);
                TestKit.Ok(back != null, "and loads");
                TestKit.Ok(back.Row("Berenkar").TradeDone, "with the trade mark kept");
                TestKit.Eq(back.Row("Berenkar").State, PayState.Underpaid, "and the state it had");
                TestKit.Eq(back.Debtors().Length, 1, "still one debtor after a restart");
            }
            finally { try { Directory.Delete(dir, true); } catch (Exception) { } }

            // Paying the rest afterwards still closes it properly.
            Ledger rest = traded.WithPayment("Berenkar", 2);
            TestKit.Eq(rest.Row("Berenkar").State, PayState.Paid, "the last 2 div pay it off");
            TestKit.Ok(rest.Row("Berenkar").Complete, "and the row is complete");
            TestKit.Eq(rest.Debtors().Length, 0, "with nobody left owing anything");

            // A row with nothing read on it is the stage-1 case and is unchanged:
            // the program could not read the amount, so it says «✓ трейд» and
            // never accuses him of a debt it cannot defend.
            Ledger blind = Three().WithJoined("Corvethil", T0.AddMinutes(1)).WithTraded("Corvethil");
            TestKit.Eq(blind.Row("Corvethil").State, PayState.Traded, "nothing read, nothing claimed");
            TestKit.Eq(blind.Row("Corvethil").Paid, 0, "and no divines invented");
            TestKit.Ok(blind.Row("Corvethil").Complete, "it still settles the row");
            TestKit.Eq(blind.Debtors().Length, 0, "and makes no debtor");

            // A row that paid in full keeps its own sum on the panel: a trade
            // mark on top of it must not hide «✓ 4/4» behind «✓ трейд».
            Ledger full = Three().WithPayment("Berenkar", 4).WithTraded("Berenkar");
            TestKit.Eq(full.Row("Berenkar").State, PayState.Paid, "a paid row keeps saying paid");
        }

        // Completion is sticky. Every check here fails if the guard in
        // Ledger.Replace (or the one in LedgerRow.WithPayment) is taken out:
        // a player who has paid being asked again is the wrong-player class of
        // bug the design's anti-goals name.
        private static void Stickiness()
        {
            TestKit.Suite("Ledger: a complete row is never re-opened");

            Ledger traded = Three().WithTraded("Corvethil");

            // A trade window opening on a row already settled by trade.
            Ledger open = traded.WithTradeOpen("Corvethil");
            TestKit.Eq(open.Row("Corvethil").State, PayState.Traded,
                "a trade window does not re-open a row settled by trade");
            TestKit.Ok(open.Row("Corvethil").Complete, "it keeps its trade mark");
            TestKit.Eq(open.Incomplete().Length, 2, "and stays out of the queue");
            TestKit.Ok(ReferenceEquals(traded, open), "nothing changed, so the ledger is not rebuilt");

            Ledger paid = Three().WithPayment("Astramira", 3);
            TestKit.Eq(paid.WithTradeOpen("Astramira").Row("Astramira").State, PayState.Paid,
                "nor a row that paid in full");
            TestKit.Eq(paid.WithQueued("Astramira").Row("Astramira").State, PayState.Paid,
                "a new round does not queue a paid row");
            TestKit.Eq(paid.WithRequestSent("Astramira", T0.AddMinutes(5)).Row("Astramira").Attempts, 0,
                "and no trade request is counted against it");

            // A part payment landing on a traded row: the sum is recorded, the
            // trade mark survives, the row does not go back into the queue.
            Ledger late = traded.WithPayment("Corvethil", 1);
            TestKit.Eq(late.Row("Corvethil").Paid, 1, "a late divine on a traded row is recorded");
            TestKit.Eq(late.Row("Corvethil").State, PayState.Traded, "the trade mark survives it");
            TestKit.Ok(late.Row("Corvethil").Complete, "so the row is still complete");
            TestKit.Eq(late.Debtors().Length, 0,
                "and nobody is a debtor: he traded, and the other two never came");

            // Over-payment on a paid row keeps Paid, not Underpaid.
            Ledger more = paid.WithPayment("Astramira", 1);
            TestKit.Eq(more.Row("Astramira").Paid, 4, "more divines are still added to the sum");
            TestKit.Eq(more.Row("Astramira").State, PayState.Paid, "and the row stays paid");
        }

        private static void Attribution()
        {
            TestKit.Suite("Ledger: a payment never lands on the wrong row");

            Ledger l = Three();
            Ledger miss = l.WithPayment("Dornavel", 4);
            TestKit.Ok(ReferenceEquals(l, miss), "a payment from an unknown name creates nothing");
            TestKit.Eq(miss.Count, 3, "and credits nobody");
            for (int i = 0; i < miss.Rows().Length; i++)
                TestKit.Eq(miss.Rows()[i].Paid, 0, "row " + i + " untouched by the stray payment");

            TestKit.Ok(ReferenceEquals(l, l.WithTraded("Dornavel")),
                "a trade with an unknown name marks nothing");

            // Only the addressed row moves.
            Ledger one = l.WithPayment("Berenkar", 4);
            TestKit.Eq(one.Row("Astramira").Paid, 0, "the row above is untouched");
            TestKit.Eq(one.Row("Corvethil").Paid, 0, "the row below is untouched");

            // Requests: the attempt count is what the rounds are judged on.
            Ledger asked = l.WithRequestSent("Astramira", T0.AddMinutes(1));
            TestKit.Eq(asked.Row("Astramira").State, PayState.RequestSent, "the row shows the request");
            TestKit.Eq(asked.Row("Astramira").Attempts, 1, "and counts it");
            TestKit.Eq(asked.WithRequestSent("Astramira", T0.AddMinutes(2)).Row("Astramira").Attempts, 2,
                "a second request counts again");
            TestKit.Eq(asked.WithNoAnswer("Astramira").Row("Astramira").State, PayState.NoAnswer,
                "no answer is a state, not a guess");
            TestKit.Ok(!asked.WithNoAnswer("Astramira").Row("Astramira").Complete,
                "no answer never completes a row");
        }

        private static void Rounds()
        {
            TestKit.Suite("Ledger: rounds and the queue");

            Ledger l = Three().WithPayment("Astramira", 3);
            TestKit.Eq(l.Incomplete().Length, 2, "a paid row leaves the queue");
            TestKit.Eq(l.Incomplete()[0].Name, "Berenkar", "the queue keeps the invite order");
            TestKit.Ok(!l.Finished, "two rows still owe");

            Ledger next = l.WithRound(2);
            TestKit.Eq(next.Round, 2, "the round the ledger is on");
            TestKit.Eq(next.Id, l.Id, "a new round is the same ledger");

            Ledger all = l.WithPayment("Berenkar", 4).WithTraded("Corvethil");
            TestKit.Eq(all.Incomplete().Length, 0, "nobody left to ask");
            TestKit.Ok(all.Finished, "and the ledger is finished");
            TestKit.Eq(Ledger.Begin("k9", T0).Incomplete().Length, 0, "an empty ledger has no queue");
            TestKit.Ok(!Ledger.Begin("k9", T0).Finished, "but an empty ledger is not a finished one");
        }

        private static void Closing()
        {
            TestKit.Suite("Ledger: closing writes the debtors");

            Ledger l = Three().WithPayment("Astramira", 3).WithPayment("Berenkar", 2);
            LedgerRow[] owing = l.Debtors();
            TestKit.Eq(owing.Length, 1, "the paid row is not a debtor");
            TestKit.Eq(owing[0].Name, "Berenkar", "the underpaid row is");
            TestKit.Eq(owing[0].Paid, 2, "with what it did pay");

            // A man who was invited and never came owes nothing: the program
            // stops inviting him and that is all (the owner's answer,
            // 2026-12-23). Corvethil above has the invite and nothing else.
            TestKit.Eq(l.Row("Corvethil").State, PayState.Invited, "he never answered the invite");
            TestKit.Ok(l.Row("Corvethil").NeverCame, "so the row says he never came");
            for (int i = 0; i < owing.Length; i++)
                TestKit.Ok(owing[i].Name != "Corvethil", "and he is not written to the debtors file");

            // Once he has been seen in the party, an unpaid round IS a debt.
            LedgerRow[] joined = l.WithJoined("Corvethil", T0.AddMinutes(2)).Debtors();
            TestKit.Eq(joined.Length, 2, "a player who came and paid nothing is a debtor");
            TestKit.Eq(joined[1].Name, "Corvethil", "and it is him");
            // Leaving the zone after joining does not take the debt away either.
            TestKit.Eq(l.WithJoined("Corvethil", T0.AddMinutes(2))
                        .WithLeft("Corvethil", T0.AddMinutes(3)).Debtors().Length, 2,
                "nor does walking out after he was seen");

            TestKit.Eq(Ledger.Begin("k7", T0).Debtors().Length, 0, "an empty ledger owes nothing");

            // Age is a fact the ledger can state; what to do with it is wiring.
            TestKit.Ok(l.MinutesOld(T0.AddMinutes(61)) > Ledger.StaleMinutes, "an hour old is stale");
            TestKit.Ok(l.MinutesOld(T0.AddMinutes(10)) < Ledger.StaleMinutes, "ten minutes is not");
            TestKit.Eq(l.MinutesOld(T0.AddMinutes(-5)), 0, "a clock that went backwards reads zero");
        }

        private static void Handover()
        {
            TestKit.Suite("Ledger: a handed-over ledger makes no debtors");

            Ledger l = Three().WithPayment("Astramira", 3).WithHandover();
            TestKit.Ok(l.IsHandedOver, "the ledger knows it was handed to a runner");
            TestKit.Eq(l.Debtors().Length, 0,
                "collection is the runner's now: unknown is not 'did not pay'");
            TestKit.Eq(l.Count, 3, "the rows are still there to be shown and archived");
            TestKit.Eq(l.Id, "k7", "the short id is what a result line is matched on");

            TestKit.Ok(!Ledger.MakeId(T0).Equals(Ledger.MakeId(T0.AddMinutes(7))),
                "two ledgers of one evening do not share an id");
            TestKit.Eq(Ledger.MakeId(T0).Length, 2, "the id is short enough for a chat line");

            // The id is the minute's, so two ledgers begun inside ONE minute
            // used to share it - a handover archiving and the next round's first
            // invite, which his after-handover timer allows at 0 minutes
            // (review 45, 2026-12-23: T0, +30 s and +59 s all gave the same two
            // characters). A caller that still holds an open id says so.
            string open = Ledger.MakeId(T0);
            TestKit.Eq(Ledger.MakeId(T0.AddSeconds(59)), open, "the plain id is still the minute's");
            TestKit.Ok(Ledger.MakeId(T0.AddSeconds(30), open) != open,
                "a second ledger of the same minute does not take the open one's id");
            TestKit.Eq(Ledger.MakeId(T0.AddSeconds(30), open).Length, 2, "and is still two characters");
            TestKit.Eq(Ledger.MakeId(T0, "zz"), open, "an id that does not collide is left alone");
            TestKit.Eq(Ledger.MakeId(T0, null), open, "nothing to avoid, nothing to change");
            TestKit.Eq(Ledger.MakeId(T0, open.ToUpperInvariant()), Ledger.MakeId(T0.AddSeconds(30), open),
                "case does not hide a collision");
            Ledger next = Ledger.Begin(Ledger.MakeId(T0.AddSeconds(30), open), T0.AddSeconds(30));
            TestKit.Ok(next.Id != open, "so the next round's ledger carries an id of its own");
        }

        // ------------------------------------------------------------ file

        private static string Temp()
        {
            return Path.Combine(Path.GetTempPath(), "poe-ledger-" + Guid.NewGuid().ToString("N"));
        }

        private static void FileRoundTrip()
        {
            TestKit.Suite("Ledger: it survives a restart");

            string dir = Temp();
            try
            {
                Ledger l = Three()
                    .WithJoined("Astramira", T0.AddMinutes(1))
                    .WithRequestSent("Berenkar", T0.AddMinutes(2))
                    .WithPayment("Berenkar", 2)
                    .WithTraded("Corvethil")
                    .WithRound(2);

                TestKit.Ok(Ledger.Save(dir, l), "the ledger is written beside the journal");
                TestKit.Ok(File.Exists(Ledger.FileFor(dir)), "to its own file");
                TestKit.Ok(!Ledger.FileFor(dir).EndsWith(".json"), "not the settings file");

                Ledger back = Ledger.Load(dir);
                TestKit.Ok(back != null, "and read back");
                TestKit.Eq(back.Id, "k7", "same id");
                TestKit.Eq(back.Round, 2, "same round");
                TestKit.Eq(back.Started, l.Started, "same start time");
                TestKit.Eq(back.Count, 3, "same rows");
                TestKit.Eq(back.Rows()[0].Name, "Astramira", "in the same order");
                TestKit.Eq(back.Row("Astramira").State, PayState.InParty, "states kept");
                TestKit.Eq(back.Row("Berenkar").Paid, 2, "paid kept");
                TestKit.Eq(back.Row("Berenkar").Price, 4, "price kept");
                TestKit.Eq(back.Row("Berenkar").Attempts, 1, "attempts kept");
                TestKit.Eq(back.Row("Berenkar").State, PayState.Underpaid, "underpaid kept");
                TestKit.Eq(back.Row("Corvethil").Way, JoinWay.InviteBack, "how they got in is kept");
                TestKit.Eq(back.Row("Corvethil").InvitedAt, l.Row("Corvethil").InvitedAt,
                    "the invite time round-trips to the millisecond");
                TestKit.Ok(back.Row("Corvethil").Complete, "and the finished row is still finished");

                Ledger ho = Ledger.Load(dir) == null ? null : l.WithHandover();
                TestKit.Ok(Ledger.Save(dir, ho), "a handed-over ledger saves");
                TestKit.Ok(Ledger.Load(dir).IsHandedOver, "and reads back handed over");

                // Saving again replaces, never appends.
                Ledger small = Ledger.Begin("m3", T0).WithInvite("Dornavel", 3, JoinWay.Hand, T0);
                Ledger.Save(dir, small);
                TestKit.Eq(Ledger.Load(dir).Count, 1, "the file holds one ledger, the open one");
                TestKit.Eq(Ledger.Load(dir).Id, "m3", "the latest one");
            }
            finally { try { Directory.Delete(dir, true); } catch (Exception) { } }
        }

        // The ledger used to be rewritten by one File.WriteAllText straight over
        // the live file, so a crash inside it left a HALF-WRITTEN party that
        // read back as a shorter one - and at some cut lengths the remnant
        // reported Finished == true, which is the panel's "collection done" head
        // line standing over the rows that were deleted. Measured 2026-12-23
        // (review 29): a 150-byte file cut to 80 and 75 bytes read as 1 of 3 rows
        // with finished=TRUE. The save now writes a temp file and replaces, and
        // the reader refuses a file that does not end where it should.
        private static void FileIsWrittenWholeOrNotAtAll()
        {
            TestKit.Suite("Ledger: the file is written whole or not at all");

            string dir = Temp();
            try
            {
                Ledger l = Three().WithJoined("Astramira", T0.AddMinutes(1));
                TestKit.Ok(Ledger.Save(dir, l), "control: the ledger is written");
                string path = Ledger.FileFor(dir);
                TestKit.Eq(Ledger.Load(dir).Count, 3, "control: and read back whole");
                TestKit.Ok(!File.Exists(path + ".tmp"), "no temp file is left beside it");

                // A cut file either reads as no ledger at all or as the whole
                // party - never as a smaller one. (Losing the last newline alone
                // loses no data, and that one is allowed to load.)
                byte[] whole = File.ReadAllBytes(path);
                int refused = 0;
                for (int cut = whole.Length - 1; cut > 0; cut -= 7)
                {
                    byte[] part = new byte[cut];
                    Array.Copy(whole, part, cut);
                    File.WriteAllBytes(path, part);
                    Ledger back = Ledger.Load(dir);
                    if (back == null) refused++;
                    TestKit.Ok(back == null || back.Count == 3,
                        "cut to " + cut + " of " + whole.Length
                            + " bytes: no ledger or the whole party, never a smaller one");
                }
                TestKit.Ok(refused > 0, "and a cut file is what gets refused");

                // A save that cannot replace the file leaves what is on disk
                // alone - the old party, not a mangled one.
                File.WriteAllBytes(path, whole);
                using (FileStream hold = new FileStream(path, FileMode.Open,
                           FileAccess.Read, FileShare.None))
                {
                    TestKit.Ok(!Ledger.Save(dir, Ledger.Begin("m9", T0)
                            .WithInvite("Dornavel", 3, JoinWay.Hand, T0)),
                        "a save it cannot complete says so");
                }
                Ledger kept = Ledger.Load(dir);
                TestKit.Ok(kept != null, "and the ledger on disk still loads");
                TestKit.Eq(kept.Count, 3, "with every row it had");
                TestKit.Ok(!File.Exists(path + ".tmp"), "and no half-written file is left behind");
            }
            finally { try { Directory.Delete(dir, true); } catch (Exception) { } }
        }

        private static void FileHostile()
        {
            TestKit.Suite("Ledger: a file that makes no sense loses nothing else");

            string dir = Temp();
            try
            {
                TestKit.Ok(Ledger.Load(dir) == null, "no file, no ledger, no exception");
                TestKit.Ok(Ledger.Load(null) == null, "no folder either");
                TestKit.Ok(!Ledger.Save(null, Three()), "saving nowhere is refused, not thrown");
                TestKit.Ok(!Ledger.Save(dir, null), "saving nothing is refused");

                Directory.CreateDirectory(dir);
                File.WriteAllText(Ledger.FileFor(dir), "this is not a ledger\r\n");
                TestKit.Ok(Ledger.Load(dir) == null, "a foreign file reads as no ledger");

                // A whole file - it ends where it says it does - whose head line
                // is nonsense: the head is what is refused here, not the length.
                File.WriteAllText(Ledger.FileFor(dir),
                    "ledger\t2\tk7\tnot-a-number\t1\t0\r\nend\r\n");
                TestKit.Ok(Ledger.Load(dir) == null, "a broken head line reads as no ledger");
                File.WriteAllText(Ledger.FileFor(dir),
                    "ledger\t1\tk7\t0\t1\t0\r\nend\r\n");
                TestKit.Ok(Ledger.Load(dir) == null, "and so does a file of the previous version");

                // One unreadable row must not cost the rest of the party.
                Ledger l = Three();
                Ledger.Save(dir, l);
                string[] lines = File.ReadAllLines(Ledger.FileFor(dir));
                lines[2] = "row\tBerenkar\tzz\t0\t0\t0\t0";
                File.WriteAllLines(Ledger.FileFor(dir), lines);
                Ledger part = Ledger.Load(dir);
                TestKit.Ok(part != null, "the ledger still loads");
                TestKit.Eq(part.Count, 2, "without the row that could not be read");
                TestKit.Ok(part.Row("Astramira") != null, "the rows around it are intact");

                // A stored price of 0 could never complete either, so the row
                // is dropped like any other one that cannot be defended.
                lines[2] = "row\tBerenkar\t0\t0\t0\t0\t0\t0\t0";
                File.WriteAllLines(Ledger.FileFor(dir), lines);
                Ledger zero = Ledger.Load(dir);
                TestKit.Ok(zero != null, "a 0-price row does not cost the file");
                TestKit.Ok(zero.Row("Berenkar") == null, "but that row is not restored");
                TestKit.Eq(zero.Count, 2, "the rest of the party is kept");
            }
            finally { try { Directory.Delete(dir, true); } catch (Exception) { } }
        }
    }
}
