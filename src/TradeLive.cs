// TradeLive.cs - the live seams of the collecting loop.
//
// src\Collector.cs is a controller over three seams it is HANDED: ITradeEyes (the trade window), IItemReader
// (what is in one cell, read as text) and ITradePlates (the incoming request plate). The suites hand it
// recorders. This file is the other half: the same three seams over the real program, built out of the parts
// that already exist -
//
//   * the eyes          src\TradeSight.cs TradeEyes, over the one live IScreenText (ScreenEyes, loaded once
//                       in MainForm.ScreenParty.cs LoadEyes) and the real screen size;
//   * the item reader   src\TradeItem.cs ItemReader over LiveItemWorld, which takes the ONE ChatSender lease
//                       for its hover and its Ctrl+C and puts the owner's clipboard back;
//   * the plates        the class below, which is the only new thing here: TradeSight.ReadRequest finds at
//                       most one plate and answers with a TradeRequest, and the loop wants a list of
//                       TradePlate. An empty list means "no plate" - never "cannot tell", which is why a
//                       reading that could not see is an empty list and a journal line, not a guess.
//
// Shaped after the live seams in MainForm.Handover.cs (ReadRows / ReadNotices): the screen size is read at
// the moment of the reading, a missing pair of eyes is an answer rather than an exception, and nothing a
// player wrote - an account, a character, a line of item text - is ever journalled.

using System;

namespace PoeChatMacro
{
    /// <summary>The live plate reader. Re-reads the notice area every time it is asked, so it keeps no list
    /// of its own and wants no telling what has been taken (ITradePlateSink is for a reader that does).</summary>
    internal sealed class LiveTradePlates : ITradePlates
    {
        private static readonly TradePlate[] None = new TradePlate[0];

        private readonly IScreenText eyes;
        private readonly Action<string> journal;

        public LiveTradePlates(IScreenText screen, Action<string> log)
        {
            eyes = screen;
            journal = log;
        }

        public TradePlate[] Read()
        {
            if (eyes == null) return None;

            TradeRequest req;
            try { req = TradeSight.ReadRequest(eyes, ScreenGrab.ScreenWidth, ScreenGrab.ScreenHeight); }
            catch (Exception ex)
            {
                Say("plate reading failed: " + ex.Message);
                return None;
            }

            if (req == null || !req.Found) return None;

            // The character is what the ledger holds, and the plate is the one place that joins an account to
            // a character without guessing. No character read = no plate: a request we cannot tie to a row
            // would have the loop open a trade for nobody.
            if (req.Character == null || req.Character.Trim().Length == 0)
            {
                Say("a request plate was seen but its character could not be read");
                return None;
            }
            if (req.AcceptAt == null)
            {
                Say("a request plate was seen but its ACCEPT was not found");
                return None;
            }

            TradePlate plate = new TradePlate();
            plate.Sender = req.Character.Trim();
            plate.Accept = req.AcceptAt;
            return new TradePlate[] { plate };
        }

        private void Say(string line)
        {
            if (journal != null) journal("trade plate: " + line);
        }
    }
}
