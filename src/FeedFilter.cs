using System;

namespace PoeChatMacro
{
    // The owner's four tick boxes over the feed, and the one place that decides
    // whether a line is DRAWN. Nothing here changes a decision: an unticked line
    // is still parsed, still classified, still journalled, still counted - he is
    // hiding it from his eyes, not from the program.
    //
    // His own four categories, in his own words (OVERLAY-BRIEF.md §1 п.2):
    //   (а) мои сообщения в любом канале
    //   (б) мои личные - исходящий шёпот @To
    //   (в) личные мне - входящий @From
    //   (г) остальные строки выбранного канала (трейд / глобал), даже не про меня
    //
    // A change makes a NEW filter (With*, AllOn, AllOff): the paint that is
    // halfway through a list keeps the one it started with. The fields are
    // plain so a settings page can build one in a line, but nobody should
    // scribble on a filter that is already published - copy it instead.
    internal sealed class FeedFilter
    {
        public bool Mine;                   // (а)
        public bool MineWhispersOut;        // (б)
        public bool WhispersIn;             // (в)
        public bool OtherLines;             // (г)
        public FeedChannel OtherChannel;    // the channel (г) means: Trade or Global

        public FeedFilter(bool mine, bool mineWhispersOut, bool whispersIn, bool otherLines,
                          FeedChannel otherChannel)
        {
            // Only the two market channels are offered: anything else is a
            // wiring mistake that would quietly hide the whole of (г).
            if (otherChannel != FeedChannel.Trade && otherChannel != FeedChannel.Global)
                throw new ArgumentOutOfRangeException("otherChannel", "the others channel is Trade or Global");
            Mine = mine;
            MineWhispersOut = mineWhispersOut;
            WhispersIn = whispersIn;
            OtherLines = otherLines;
            OtherChannel = otherChannel;
        }

        // «все вкл» / «все выкл». The channel of (г) is a choice, not a tick, so
        // both keep it.
        public static FeedFilter AllOn() { return AllOn(FeedChannel.Trade); }
        public static FeedFilter AllOff() { return AllOff(FeedChannel.Trade); }

        public static FeedFilter AllOn(FeedChannel otherChannel)
        {
            return new FeedFilter(true, true, true, true, otherChannel);
        }

        public static FeedFilter AllOff(FeedChannel otherChannel)
        {
            return new FeedFilter(false, false, false, false, otherChannel);
        }

        // ------------------------------------------------------ the decision

        // True: draw this line. myName may be empty - the program only learns
        // the owner's character name from an echo of its own line, and until it
        // does, (а) can only recognise an @To.
        //
        // The order is his: a whisper is judged by which way it went before any
        // thought of whose it is, because that is the first thing he sees on it.
        public bool Show(FeedLine l, string myName)
        {
            if (l == null) return false;
            if (l.Channel == FeedChannel.WhisperIn) return WhispersIn;
            // An @To is HIS OWN category (б), and only that one: each box hides exactly what it names
            // and nothing else, so (а) must not drag an outgoing whisper back onto the screen after he
            // unticked (б). It used to read "MineWhispersOut || Mine", which made (б) unusable while
            // (а) was on - and (а) is on by default.
            if (l.Channel == FeedChannel.WhisperOut) return MineWhispersOut;
            if (!string.IsNullOrEmpty(myName) && string.Equals(l.Name, myName, StringComparison.Ordinal))
                return Mine;
            if (l.Channel == OtherChannel) return OtherLines;
            return false;
        }

        // ------------------------------------------------------ copies

        public FeedFilter Copy()
        {
            return new FeedFilter(Mine, MineWhispersOut, WhispersIn, OtherLines, OtherChannel);
        }

        public FeedFilter WithMine(bool on)
        {
            return new FeedFilter(on, MineWhispersOut, WhispersIn, OtherLines, OtherChannel);
        }

        public FeedFilter WithMineWhispersOut(bool on)
        {
            return new FeedFilter(Mine, on, WhispersIn, OtherLines, OtherChannel);
        }

        public FeedFilter WithWhispersIn(bool on)
        {
            return new FeedFilter(Mine, MineWhispersOut, on, OtherLines, OtherChannel);
        }

        public FeedFilter WithOtherLines(bool on)
        {
            return new FeedFilter(Mine, MineWhispersOut, WhispersIn, on, OtherChannel);
        }

        public FeedFilter WithOtherChannel(FeedChannel channel)
        {
            return new FeedFilter(Mine, MineWhispersOut, WhispersIn, OtherLines, channel);
        }

        // ------------------------------------------------------ older names
        //
        // The names the overlay was first written with. Kept so the painter and
        // its tests go on compiling while the shared contract's names settle;
        // new code uses the four above.

        public bool WhispersOut { get { return MineWhispersOut; } }
        public bool Others { get { return OtherLines; } }
        public FeedChannel OthersChannel { get { return OtherChannel; } }

        public FeedFilter WithWhispersOut(bool on) { return WithMineWhispersOut(on); }
        public FeedFilter WithOthers(bool on) { return WithOtherLines(on); }
        public FeedFilter WithOthersChannel(FeedChannel channel) { return WithOtherChannel(channel); }
    }
}
