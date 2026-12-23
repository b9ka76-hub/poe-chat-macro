using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace PoeChatMacro
{
    // The line shapes of the PoE client log that this feature cares about.
    // New kinds are APPENDED: the numbers are written to the journal.
    internal enum ChatKind
    {
        None, Whisper, Joined, Left, RunStart, LogReopened, PartyFull,
        TradeAccepted, TradeCancelled
    }

    internal struct ChatLine
    {
        public ChatKind Kind;
        public string Name;
        public string Text;
        // The id of the overlay feed line made from the same log line, 0 when
        // there is none. Parse never sets it: the watcher does, after the fact.
        public long FeedId;
    }

    // The chat channels the overlay shows. ChatKind above is the engine's
    // contract and stays as it is: these are for the eye, not for the engine.
    internal enum FeedChannel { None, WhisperIn, WhisperOut, Trade, Global, Party, Guild, Local, System }

    // One log line as the overlay reads it.
    internal struct FeedParse
    {
        public FeedChannel Channel;
        public string Name;      // "" on a system line
        public string Tag;       // guild tag without its brackets, "" when there is none
        public string Text;      // the whole message, never cut
        public bool HasStamp;    // the line carried its own "yyyy/MM/dd HH:mm:ss"
        public DateTime Stamp;   // local time, as the game wrote it
    }

    // Parsing and tailing of the game's own logs\Client.txt. No WinForms, no clock,
    // no I/O beyond the one file, so every rule here is testable without the game.
    internal static class ChatLog
    {
        private const string FromTag = "@From ";
        private const string JoinedTail = " has joined the area.";
        private const string LeftTail = " has left the area.";
        private const string ReopenTag = "***** LOG FILE OPENING *****";
        private const string GenTag = "Generating level ";

        // The game's own refusal, seen in his screenshot as
        // "Failed to send invitation because your party is already full."
        // Both halves must be present: the measured log also carries
        // "Failed to join requested chat channel because it is full.", which
        // is a different thing entirely, and a buyer must not be able to stop
        // the macro by typing the sentence at him - a whisper is matched
        // first and never reaches this test.
        private const string FailTag = "failed to send invit";
        private const string FullTag = "party is already full";

        // The two notices the payment ledger is built on. Counted on the
        // owner's own live log (116,953 lines): ": Trade accepted." 343 times
        // and ": Trade cancelled." 141 times, every one of them this bare
        // sentence behind the game's own colon under an INFO Client header,
        // and NOT ONE naming anybody. So these kinds carry no name: the game
        // says a trade happened, never with whom, and whose it was can only
        // come from what the program did last. The same log has no line at all
        // for a request sent, received, declined or expired, and the American
        // "Trade canceled." never occurs - only the British spelling is taken.
        private const string TradeOkTail = "Trade accepted.";
        private const string TradeNoTail = "Trade cancelled.";

        private static readonly ChatLine Nothing =
            new ChatLine { Kind = ChatKind.None, Name = "", Text = "" };

        public static ChatLine Parse(string line)
        {
            if (string.IsNullOrEmpty(line)) return Nothing;
            if (line.IndexOf(ReopenTag, StringComparison.Ordinal) >= 0)
                return new ChatLine { Kind = ChatKind.LogReopened, Name = "", Text = "" };

            // Everything after "] " is the message; timestamps and thread ids never matter.
            string body = line;
            int tag = line.IndexOf("] ", StringComparison.Ordinal);
            if (tag >= 0) body = line.Substring(tag + 2);
            body = body.Trim();
            if (body.Length == 0) return Nothing;

            if (body.IndexOf(GenTag, StringComparison.Ordinal) >= 0
                && body.IndexOf(" area \"", StringComparison.Ordinal) >= 0)
                return new ChatLine { Kind = ChatKind.RunStart, Name = "", Text = "" };

            ChatLine area = ParseArea(body);
            if (area.Kind != ChatKind.None) return area;

            ChatLine trade = ParseTrade(body);
            if (trade.Kind != ChatKind.None) return trade;

            ChatLine whisper = ParseWhisper(body);
            if (whisper.Kind != ChatKind.None) return whisper;

            string low = body.ToLowerInvariant();
            if (low.IndexOf(FailTag, StringComparison.Ordinal) >= 0
                && low.IndexOf(FullTag, StringComparison.Ordinal) >= 0)
                return new ChatLine { Kind = ChatKind.PartyFull, Name = "", Text = body };

            return Nothing;
        }

        // ": <name> has joined the area." - anchored on the trailing sentence, so
        // ": You have joined trade chat channel 10 Русский." can never match.
        private static ChatLine ParseArea(string body)
        {
            ChatKind kind = ChatKind.None;
            string tail = null;
            if (body.EndsWith(JoinedTail, StringComparison.Ordinal)) { kind = ChatKind.Joined; tail = JoinedTail; }
            else if (body.EndsWith(LeftTail, StringComparison.Ordinal)) { kind = ChatKind.Left; tail = LeftTail; }
            if (tail == null) return Nothing;

            string head = body.Substring(0, body.Length - tail.Length);
            int colon = head.LastIndexOf(':');
            if (colon >= 0) head = head.Substring(colon + 1);
            string name = head.Trim();
            if (name.Length == 0 || name.IndexOf(' ') >= 0 || name == "You") return Nothing;
            return new ChatLine { Kind = kind, Name = name, Text = "" };
        }

        // ": Trade accepted." / ": Trade cancelled." - anchored on the end of
        // the sentence, the way the area lines are, so words after it never
        // match. Words IN FRONT of it are left to Trusted, which holds the
        // body to the bare sentence: a buyer typing it in any channel reaches
        // here too, and only Trusted can tell the two apart.
        private static ChatLine ParseTrade(string body)
        {
            if (body.EndsWith(TradeOkTail, StringComparison.Ordinal))
                return new ChatLine { Kind = ChatKind.TradeAccepted, Name = "", Text = TradeOkTail };
            if (body.EndsWith(TradeNoTail, StringComparison.Ordinal))
                return new ChatLine { Kind = ChatKind.TradeCancelled, Name = "", Text = TradeNoTail };
            return Nothing;
        }

        // "@From <TAG> Name: text" - the guild tag is dropped, the name is kept verbatim.
        private static ChatLine ParseWhisper(string body)
        {
            int at = body.IndexOf(FromTag, StringComparison.Ordinal);
            if (at < 0) return Nothing;
            if (at > 0 && body[at - 1] != ' ') return Nothing;
            string rest = body.Substring(at + FromTag.Length);
            int colon = rest.IndexOf(':');
            if (colon < 0) return Nothing;
            string name = rest.Substring(0, colon).Trim();
            string text = rest.Substring(colon + 1).Trim();
            if (name.StartsWith("<", StringComparison.Ordinal))
            {
                int close = name.IndexOf('>');
                if (close < 0) return Nothing;
                name = name.Substring(close + 1).Trim();
            }
            if (name.Length == 0 || name == "You") return Nothing;
            return new ChatLine { Kind = ChatKind.Whisper, Name = name, Text = text };
        }

        // ---- The overlay feed: a second reading of the same line ----

        private const string ToTag = "@To ";
        private const string StampFormat = "yyyy/MM/dd HH:mm:ss";

        // A local line has no marker of its own, so its name is held to a
        // shape: one word, and no longer than this.
        private const int MaxLocalName = 40;

        private static readonly FeedParse NoFeed =
            new FeedParse { Channel = FeedChannel.None, Name = "", Tag = "", Text = "" };

        // Every chat channel, where Parse knows only what the invite engine
        // acts on. It stands beside Parse and never replaces it. The channel is
        // decided by how the body STARTS and by nothing else: Parse finds
        // "@From " anywhere after a space, and the eye must not be shown a
        // whisper that somebody typed into a public channel.
        public static FeedParse ParseFeed(string line)
        {
            if (string.IsNullOrEmpty(line)) return NoFeed;

            FeedParse feed = ParseChannel(line);
            // The stamp belongs to the line, whatever the channel turned out to be.
            DateTime stamp;
            if (line.Length >= StampFormat.Length
                && DateTime.TryParseExact(line.Substring(0, StampFormat.Length), StampFormat,
                    CultureInfo.InvariantCulture, DateTimeStyles.None, out stamp))
            {
                feed.HasStamp = true;
                feed.Stamp = stamp;
            }
            return feed;
        }

        private static FeedParse ParseChannel(string line)
        {
            // The body is cut exactly where Parse cuts it. A line with a header
            // must be the client's INFO line: at DEBUG, WARN and CRIT the engine
            // talks to itself. A line with no header at all is a bare body, the
            // way a test or a paste gives it.
            string body = line;
            bool info = false;
            int tag = line.IndexOf("] ", StringComparison.Ordinal);
            if (tag >= 0)
            {
                if (!IsInfoHeader(line, tag)) return NoFeed;
                info = true;
                body = line.Substring(tag + 2);
            }
            body = body.Trim();
            if (body.Length == 0) return NoFeed;

            if (body.StartsWith(FromTag, StringComparison.Ordinal))
            {
                // ParseWhisper decides: an inbound whisper here is exactly a
                // body it takes, with its name and its text. That is not
                // "Parse says Whisper": Parse may read the same line as an
                // arrival or a run start by a phrase in its text, and takes an
                // @From at any level. Trusted is where the two readings meet.
                ChatLine whisper = ParseWhisper(body);
                if (whisper.Kind != ChatKind.Whisper) return NoFeed;
                string guild = ParseSpeaker(FeedChannel.WhisperIn, body.Substring(FromTag.Length)).Tag;
                return new FeedParse
                {
                    Channel = FeedChannel.WhisperIn, Name = whisper.Name, Tag = guild, Text = whisper.Text
                };
            }
            if (body.StartsWith(ToTag, StringComparison.Ordinal))
                return ParseSpeaker(FeedChannel.WhisperOut, body.Substring(ToTag.Length));

            FeedChannel marked = MarkedChannel(body[0]);
            if (marked != FeedChannel.None)
            {
                // A character name is one word; anything else behind a marker
                // is not somebody speaking.
                FeedParse said = ParseSpeaker(marked, body.Substring(1));
                return HasSpace(said.Name) ? NoFeed : said;
            }

            // What is left carries no marker and is told by shape alone, so it
            // is believed only under the client's own header: a bare ": text"
            // or "Name: text" could be anything.
            if (!info) return NoFeed;
            if (body[0] == ':')
            {
                string notice = body.Substring(1).Trim();
                return new FeedParse { Channel = FeedChannel.System, Name = "", Tag = "", Text = notice };
            }
            return ParseLocal(body);
        }

        // "[INFO Client 15528]": the first word inside the brackets that close
        // at `close` is the level.
        private static bool IsInfoHeader(string line, int close)
        {
            int open = line.LastIndexOf('[', close);
            if (open < 0) return false;
            string group = line.Substring(open + 1, close - open - 1);
            return group == "INFO" || group.StartsWith("INFO ", StringComparison.Ordinal);
        }

        private static FeedChannel MarkedChannel(char first)
        {
            switch (first)
            {
                case '$': return FeedChannel.Trade;
                case '#': return FeedChannel.Global;
                case '%': return FeedChannel.Party;
                case '&': return FeedChannel.Guild;
                default: return FeedChannel.None;
            }
        }

        // "Name: text" or "<TAG> Name: text", what follows a channel marker.
        // The first colon splits.
        private static FeedParse ParseSpeaker(FeedChannel channel, string rest)
        {
            int colon = rest.IndexOf(':');
            if (colon < 0) return NoFeed;
            string text = rest.Substring(colon + 1).Trim();
            string guild, name;
            if (!SplitTag(rest.Substring(0, colon).Trim(), out guild, out name)) return NoFeed;
            if (name.Length == 0) return NoFeed;
            return new FeedParse { Channel = channel, Name = name, Tag = guild, Text = text };
        }

        // "Name: text" with nothing in front, under a guild tag or not.
        // "[SCENE] ..." is the engine's own tag, and "Tile hash: 123" has a
        // space where a name has none.
        private static FeedParse ParseLocal(string body)
        {
            if (body[0] == '[') return NoFeed;
            int sep = body.IndexOf(": ", StringComparison.Ordinal);
            if (sep <= 0) return NoFeed;
            string text = body.Substring(sep + 2).Trim();
            string guild, name;
            if (!SplitTag(body.Substring(0, sep), out guild, out name)) return NoFeed;
            if (name.Length == 0 || name.Length > MaxLocalName || HasSpace(name)) return NoFeed;
            return new FeedParse { Channel = FeedChannel.Local, Name = name, Tag = guild, Text = text };
        }

        // "<TAG> Name" into its tag and its bare name. One rule for every
        // channel of the feed, kept in one place so that none can go without
        // it: ParseWhisper's own rule, only the tag is kept. False for a tag
        // that never closes.
        private static bool SplitTag(string speaker, out string guild, out string name)
        {
            guild = "";
            name = speaker;
            if (!speaker.StartsWith("<", StringComparison.Ordinal)) return true;
            int close = speaker.IndexOf('>');
            if (close < 0) return false;
            guild = speaker.Substring(1, close - 1).Trim();
            name = speaker.Substring(close + 1).Trim();
            return true;
        }

        private static bool HasSpace(string s)
        {
            for (int i = 0; i < s.Length; i++)
                if (char.IsWhiteSpace(s[i])) return true;
            return false;
        }

        // ---- What the engine may be told ----

        private const string RefusalStart = "Failed to send invitation";
        private const char ByteOrderMark = '\uFEFF';

        // Parse looks for its phrases anywhere in the body, so a stranger's
        // words in a public channel could pose as a whisper, an arrival, a run
        // start or a full party. Here every kind is held to the one shape the
        // game itself writes it in: the shapes counted on the owner's whole
        // live log (172,130 lines), where each kind turned up in one shape
        // only. The party-full refusal was not in that log even once, so both
        // shapes it could take are accepted, and only with the phrase in front.
        public static ChatLine Trusted(string line)
        {
            // A file that opens with a byte order mark hands it over on its
            // first line. It is no part of the line.
            if (!string.IsNullOrEmpty(line) && line[0] == ByteOrderMark) line = line.Substring(1);
            return Trusted(Parse(line), ParseFeed(line), line);
        }

        // The rule itself, on the two readings and the line they were made
        // from. Internal on purpose: the one public way in takes the line, so
        // nobody can ask with less and be given a laxer answer.
        internal static ChatLine Trusted(ChatLine parsed, FeedParse seen, string line)
        {
            // A whisper is never the game speaking, whatever its text says.
            if (seen.Channel == FeedChannel.WhisperIn)
                return Retold(parsed, ChatKind.Whisper, seen.Name, seen.Text);
            return IsTheGamesOwn(parsed, seen, line ?? "")
                ? Retold(parsed, parsed.Kind, parsed.Name, parsed.Text)
                : Retold(parsed, ChatKind.None, "", "");
        }

        // Is this line, by its channel and by its exact shape, the game's own
        // line of the kind Parse took it for? Somebody speaking never is.
        private static bool IsTheGamesOwn(ChatLine parsed, FeedParse seen, string line)
        {
            bool notice = seen.Channel == FeedChannel.System;   // the game, in the chat box
            bool noChat = seen.Channel == FeedChannel.None;     // the client, to its own log
            string said = seen.Text ?? "";
            switch (parsed.Kind)
            {
                case ChatKind.Joined:
                    return notice && said == parsed.Name + JoinedTail;
                case ChatKind.Left:
                    return notice && said == parsed.Name + LeftTail;
                case ChatKind.TradeAccepted:
                    return notice && said == TradeOkTail;
                case ChatKind.TradeCancelled:
                    return notice && said == TradeNoTail;
                case ChatKind.PartyFull:
                    return (notice && StartsRefusal(said)) || (noChat && StartsRefusal(Body(line)));
                case ChatKind.RunStart:
                    return noChat && Body(line).StartsWith(GenTag, StringComparison.Ordinal);
                case ChatKind.LogReopened:
                    return noChat && IsBanner(line, seen.HasStamp);
                default:
                    return false;
            }
        }

        // The message, cut exactly where Parse cuts it.
        private static string Body(string line)
        {
            int tag = line.IndexOf("] ", StringComparison.Ordinal);
            return (tag >= 0 ? line.Substring(tag + 2) : line).Trim();
        }

        private static bool StartsRefusal(string s)
        {
            return s.StartsWith(RefusalStart, StringComparison.OrdinalIgnoreCase);
        }

        // The log's opening banner stands on a line with no header at all: a
        // stamp at most, then the banner.
        private static bool IsBanner(string line, bool stamped)
        {
            if (line.IndexOf("] ", StringComparison.Ordinal) >= 0) return false;
            int from = 0;
            if (stamped && line.Length > StampFormat.Length && line[StampFormat.Length] == ' ')
                from = StampFormat.Length + 1;
            return line.Substring(from).Trim().StartsWith(ReopenTag, StringComparison.Ordinal);
        }

        // The answer is made from a copy of parsed, so the feed id, and
        // whatever the line comes to carry later, rides along untouched.
        private static ChatLine Retold(ChatLine parsed, ChatKind kind, string name, string text)
        {
            ChatLine told = parsed;
            told.Kind = kind;
            told.Name = name ?? "";
            told.Text = text ?? "";
            return told;
        }
    }

    // Reads only what the log grew since the last call. Seeks to the end on the first
    // call so a month of old whispers is never replayed, starts again from the top when
    // the file it was reading has been REPLACED, and holds an unterminated tail - its
    // half character included - until its newline.
    internal sealed class LogTail
    {
        // How much of the file's opening is kept to tell one log from another.
        // The game appends to the one file, so its opening never changes while
        // it is being read; two files written by two sessions differ inside
        // their first line, which carries the clock and the client's own thread
        // number in front of the "***** LOG FILE OPENING *****" banner.
        private const int HeadBytes = 512;

        private readonly string _path;
        // The decode carries across reads. A 300 ms poll lands inside a
        // character often enough, and a chunk decoded on its own turns the
        // character the cut fell inside into two U+FFFD before the pieces can
        // be put back together - a Cyrillic name broken in half, an /invite to
        // nobody. The incomplete bytes wait in here instead.
        private readonly Decoder _utf8 = Encoding.UTF8.GetDecoder();
        private long _pos;
        private bool _primed;
        private string _pending = "";
        private byte[] _head = new byte[0];

        public LogTail(string path)
        {
            if (path == null) throw new ArgumentNullException("path");
            _path = path;
        }

        public string Path { get { return _path; } }

        public List<string> ReadNew()
        {
            List<string> lines = new List<string>();
            string chunk = null;
            try
            {
                // The game holds the file open for writing.
                using (FileStream fs = new FileStream(_path, FileMode.Open, FileAccess.Read,
                    FileShare.ReadWrite | FileShare.Delete))
                {
                    long len = fs.Length;
                    byte[] head = ReadHead(fs, len);
                    if (!_primed) { _primed = true; _pos = len; _head = head; return lines; }
                    // Another file under the same name, or the same one cut
                    // short: either way the place we left off means nothing in it.
                    if (!SameLog(head) || len < _pos) Restart();
                    _head = head;
                    if (len == _pos) return lines;

                    fs.Seek(_pos, SeekOrigin.Begin);
                    byte[] buf = new byte[len - _pos];
                    int read = 0;
                    while (read < buf.Length)
                    {
                        int n = fs.Read(buf, read, buf.Length - read);
                        if (n <= 0) break;
                        read += n;
                    }
                    _pos += read;
                    chunk = Decode(buf, read);
                }
            }
            catch (FileNotFoundException) { return lines; }
            catch (DirectoryNotFoundException) { return lines; }
            catch (IOException) { return lines; }
            catch (UnauthorizedAccessException) { return lines; }

            _pending += chunk;
            int start = 0;
            for (int i = 0; i < _pending.Length; i++)
            {
                if (_pending[i] != '\n') continue;
                string one = _pending.Substring(start, i - start).TrimEnd('\r');
                if (one.Length > 0) lines.Add(one);
                start = i + 1;
            }
            _pending = start == 0 ? _pending : _pending.Substring(start);
            return lines;
        }

        // The file's first HeadBytes, or all of it when it is shorter. Taken
        // from the stream already open, so what the file is and what it grew
        // are read from one and the same file.
        private static byte[] ReadHead(FileStream fs, long len)
        {
            int want = (int)Math.Min(len, (long)HeadBytes);
            byte[] head = new byte[want];
            fs.Seek(0, SeekOrigin.Begin);
            int read = 0;
            while (read < want)
            {
                int n = fs.Read(head, read, want - read);
                if (n <= 0) break;
                read += n;
            }
            if (read == want) return head;
            byte[] got = new byte[read];
            Array.Copy(head, 0, got, 0, read);
            return got;
        }

        // Is this still the log we were reading? Length alone cannot say: the
        // game's own rotation writes a SHORTER file and is caught by it, but a
        // restored copy, a synced folder or a log put back by hand arrives
        // already longer than the place we left off, and reading on from there
        // skips everything in front of it and hands the engine the fragment the
        // offset fell inside. A file that has only grown keeps its opening; one
        // put in its place carries another.
        private bool SameLog(byte[] head)
        {
            int n = Math.Min(_head.Length, head.Length);
            for (int i = 0; i < n; i++)
                if (_head[i] != head[i]) return false;
            return true;
        }

        // Forget the place and all that was held for the next read: another
        // file's bytes must not be joined to this one's half line or half
        // character.
        private void Restart()
        {
            _pos = 0;
            _pending = "";
            _utf8.Reset();
        }

        // Bytes to text, with whatever the last read ended in the middle of
        // carried over inside the decoder instead of being spent on a U+FFFD.
        private string Decode(byte[] buf, int read)
        {
            char[] chars = new char[_utf8.GetCharCount(buf, 0, read)];
            int got = _utf8.GetChars(buf, 0, read, chars, 0);
            return new string(chars, 0, got);
        }
    }
}
