using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace PoeChatMacro
{
    // The line shapes of the PoE client log that this feature cares about.
    internal enum ChatKind { None, Whisper, Joined, Left, RunStart, LogReopened, PartyFull }

    internal struct ChatLine
    {
        public ChatKind Kind;
        public string Name;
        public string Text;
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
    }

    // Reads only what the log grew since the last call. Seeks to the end on the first
    // call so a month of old whispers is never replayed, re-seeks to 0 when the file
    // shrank (the game rotates it), and holds an unterminated tail until its newline.
    internal sealed class LogTail
    {
        private readonly string _path;
        private long _pos;
        private bool _primed;
        private string _pending = "";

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
                    if (!_primed) { _primed = true; _pos = len; return lines; }
                    if (len < _pos) { _pos = 0; _pending = ""; }   // rotated or truncated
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
                    chunk = Encoding.UTF8.GetString(buf, 0, read);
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
    }
}
