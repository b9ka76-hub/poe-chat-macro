using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;

namespace PoeChatMacro
{
    // The Telegram notice, minus the network. Send and FindChat are not
    // exercised against the real API: what is tested here is everything that
    // decides WHAT goes over the wire and what comes back out of it.
    internal static class TelegramTests
    {
        public static void RunAll()
        {
            Wording();
            Addressing();
            ChatIdOutOfUpdates();
            Refusals();
            Memo();
            OverTheWire();
            StatusText();
            EditAndDelete();
            DocumentBodyShape();
            DocumentRefusals();
            DocumentOverTheWire();
            KeyboardShape();
            ParsingUpdates();
            ConflictedAndRefusals();
            RateLimitWait();
            PollingOverTheWire();
            AnAbortedPollComesBackAtOnce();
            UploadSendsThreeDays();
        }

        // The real sockets, minus Telegram's authorization: a local listener
        // answers exactly as Telegram does, and the program's own Send and
        // FindChat talk to it. Everything between the button and the wire is
        // under test here - the POST, the form body, the UTF-8, the JSON
        // coming back - which is everything the owner's token cannot be used
        // to check for him in advance.
        private static void OverTheWire()
        {
            TestKit.Suite("Telegram: over the wire");

            string prefix = "http://127.0.0.1:8781/";
            var listener = new HttpListener();
            listener.Prefixes.Add(prefix);
            try { listener.Start(); }
            catch (Exception ex)
            {
                TestKit.Ok(false, "could not open a local listener: " + ex.Message);
                return;
            }

            var seen = new List<string>();
            var stop = new ManualResetEvent(false);
            var serve = new Thread(delegate()
            {
                while (!stop.WaitOne(0))
                {
                    HttpListenerContext ctx;
                    try { ctx = listener.GetContext(); }
                    catch (Exception) { return; }

                    string path = ctx.Request.Url.AbsolutePath;
                    string body = "";
                    if (ctx.Request.HasEntityBody)
                        using (var r = new StreamReader(ctx.Request.InputStream, Encoding.UTF8))
                            body = r.ReadToEnd();
                    lock (seen) seen.Add(path + "|" + body);

                    string answer;
                    if (path.EndsWith("/getUpdates"))
                        answer = "{\"ok\":true,\"result\":[{\"update_id\":9,\"message\":{"
                            + "\"chat\":{\"id\":424242,\"type\":\"private\"},\"text\":\"привет\"}}]}";
                    else if (path.EndsWith("/badtoken/sendMessage"))
                    {
                        ctx.Response.StatusCode = 401;
                        answer = "{\"ok\":false,\"error_code\":401,\"description\":\"Unauthorized\"}";
                    }
                    else
                        answer = "{\"ok\":true,\"result\":{\"message_id\":5}}";

                    byte[] data = Encoding.UTF8.GetBytes(answer);
                    ctx.Response.ContentType = "application/json";
                    ctx.Response.ContentLength64 = data.Length;
                    ctx.Response.OutputStream.Write(data, 0, data.Length);
                    ctx.Response.OutputStream.Close();
                }
            });
            serve.IsBackground = true;
            serve.Start();

            string was = Tg.Api;
            Tg.Api = prefix;
            try
            {
                string err;

                // The whole send path, for real.
                bool ok = Tg.Send("123:ABC", "424242", Tg.Filled(72.0), 5000, out err);
                TestKit.Ok(ok, "a message goes out and comes back accepted, error='" + err + "'");

                string last;
                lock (seen) last = seen[seen.Count - 1];
                TestKit.Ok(last.StartsWith("/123:ABC/sendMessage"),
                    "it posted to sendMessage with the token in the path, got " + last);
                TestKit.Ok(last.IndexOf("chat_id=424242") >= 0, "with the chat id in the body");
                TestKit.Ok(last.IndexOf(Uri.EscapeDataString("Пати собрана за 1:12")) >= 0,
                    "and the Cyrillic line intact over the wire");

                // The button's path: ask who wrote, then write back.
                Tg.Chat = "";
                TestKit.Ok(Tg.FindChat("123:ABC", 5000, out err),
                    "Find my chat reaches getUpdates, error='" + err + "'");
                TestKit.Eq(Tg.Chat, "424242", "and keeps the chat it found");

                // A refused token, over the same wire: an error, not a throw.
                ok = Tg.Send("badtoken", "424242", "hi", 5000, out err);
                TestKit.Ok(!ok, "a 401 is a failure");
                TestKit.Eq(err, "Unauthorized", "and the reason is Telegram's own word for it");
            }
            finally
            {
                Tg.Api = was;
                stop.Set();
                try { listener.Stop(); } catch (Exception) { }
                try { listener.Close(); } catch (Exception) { }
            }
        }

        // The round message he actually reads. The trap is the slot count: with
        // "full party = only the game says so" on, invites legitimately go past
        // it, and "Позвано: 6 из 5" reads as a bug.
        private static void StatusText()
        {
            TestKit.Suite("Telegram: the round message");

            string s = Tg.Status(252.0, true, false, 3, 5, 2, false);
            TestKit.Eq(s, "Круг идёт 4:12\r\nПозвано: 3 из 5, в пати: 2",
                "a running round reads as time and counts");

            // With the game deciding, invites are unbounded and the party size
            // is what matters - so the "из 5" moves to the number it limits,
            // and he can see from his phone how many are still missing.
            TestKit.Eq(Tg.Status(252.0, true, false, 6, 5, 4, true),
                "Круг идёт 4:12\r\nПозвано: 6, в пати: 4 из 5",
                "with the game deciding, the limit sits on the party");

            TestKit.Eq(Tg.Status(252.0, true, false, 6, 5, 4, true).IndexOf("Позвано: 6,") >= 0, true,
                "and the invite count stands alone there");

            TestKit.Eq(Tg.Status(72.0, false, true, 5, 5, 5, false),
                "Пати собрана за 1:12\r\nПозвано: 5 из 5, в пати: 5",
                "a full party reads as the result");

            TestKit.Eq(Tg.Status(252.0, false, false, 3, 5, 1, false),
                "Круг остановлен, шёл 4:12\r\nПозвано: 3 из 5, в пати: 1",
                "a stopped round says it stopped");

            TestKit.Eq(Tg.Status(-1.0, false, false, 0, 5, 0, false),
                "Круг не начат",
                "and before the first START there is nothing to report");

            TestKit.Ok(Tg.Status(252.0, true, false, 3, 5, 2, false).IndexOf("@") < 0,
                "still no names anywhere in it");
        }

        // Editing and deleting, including the two answers that are not errors
        // worth bothering him with: a message he deleted by hand, and one too
        // old for a bot to delete.
        private static void EditAndDelete()
        {
            TestKit.Suite("Telegram: editing and deleting");

            string err;
            TestKit.Ok(!Tg.Edit("", "55", 7, "x", 1000, out err), "no token, no edit");
            TestKit.Ok(!Tg.Edit("123:ABC", "55", 0, "x", 1000, out err),
                "and nothing to edit without a message id");
            TestKit.Ok(!Tg.Delete("123:ABC", "55", 0, 1000, out err),
                "nor anything to delete");

            TestKit.Eq(Tg.IdFrom("{\"ok\":true,\"result\":{\"message_id\":4242,\"date\":1}}"), 4242,
                "a sent message reports its id");
            TestKit.Eq(Tg.IdFrom("{\"ok\":true,\"result\":true}"), 0,
                "a reply with no id reports none");
            TestKit.Eq(Tg.IdFrom(null), 0, "and so does no reply at all");

            TestKit.Ok(Tg.Gone("Bad Request: message to edit not found"),
                "a message he deleted by hand is gone, not broken");
            TestKit.Ok(Tg.Gone("Bad Request: message to delete not found"),
                "and so is one already deleted");
            TestKit.Ok(!Tg.Gone("Unauthorized"), "a bad token is not that");
        }

        private static void Wording()
        {
            TestKit.Suite("Telegram: the message");

            TestKit.Eq(Tg.Filled(72.0), "Пати собрана за 1:12", "minutes and seconds");
            TestKit.Eq(Tg.Filled(45.0), "Пати собрана за 0:45", "under a minute");
            TestKit.Eq(Tg.Filled(0.0), "Пати собрана за 0:00", "and instantly, if it came to that");
            // He said no nicknames. A guard, because it is the kind of thing
            // that creeps back in as "useful".
            TestKit.Ok(Tg.Filled(72.0).IndexOf("@") < 0, "no names in it");
        }

        private static void Addressing()
        {
            TestKit.Suite("Telegram: where it goes");

            TestKit.Eq(Tg.SendUrl(" 123:ABC-DEF "), "https://api.telegram.org/bot123:ABC-DEF/sendMessage",
                "the token is trimmed into the url");
            TestKit.Eq(Tg.UpdatesUrl("123:ABC"), "https://api.telegram.org/bot123:ABC/getUpdates",
                "and the same token asks for updates");

            // The body is form-encoded, so a message with spaces and Cyrillic
            // has to survive the trip.
            string body = Tg.SendBody("55", "Пати собрана за 1:12", false);
            TestKit.Ok(body.IndexOf("chat_id=55") >= 0, "the chat id is in the body");
            TestKit.Ok(body.IndexOf("disable_notification=false") >= 0,
                "the full-party push is the one that buzzes");

            // The round message is supposed to be silent. Editing never
            // notifies, but CREATING it does unless this says otherwise - and
            // it is created on the first round and again whenever he deletes
            // it by hand.
            TestKit.Ok(Tg.SendBody("55", "Круг идёт 0:30", true)
                    .IndexOf("disable_notification=true") >= 0,
                "and the round message asks for no notification at all");
            TestKit.Ok(body.IndexOf(" ") < 0, "and nothing is left unescaped");
            TestKit.Ok(body.IndexOf("%D0%9F") >= 0, "Cyrillic is percent-encoded, not mangled");
        }

        private static void ChatIdOutOfUpdates()
        {
            TestKit.Suite("Telegram: finding his chat");

            // What getUpdates actually answers after he writes to the bot once.
            string json = "{\"ok\":true,\"result\":[{\"update_id\":1,\"message\":{\"message_id\":3,"
                + "\"from\":{\"id\":777,\"is_bot\":false,\"first_name\":\"A\"},"
                + "\"chat\":{\"id\":777,\"first_name\":\"A\",\"type\":\"private\"},"
                + "\"date\":1766000000,\"text\":\"/start\"}}]}";
            string err;
            TestKit.Eq(Tg.ChatFrom(json, out err), "777", "it reads the chat id he wrote from");
            TestKit.Eq(err, "", "and says nothing went wrong");

            // Two chats: the newest wins, because that is the one he just wrote in.
            string two = "{\"ok\":true,\"result\":["
                + "{\"update_id\":1,\"message\":{\"chat\":{\"id\":111,\"type\":\"private\"}}},"
                + "{\"update_id\":2,\"message\":{\"chat\":{\"id\":222,\"type\":\"private\"}}}]}";
            TestKit.Eq(Tg.ChatFrom(two, out err), "222", "the newest message wins");

            // A negative id is a group, and is just as valid.
            string group = "{\"ok\":true,\"result\":[{\"message\":{\"chat\":{\"id\":-1001234567890,"
                + "\"type\":\"supergroup\"}}}]}";
            TestKit.Eq(Tg.ChatFrom(group, out err), "-1001234567890", "a group id survives its minus");

            // He pressed the button before writing to the bot.
            TestKit.Eq(Tg.ChatFrom("{\"ok\":true,\"result\":[]}", out err), "",
                "no messages, no chat id");
            TestKit.Ok(err.Length > 0, "and it says what to do instead of failing silently");

            // Telegram refused the token.
            string bad = "{\"ok\":false,\"error_code\":401,\"description\":\"Unauthorized\"}";
            TestKit.Eq(Tg.ChatFrom(bad, out err), "", "a refused token yields nothing");
            TestKit.Ok(err.IndexOf("Unauthorized") >= 0, "and the refusal is passed on as it came");

            TestKit.Eq(Tg.ChatFrom("", out err), "", "an empty answer yields nothing");
            TestKit.Ok(err.Length > 0, "with a reason");
            TestKit.Eq(Tg.ChatFrom(null, out err), "", "and so does no answer at all");
        }

        // The memo is the thing he will actually read, so it has to name
        // every step - including the one Telegram forces on him (writing to
        // the bot first), which is the step people skip and then call it
        // broken.
        private static void Memo()
        {
            TestKit.Suite("Telegram: the memo");

            string m = Tg.Howto;
            TestKit.Ok(m.IndexOf("@BotFather") >= 0, "it names BotFather");
            TestKit.Ok(m.IndexOf("/newbot") >= 0, "and the command to send him");
            TestKit.Ok(m.IndexOf("Bot token") >= 0, "it says where the token goes, by the caption as drawn");
            TestKit.Ok(m.IndexOf("Settings -> Telegram") >= 0, "and which page and section that field is on");
            TestKit.Ok(m.IndexOf("напиши") >= 0 || m.IndexOf("Напиши") >= 0,
                "it tells him to write to the bot first");
            TestKit.Ok(m.IndexOf("Найти мой чат") >= 0, "it names the button to press");
            TestKit.Ok(m.IndexOf("Unauthorized") >= 0, "and what the usual error means");
            TestKit.Ok(m.IndexOf("ШАГ 1") >= 0 && m.IndexOf("ШАГ 4") >= 0,
                "the steps are numbered, in order");
            TestKit.Ok(m.Length > 400, "and it is a memo, not a hint");
            TestKit.Ok(m.IndexOf("журнал") >= 0 || m.IndexOf("Журнал") >= 0,
                "it says there is a journal and where it lives");
            TestKit.Ok(m.IndexOf("Upload log") >= 0, "it names the upload button as drawn");
            TestKit.Ok(m.IndexOf("Daily summary") >= 0, "it names the summary switch as drawn");
            TestKit.Ok(m.IndexOf("без звука") >= 0, "it says the summary arrives silently");
            TestKit.Ok(m.IndexOf("ники") >= 0 || m.IndexOf("ников") >= 0,
                "it warns the file holds other players' nicknames");
            TestKit.Ok(m.IndexOf("ШАГ 6") >= 0, "the journal is a numbered step too");
        }

        private static void Refusals()
        {
            TestKit.Suite("Telegram: what it refuses to try");

            string err;
            // Not configured is not an error worth a network call.
            TestKit.Ok(!Tg.Send("", "55", "hi", 1000, out err), "no token, no send");
            TestKit.Ok(err.Length > 0, "and it says which half is missing");
            TestKit.Ok(err.IndexOf("токен") >= 0, "naming the token");

            TestKit.Ok(!Tg.Send("123:ABC", "", "hi", 1000, out err), "no chat, no send");
            TestKit.Ok(err.IndexOf("чат") >= 0, "naming the chat");

            TestKit.Ok(!Tg.Send("123:ABC", "55", "", 1000, out err), "and an empty message is not sent");

            TestKit.Ok(!Tg.FindChat("", 1000, out err), "and the button needs a token first");
            TestKit.Ok(err.IndexOf("токен") >= 0, "which it says");
        }
        private static int IndexOf(byte[] hay, byte[] needle)
        {
            for (int i = 0; i + needle.Length <= hay.Length; i++)
            {
                int j = 0;
                while (j < needle.Length && hay[i + j] == needle[j]) j++;
                if (j == needle.Length) return i;
            }
            return -1;
        }

        private static byte[] AllBytes()
        {
            // Every byte value, twice, so any encoding pass mangles it.
            var b = new byte[512];
            for (int i = 0; i < b.Length; i++) b[i] = (byte)(i % 256);
            return b;
        }

        private static void DocumentBodyShape()
        {
            TestKit.Suite("Telegram: the document body");

            byte[] file = AllBytes();
            byte[] body = Tg.DocumentBody(" 424242 ", "log.zip", file, "день", "XBOUNDX");
            string text = Encoding.UTF8.GetString(body);

            TestKit.Ok(text.StartsWith("--XBOUNDX\r\n"), "it opens with the boundary");
            TestKit.Ok(text.EndsWith("\r\n--XBOUNDX--\r\n"), "and ends with the closing delimiter");
            TestKit.Ok(text.IndexOf("name=\"chat_id\"\r\n\r\n424242\r\n") >= 0,
                "chat_id is carried, trimmed");
            TestKit.Ok(text.IndexOf("name=\"document\"; filename=\"log.zip\"") >= 0,
                "the file is under the field name document with its filename");
            TestKit.Ok(text.IndexOf("name=\"caption\"\r\n\r\nдень\r\n") >= 0,
                "the caption is carried, Cyrillic intact");

            // The file is binary: its bytes must sit in the body untouched.
            TestKit.Ok(IndexOf(body, file) >= 0,
                "the file's 512 bytes appear in the body byte for byte");

            byte[] bare = Tg.DocumentBody("5", "a.png", file, null, "B");
            TestKit.Ok(Encoding.UTF8.GetString(bare).IndexOf("caption") < 0,
                "a null caption omits the part");
            bare = Tg.DocumentBody("5", "a.png", file, "", "B");
            TestKit.Ok(Encoding.UTF8.GetString(bare).IndexOf("caption") < 0,
                "and so does an empty one");

            TestKit.Ok(Tg.DocumentBody("5", "a\"b\r\n.png", file, null, "B").Length > 0
                && Encoding.UTF8.GetString(Tg.DocumentBody("5", "a\"b\r\n.png", file, null, "B"))
                    .IndexOf("filename=\"ab.png\"") >= 0,
                "quotes and line breaks cannot escape the filename header");
            TestKit.Ok(Tg.DocumentBody("5", "a.png", null, null, "B").Length > 0,
                "a null file does not throw");

            Tg.Api = "https://api.telegram.org/bot";
            TestKit.Eq(Tg.DocumentUrl(" 1:A "), "https://api.telegram.org/bot1:A/sendDocument",
                "the URL names sendDocument and trims the token");
        }

        private static void DocumentRefusals()
        {
            TestKit.Suite("Telegram: a document it refuses to send");

            // A listener that counts: every refusal must leave it at zero.
            string prefix = "http://127.0.0.1:8782/";
            var listener = new HttpListener();
            listener.Prefixes.Add(prefix);
            try { listener.Start(); }
            catch (Exception ex)
            {
                TestKit.Ok(false, "could not open a local listener: " + ex.Message);
                return;
            }
            int hits = 0;
            var serve = new Thread(delegate()
            {
                while (true)
                {
                    HttpListenerContext ctx;
                    try { ctx = listener.GetContext(); }
                    catch (Exception) { return; }
                    Interlocked.Increment(ref hits);
                    try { ctx.Response.Abort(); } catch (Exception) { }
                }
            });
            serve.IsBackground = true;
            serve.Start();

            string was = Tg.Api;
            Tg.Api = prefix;
            string dir = Path.Combine(Path.GetTempPath(), "poe-tg-doc-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string small = Path.Combine(dir, "small.txt");
                File.WriteAllText(small, "x");
                string big = Path.Combine(dir, "big.bin");
                using (var fs = new FileStream(big, FileMode.Create))
                    fs.SetLength((long)Tg.MaxDocumentBytes + 1);

                string err;
                TestKit.Ok(!Tg.SendDocument("", "55", small, "c", 1000, out err), "no token, no document");
                TestKit.Eq(err, "не заполнен токен бота", "in the existing words");

                TestKit.Ok(!Tg.SendDocument("123:ABC", "", small, "c", 1000, out err), "no chat, no document");
                TestKit.Eq(err, "не найден чат - нажми \"Найти мой чат\"", "in the existing words");

                TestKit.Ok(!Tg.SendDocument("123:ABC", "55", Path.Combine(dir, "nope.zip"), "c", 1000, out err),
                    "a missing file is not sent");
                TestKit.Ok(err.IndexOf("нечего отправлять") >= 0, "and it says there is nothing to send");
                TestKit.Ok(!Tg.SendDocument("123:ABC", "55", "", "c", 1000, out err), "an empty path is not sent");
                TestKit.Ok(err.IndexOf("нечего отправлять") >= 0, "same message");

                TestKit.Ok(!Tg.SendDocument("123:ABC", "55", big, "c", 1000, out err), "an oversized file is not sent");
                TestKit.Ok(err.IndexOf("слишком большой") >= 0 && err.IndexOf("МБ") >= 0,
                    "and the message names the size, got: " + err);

                TestKit.Eq(hits, 0, "none of the five refusals opened a socket");
            }
            finally
            {
                Tg.Api = was;
                try { listener.Stop(); } catch (Exception) { }
                try { listener.Close(); } catch (Exception) { }
                try { Directory.Delete(dir, true); } catch (Exception) { }
            }
        }

        private static void DocumentOverTheWire()
        {
            TestKit.Suite("Telegram: a document over the wire");

            string prefix = "http://127.0.0.1:8783/";
            var listener = new HttpListener();
            listener.Prefixes.Add(prefix);
            try { listener.Start(); }
            catch (Exception ex)
            {
                TestKit.Ok(false, "could not open a local listener: " + ex.Message);
                return;
            }
            byte[] got = new byte[0];
            string ctype = "";
            string where = "";
            var serve = new Thread(delegate()
            {
                while (true)
                {
                    HttpListenerContext ctx;
                    try { ctx = listener.GetContext(); }
                    catch (Exception) { return; }
                    var ms = new MemoryStream();
                    ctx.Request.InputStream.CopyTo(ms);
                    got = ms.ToArray();
                    ctype = ctx.Request.ContentType ?? "";
                    where = ctx.Request.Url.AbsolutePath;
                    byte[] a = Encoding.UTF8.GetBytes("{\"ok\":true,\"result\":{\"message_id\":8}}");
                    ctx.Response.ContentLength64 = a.Length;
                    ctx.Response.OutputStream.Write(a, 0, a.Length);
                    ctx.Response.OutputStream.Close();
                }
            });
            serve.IsBackground = true;
            serve.Start();

            string was = Tg.Api;
            Tg.Api = prefix;
            string dir = Path.Combine(Path.GetTempPath(), "poe-tg-doc-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                byte[] file = AllBytes();
                string path = Path.Combine(dir, "shots.zip");
                File.WriteAllBytes(path, file);

                string err;
                bool ok = Tg.SendDocument("123:ABC", "424242", path, "лог", 5000, out err);
                TestKit.Ok(ok, "the document goes out and comes back accepted, error='" + err + "'");
                TestKit.Eq(where, "/123:ABC/sendDocument", "to sendDocument with the token in the path");
                TestKit.Ok(ctype.StartsWith("multipart/form-data; boundary="), "as multipart, got " + ctype);
                TestKit.Ok(IndexOf(got, file) >= 0, "and the file's bytes arrive unchanged");
                TestKit.Ok(Encoding.UTF8.GetString(got).IndexOf("filename=\"shots.zip\"") >= 0,
                    "under the file's own name, not its path");
            }
            finally
            {
                Tg.Api = was;
                try { listener.Stop(); } catch (Exception) { }
                try { listener.Close(); } catch (Exception) { }
                try { Directory.Delete(dir, true); } catch (Exception) { }
            }
        }

        // ---- buttons, presses and an offset -------------------------------

        private static void KeyboardShape()
        {
            TestKit.Suite("Telegram: the keyboard");

            string k = Tg.Keyboard("a1", "i1", "x1");
            TestKit.Ok(k.IndexOf("\"inline_keyboard\"") >= 0, "it is an inline keyboard");
            TestKit.Ok(k.IndexOf("Ответить и позвать") >= 0, "the first caption, exactly");
            TestKit.Ok(k.IndexOf("\"Позвать\"") >= 0, "the second caption, exactly");
            TestKit.Ok(k.IndexOf("\"Игнор\"") >= 0, "the third caption, exactly");
            TestKit.Ok(k.IndexOf("\"callback_data\":\"a1\"") >= 0
                && k.IndexOf("\"callback_data\":\"i1\"") >= 0
                && k.IndexOf("\"callback_data\":\"x1\"") >= 0, "each button carries its own id");

            // Two rows: [[A,I],[X]]. The row break is the "],[" between them.
            int brk = k.IndexOf("],[", StringComparison.Ordinal);
            TestKit.Ok(brk > 0, "there are two rows");
            TestKit.Ok(k.IndexOf("Ответить и позвать") < brk && k.IndexOf("\"Позвать\"") < brk
                && k.IndexOf("Игнор") > brk, "two buttons on the first row, Игнор alone below");
            TestKit.Eq(k.IndexOf("],[", brk + 1, StringComparison.Ordinal), -1, "and no third row");

            // An id with a quote in it must not break the JSON.
            string odd = Tg.Keyboard("a\"b", "i\\j", "x");
            TestKit.Ok(odd.IndexOf("a\\\"b") >= 0 && odd.IndexOf("i\\\\j") >= 0,
                "quotes and backslashes in an id are escaped");
        }

        private static void ParsingUpdates()
        {
            TestKit.Suite("Telegram: reading updates");
            long next;

            // A press. The nested message carries its own text and chat id, and
            // so does "from": none of them may be taken for the press's own.
            string press = "{\"ok\":true,\"result\":[{\"update_id\":100,\"callback_query\":{"
                + "\"id\":\"4382\",\"from\":{\"id\":777,\"is_bot\":false,\"first_name\":\"A\"},"
                + "\"message\":{\"message_id\":55,\"from\":{\"id\":999,\"is_bot\":true},"
                + "\"chat\":{\"id\":777,\"type\":\"private\"},\"date\":1,"
                + "\"text\":\"Игрок спрашивает: ты тут?\"},"
                + "\"chat_instance\":\"-1\",\"data\":\"i1\"}}]}";
            TgUpdate[] u = Tg.ParseUpdates(press, out next);
            TestKit.Eq(u.Length, 1, "one update");
            TestKit.Eq(u[0].UpdateId, 100L, "its update id");
            TestKit.Eq(u[0].CallbackId, "4382", "the callback id is the query's own, not the message's");
            TestKit.Eq(u[0].Data, "i1", "and the data it carries");
            TestKit.Eq(u[0].ChatId, "777", "the chat comes from the nested message");
            TestKit.Eq(u[0].Text, "", "the nested message text is NOT the press's text");
            TestKit.Eq(next, 101L, "the next offset is the id plus one");

            // A plain message.
            string msg = "{\"ok\":true,\"result\":[{\"update_id\":7,\"message\":{\"message_id\":3,"
                + "\"from\":{\"id\":1},\"chat\":{\"id\":-100500,\"type\":\"supergroup\"},"
                + "\"date\":1,\"text\":\"да, иду \\\"сейчас\\\"\"}}]}";
            u = Tg.ParseUpdates(msg, out next);
            TestKit.Eq(u.Length, 1, "a plain message is one update");
            TestKit.Eq(u[0].Text, "да, иду \"сейчас\"", "its text, unescaped");
            TestKit.Eq(u[0].ChatId, "-100500", "its chat, minus sign kept");
            TestKit.Eq(u[0].CallbackId, "", "and it is not a press");
            TestKit.Eq(u[0].Data, "", "so it has no data");

            // A mixed batch, in order; the highest id decides the offset even
            // when the batch is not sorted.
            string mix = "{\"ok\":true,\"result\":["
                + "{\"update_id\":20,\"message\":{\"chat\":{\"id\":5},\"text\":\"раз\"}},"
                + "{\"update_id\":22,\"callback_query\":{\"id\":\"9\",\"message\":{\"chat\":{\"id\":5},\"text\":\"q\"},\"data\":\"x1\"}},"
                + "{\"update_id\":21,\"message\":{\"chat\":{\"id\":5},\"text\":\"два\"}}]}";
            u = Tg.ParseUpdates(mix, out next);
            TestKit.Eq(u.Length, 3, "all three come back");
            TestKit.Eq(u[0].Text, "раз", "in the order they arrived: first");
            TestKit.Eq(u[1].Data, "x1", "the press second");
            TestKit.Eq(u[2].Text, "два", "the last one last");
            TestKit.Eq(next, 23L, "the offset follows the highest id, not the last");

            // An update type we do not use still moves the offset on, or it
            // would be delivered for ever.
            u = Tg.ParseUpdates("{\"ok\":true,\"result\":[{\"update_id\":30,\"my_chat_member\":{\"chat\":{\"id\":1}}}]}", out next);
            TestKit.Eq(u.Length, 0, "an update of a kind we ignore yields nothing");
            TestKit.Eq(next, 31L, "but the offset passes it");

            // Empty batch: nothing changes. 0 means "keep yours".
            u = Tg.ParseUpdates("{\"ok\":true,\"result\":[]}", out next);
            TestKit.Eq(u.Length, 0, "an empty batch yields nothing");
            TestKit.Eq(next, 0L, "and the two-argument form reports 0, meaning unchanged");
            u = Tg.ParseUpdates("{\"ok\":true,\"result\":[]}", 500L, out next);
            TestKit.Eq(next, 500L, "the offset the caller holds stays as it was");

            // Garbage in every shape: empty array, offset untouched, no throw.
            string[] bad = new string[] {
                null, "", "not json", "{", "{\"ok\":true,\"result\":[{\"update_id\":5,\"message\":{\"chat\":{\"id\":1},\"text\":\"обор",
                press.Substring(0, press.Length - 6),
                "{\"ok\":false,\"error_code\":409,\"description\":\"Conflict\"}" };
            for (int i = 0; i < bad.Length; i++)
            {
                u = Tg.ParseUpdates(bad[i], 500L, out next);
                TestKit.Ok(u != null && u.Length == 0 && next == 500L,
                    "malformed input #" + i + " yields nothing and leaves the offset alone");
            }
        }

        // A 429 is the one refusal that says what to do about itself, and for
        // a long time nothing here read it: the caller was told "Too Many
        // Requests: retry after 5" and asked again at once. The seconds are
        // read out of the description, because the description is the only
        // part of the answer that reaches a caller - so the last check below
        // is the one that matters: a real 429 off a real socket, and the wait
        // read back out of what the program was handed.
        private static void RateLimitWait()
        {
            TestKit.Suite("Telegram: a rate limit says how long to wait");

            TestKit.Ok(Tg.RateLimited("Too Many Requests: retry after 5"),
                "Telegram's own rate wording is recognised");
            TestKit.Ok(!Tg.RateLimited("Bad Request: message to edit not found"),
                "a missing message is not a rate limit");
            TestKit.Ok(!Tg.RateLimited("Telegram отказал"),
                "nor is a body that was not JSON at all");
            TestKit.Ok(!Tg.RateLimited(""), "nor an empty error");
            TestKit.Ok(!Tg.RateLimited(null), "nor no error");

            TestKit.Eq(Tg.RetryAfterMs("Too Many Requests: retry after 5"), 5000,
                "five seconds asked for is five seconds waited");
            TestKit.Eq(Tg.RetryAfterMs("Too Many Requests: retry after 37"), 37000,
                "and so is any other number it names");
            TestKit.Eq(Tg.RetryAfterMs("Too Many Requests"), Tg.RateWaitMs,
                "a rate limit with no number still costs a wait: asking again at once is the one wrong answer");
            TestKit.Eq(Tg.RetryAfterMs("Too Many Requests: retry after 999999999999"), Tg.MaxRateWaitMs,
                "a number longer than Telegram ever asks for is capped, not overflowed");
            TestKit.Eq(Tg.RetryAfterMs("Bad Gateway"), 0,
                "an ordinary failure asks for nothing: the next tick may try at once");
            TestKit.Eq(Tg.RetryAfterMs(null), 0, "and so does no error at all");

            // The whole chain at this layer: Telegram's own 429, off a socket,
            // through the program's own Send, and the wait read back out of
            // the error the caller is given.
            string prefix = "http://127.0.0.1:8769/";          // 8761-8768 are E2ETelegramScenarios2's
            var listener = new HttpListener();
            listener.Prefixes.Add(prefix);
            try { listener.Start(); }
            catch (Exception ex)
            {
                TestKit.Ok(false, "could not open a local listener: " + ex.Message);
                return;
            }
            var serve = new Thread(delegate()
            {
                while (true)
                {
                    HttpListenerContext ctx;
                    try { ctx = listener.GetContext(); }
                    catch (Exception) { return; }
                    try
                    {
                        using (var r = new StreamReader(ctx.Request.InputStream, Encoding.UTF8)) r.ReadToEnd();
                        // As Telegram sends it: the seconds in the body, in the
                        // description and in no header at all.
                        byte[] data = Encoding.UTF8.GetBytes(
                            "{\"ok\":false,\"error_code\":429,\"description\":\"Too Many Requests: retry after 5\""
                            + ",\"parameters\":{\"retry_after\":5}}");
                        ctx.Response.StatusCode = 429;
                        ctx.Response.StatusDescription = "Too Many Requests";
                        ctx.Response.ContentType = "application/json";
                        ctx.Response.ContentLength64 = data.Length;
                        ctx.Response.OutputStream.Write(data, 0, data.Length);
                        ctx.Response.OutputStream.Close();
                    }
                    catch (Exception) { }
                }
            });
            serve.IsBackground = true;
            serve.Start();

            string was = Tg.Api;
            Tg.Api = prefix;
            try
            {
                string error;
                int id;
                bool sent = Tg.Send("123:ABC", "424242", "круг", 4000, true, out id, out error);
                TestKit.Ok(!sent, "a 429 is a send that did not happen");
                TestKit.Eq(error, "Too Many Requests: retry after 5",
                    "and the caller is handed Telegram's own sentence");
                TestKit.Eq(Tg.RetryAfterMs(error), 5000,
                    "which is enough to know how long to leave it alone");
            }
            finally
            {
                Tg.Api = was;
                try { listener.Stop(); } catch (Exception) { }
                try { listener.Close(); } catch (Exception) { }
            }
        }

        private static void ConflictedAndRefusals()
        {
            TestKit.Suite("Telegram: conflict and refusals");

            TestKit.Ok(Tg.Conflicted("Conflict: terminated by other getUpdates request; make sure that only one bot instance is running"),
                "Telegram's own conflict wording is recognised");
            TestKit.Ok(Tg.Conflicted("conflict: terminated by other getUpdates request"), "in any case");
            TestKit.Ok(!Tg.Conflicted("Unauthorized"), "a bad token is not a conflict");
            TestKit.Ok(!Tg.Conflicted("Bad Request: message to edit not found"), "nor a missing message");
            TestKit.Ok(!Tg.Conflicted(""), "nor an empty error");
            TestKit.Ok(!Tg.Conflicted(null), "nor no error");

            string err; int id;
            TestKit.Ok(!Tg.SendWithKeyboard("", "5", "q", Tg.Keyboard("a", "b", "c"), 1000, out id, out err)
                && err == "не заполнен токен бота", "no token, no question - in his words");
            TestKit.Ok(!Tg.SendWithKeyboard("1:A", "", "q", Tg.Keyboard("a", "b", "c"), 1000, out id, out err)
                && err == "не найден чат - нажми \"Найти мой чат\"", "no chat, the same words as Send");
            TestKit.Ok(!Tg.SendWithKeyboard("1:A", "5", " ", Tg.Keyboard("a", "b", "c"), 1000, out id, out err)
                && err == "пустое сообщение", "an empty question is refused");
            TestKit.Ok(!Tg.AnswerCallback("", "9", "x", 1000, out err) && err == "не заполнен токен бота",
                "AnswerCallback needs a token");
            TestKit.Ok(!Tg.AnswerCallback("1:A", "", "x", 1000, out err) && err.Length > 0,
                "and a callback id");
            TestKit.Ok(!Tg.EditMarkup("1:A", "5", 0, "{}", 1000, out err) && err == "нечего править",
                "EditMarkup needs a message");
            TestKit.Ok(!Tg.EditMarkup("", "5", 3, "{}", 1000, out err) && err == "не заполнен токен бота",
                "and a token");
            string raw;
            TestKit.Ok(!Tg.Poll("", 0L, 1000, out raw, out err) && err == "не заполнен токен бота"
                && raw == "", "Poll needs a token and returns no raw text without one");
        }

        // Offsets, the Conflict answer and the press round-trip over a real
        // socket: the listener plays Telegram and records what it was sent.
        private static void PollingOverTheWire()
        {
            TestKit.Suite("Telegram: polling over the wire");

            string prefix = "http://127.0.0.1:8782/";
            var listener = new HttpListener();
            listener.Prefixes.Add(prefix);
            try { listener.Start(); }
            catch (Exception ex)
            {
                TestKit.Ok(false, "could not open a local listener: " + ex.Message);
                return;
            }

            var seen = new List<string>();
            var stop = new ManualResetEvent(false);
            var serve = new Thread(delegate()
            {
                while (!stop.WaitOne(0))
                {
                    HttpListenerContext ctx;
                    try { ctx = listener.GetContext(); }
                    catch (Exception) { return; }

                    string path = ctx.Request.Url.AbsolutePath;
                    string body = "";
                    if (ctx.Request.HasEntityBody)
                        using (var r = new StreamReader(ctx.Request.InputStream, Encoding.UTF8))
                            body = r.ReadToEnd();
                    lock (seen) seen.Add(path + "|" + body);

                    string answer;
                    if (path.EndsWith("/getUpdates") && path.IndexOf("/clash") >= 0)
                    {
                        ctx.Response.StatusCode = 409;
                        answer = "{\"ok\":false,\"error_code\":409,\"description\":"
                            + "\"Conflict: terminated by other getUpdates request; make sure that only one bot instance is running\"}";
                    }
                    else if (path.EndsWith("/getUpdates"))
                        answer = "{\"ok\":true,\"result\":[{\"update_id\":41,\"callback_query\":{\"id\":\"c\",\"message\":{\"chat\":{\"id\":8},\"text\":\"t\"},\"data\":\"i1\"}}]}";
                    else if (path.EndsWith("/sendMessage"))
                        answer = "{\"ok\":true,\"result\":{\"message_id\":77}}";
                    else
                        answer = "{\"ok\":true,\"result\":true}";

                    byte[] data = Encoding.UTF8.GetBytes(answer);
                    ctx.Response.ContentType = "application/json";
                    ctx.Response.ContentLength64 = data.Length;
                    ctx.Response.OutputStream.Write(data, 0, data.Length);
                    ctx.Response.OutputStream.Close();
                }
            });
            serve.IsBackground = true;
            serve.Start();

            string was = Tg.Api;
            Tg.Api = prefix;
            try
            {
                string err, raw;
                bool ok = Tg.Poll("123:ABC", 41L, 6000, out raw, out err);
                TestKit.Ok(ok, "a poll succeeds, error='" + err + "'");
                string last;
                lock (seen) last = seen[seen.Count - 1];
                TestKit.Ok(last.StartsWith("/123:ABC/getUpdates"), "it asked getUpdates, got " + last);
                TestKit.Ok(last.IndexOf("offset=41") >= 0, "with the offset the caller holds");
                TestKit.Ok(last.IndexOf("timeout=") >= 0, "and a long-poll wait");
                long next;
                TgUpdate[] u = Tg.ParseUpdates(raw, out next);
                TestKit.Ok(u.Length == 1 && u[0].Data == "i1" && next == 42L,
                    "the answer parses into the press and moves the offset on");

                // Asking again with that offset is what keeps a press from
                // being delivered twice.
                Tg.Poll("123:ABC", next, 6000, out raw, out err);
                lock (seen) last = seen[seen.Count - 1];
                TestKit.Ok(last.IndexOf("offset=42") >= 0, "the next poll carries the moved offset");

                ok = Tg.Poll("clash", 1L, 6000, out raw, out err);
                TestKit.Ok(!ok, "a 409 is a failure");
                TestKit.Ok(Tg.Conflicted(err), "and it is recognisable as a conflict: " + err);
                TestKit.Ok(err.IndexOf("getUpdates") >= 0, "and readable as Telegram wrote it");

                int id;
                ok = Tg.SendWithKeyboard("123:ABC", "8", "Вопрос?", Tg.Keyboard("a", "i", "x"), 5000, out id, out err);
                TestKit.Ok(ok && id == 77, "the question goes out and its id comes back, error='" + err + "'");
                lock (seen) last = seen[seen.Count - 1];
                TestKit.Ok(last.StartsWith("/123:ABC/sendMessage"), "to sendMessage");
                TestKit.Ok(last.IndexOf("reply_markup=" + Uri.EscapeDataString(Tg.Keyboard("a", "i", "x"))) >= 0,
                    "with the keyboard in the body, Cyrillic intact");

                TestKit.Ok(Tg.AnswerCallback("123:ABC", "c", "Позвал", 5000, out err), "a press is acknowledged");
                lock (seen) last = seen[seen.Count - 1];
                TestKit.Ok(last.StartsWith("/123:ABC/answerCallbackQuery") && last.IndexOf("callback_query_id=c") >= 0,
                    "through answerCallbackQuery");

                TestKit.Ok(Tg.EditMarkup("123:ABC", "8", 77, "", 5000, out err), "buttons can be taken off");
                lock (seen) last = seen[seen.Count - 1];
                TestKit.Ok(last.StartsWith("/123:ABC/editMessageReplyMarkup") && last.IndexOf("message_id=77") >= 0,
                    "through editMessageReplyMarkup");
                TestKit.Ok(last.IndexOf(Uri.EscapeDataString("{\"inline_keyboard\":[]}")) >= 0,
                    "an empty keyboard means an empty inline_keyboard, which removes them");
            }
            finally
            {
                Tg.Api = was;
                stop.Set();
                try { listener.Stop(); } catch (Exception) { }
                try { listener.Close(); } catch (Exception) { }
            }
        }

        // ---- the button sends three days, not one -------------------------

        // The owner's complaint: the journal was "session only", so a button
        // pressed the morning after a session sent a near-empty file. The
        // upload now carries today and the two days before it, and says the
        // span it carries. Nothing is typed and no real chat is reached: a
        // local listener stands in for Telegram.
        private static void UploadSendsThreeDays()
        {
            TestKit.Suite("Telegram: Upload log sends three days");

            string prefix = "http://127.0.0.1:8795/";
            var listener = new HttpListener();
            listener.Prefixes.Add(prefix);
            try { listener.Start(); }
            catch (Exception ex)
            {
                TestKit.Ok(false, "could not open a local listener: " + ex.Message);
                return;
            }

            var bodies = new List<string>();
            var serve = new Thread(delegate()
            {
                while (true)
                {
                    HttpListenerContext ctx;
                    try { ctx = listener.GetContext(); }
                    catch (Exception) { return; }
                    var ms = new MemoryStream();
                    ctx.Request.InputStream.CopyTo(ms);
                    lock (bodies)
                        bodies.Add(ctx.Request.Url.AbsolutePath + "|"
                            + Encoding.UTF8.GetString(ms.ToArray()));
                    byte[] a = Encoding.UTF8.GetBytes("{\"ok\":true,\"result\":{\"message_id\":8}}");
                    ctx.Response.ContentLength64 = a.Length;
                    ctx.Response.OutputStream.Write(a, 0, a.Length);
                    ctx.Response.OutputStream.Close();
                }
            });
            serve.IsBackground = true;
            serve.Start();

            string was = Tg.Api;
            Tg.Api = prefix;
            string root = Path.Combine(Path.GetTempPath(), "poe-tg-up-" + Guid.NewGuid().ToString("N"));
            string dir = Path.Combine(root, "logs");
            string empty = Path.Combine(root, "empty");
            Directory.CreateDirectory(dir);
            Directory.CreateDirectory(empty);
            object form = null;
            try
            {
                DateTime today = new DateTime(2026, 12, 22, 20, 0, 0);
                File.WriteAllText(Journal.FileFor(dir, today.AddDays(-2)), "позавчера\r\n");
                File.WriteAllText(Journal.FileFor(dir, today.AddDays(-1)), "вчера\r\n");
                File.WriteAllText(Journal.FileFor(dir, today), "сегодня\r\n");

                form = Activator.CreateInstance(typeof(MainForm), true);
                string say = (string)Call(form, "UploadSteps", "123:ABC", "424242", dir, today);

                string[] sent;
                lock (bodies) sent = bodies.ToArray();
                TestKit.Eq(sent.Length, 1, "one document went out (no pictures were kept), said: " + say);
                if (sent.Length == 0) return;
                string one = sent[0];
                TestKit.Ok(one.StartsWith("/123:ABC/sendDocument"),
                    "to sendDocument with the token in the path, got " + one);

                int a = one.IndexOf("==== 2026-12-20 ====", StringComparison.Ordinal);
                int b = one.IndexOf("==== 2026-12-21 ====", StringComparison.Ordinal);
                int c = one.IndexOf("==== 2026-12-22 ====", StringComparison.Ordinal);
                TestKit.Ok(a >= 0 && b > a && c > b,
                    "all three days are in the file, oldest first");
                TestKit.Ok(one.IndexOf("позавчера", StringComparison.Ordinal) >= 0,
                    "including the oldest day's lines, not only today's");
                TestKit.Ok(one.IndexOf("Журнал PoE Chat Macro за 2026-12-20 - 2026-12-22",
                    StringComparison.Ordinal) >= 0, "and the caption says the span it carries");
                TestKit.Ok(say.IndexOf("за три дня", StringComparison.Ordinal) >= 0,
                    "the status line says it was three days, got: " + say);

                // A folder with no journal at all: he is told so, and nothing
                // is sent - an empty file would read as "nothing happened".
                lock (bodies) bodies.Clear();
                string none = (string)Call(form, "UploadSteps", "123:ABC", "424242", empty, today);
                TestKit.Eq(none, "Telegram: журнала за последние три дня нет.",
                    "with nothing kept it says so");
                int after;
                lock (bodies) after = bodies.Count;
                TestKit.Eq(after, 0, "and sends nothing at all");
            }
            finally
            {
                Tg.Api = was;
                try { if (form != null) ((IDisposable)form).Dispose(); } catch (Exception) { }
                try { listener.Stop(); } catch (Exception) { }
                try { listener.Close(); } catch (Exception) { }
                try { Directory.Delete(root, true); } catch (Exception) { }
            }
        }

        // getUpdates is the one call this program makes that is MEANT to hang:
        // Telegram holds it for the long-poll timeout. The window that is
        // closing cannot wait that out, so Poll hands the request over the
        // moment it exists and the caller aborts it.
        //
        // The listener here accepts and then answers NOTHING, which is the
        // shape of a long poll that has not come back yet. Without the hand-over
        // this test waits the whole client timeout; with it, the call is back
        // in well under a second. Measured against the fix on 2026-12-24.
        private static void AnAbortedPollComesBackAtOnce()
        {
            TestKit.Suite("Telegram: a poll in the air can be aborted");

            string prefix = "http://127.0.0.1:8783/";
            var listener = new HttpListener();
            listener.Prefixes.Add(prefix);
            try { listener.Start(); }
            catch (Exception ex)
            {
                TestKit.Ok(false, "could not open a local listener: " + ex.Message);
                return;
            }

            // Holds every request open: it reads the body, keeps the context and
            // never writes an answer, so the caller sits in GetResponse.
            var held = new List<HttpListenerContext>();
            var serve = new Thread(delegate()
            {
                while (true)
                {
                    HttpListenerContext ctx;
                    try { ctx = listener.GetContext(); }
                    catch (Exception) { return; }
                    try
                    {
                        if (ctx.Request.HasEntityBody)
                            using (var r = new StreamReader(ctx.Request.InputStream, Encoding.UTF8))
                                r.ReadToEnd();
                    }
                    catch (Exception) { }
                    lock (held) held.Add(ctx);
                }
            });
            serve.IsBackground = true;
            serve.Start();

            string was = Tg.Api;
            Tg.Api = prefix;
            try
            {
                HttpWebRequest[] born = new HttpWebRequest[1];
                var inTheAir = new ManualResetEvent(false);
                string raw = null, error = null;
                bool ok = true;
                var caller = new Thread(delegate()
                {
                    ok = Tg.Poll("111:ABORT", 0, 15000, delegate(HttpWebRequest req)
                    {
                        born[0] = req;
                        inTheAir.Set();
                    }, out raw, out error);
                });
                caller.IsBackground = true;
                caller.Start();

                TestKit.Ok(inTheAir.WaitOne(5000),
                    "Poll hands the request over the moment it exists, before it waits on an answer");
                HttpWebRequest req2 = born[0];
                TestKit.Ok(req2 != null, "and what it hands over is the request itself");

                // It must really be waiting: a poll that had already come back
                // would make the abort below prove nothing.
                TestKit.Ok(caller.IsAlive, "the poll is still in the air against a listener that answers nothing");

                var took = Stopwatch.StartNew();
                if (req2 != null) req2.Abort();
                bool left = caller.Join(3000);
                took.Stop();
                TestKit.Ok(left, "an aborted poll comes back instead of waiting its timeout out");
                TestKit.Ok(left && took.ElapsedMilliseconds < 3000,
                    "and it comes back at once: " + took.ElapsedMilliseconds + " ms, not the 15000 ms of the poll");
                TestKit.Ok(!ok && (error ?? "").Length > 0,
                    "it reports the abort as an ordinary error rather than throwing: " + (error ?? "(none)"));
            }
            finally
            {
                Tg.Api = was;
                lock (held)
                {
                    for (int i = 0; i < held.Count; i++)
                    { try { held[i].Response.Abort(); } catch (Exception) { } }
                    held.Clear();
                }
                try { listener.Stop(); } catch (Exception) { }
                try { listener.Close(); } catch (Exception) { }
            }
        }

        private static object Call(object o, string name, params object[] args)
        {
            foreach (System.Reflection.MethodInfo cand in o.GetType().GetMethods(
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Static
                | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public))
                if (cand.Name == name && cand.GetParameters().Length == args.Length)
                    return cand.Invoke(o, args);
            throw new Exception("no method " + name + "/" + args.Length);
        }
    }
}
