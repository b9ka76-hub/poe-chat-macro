using System;
using System.Collections.Generic;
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
            TestKit.Ok(m.IndexOf("Токен бота") >= 0, "it says where the token goes");
            TestKit.Ok(m.IndexOf("напиши") >= 0 || m.IndexOf("Напиши") >= 0,
                "it tells him to write to the bot first");
            TestKit.Ok(m.IndexOf("Найти мой чат") >= 0, "it names the button to press");
            TestKit.Ok(m.IndexOf("Unauthorized") >= 0, "and what the usual error means");
            TestKit.Ok(m.IndexOf("ШАГ 1") >= 0 && m.IndexOf("ШАГ 4") >= 0,
                "the steps are numbered, in order");
            TestKit.Ok(m.Length > 400, "and it is a memo, not a hint");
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
    }
}
