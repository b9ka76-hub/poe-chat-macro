using System;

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
            string body = Tg.SendBody("55", "Пати собрана за 1:12");
            TestKit.Ok(body.IndexOf("chat_id=55") >= 0, "the chat id is in the body");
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
            TestKit.Ok(m.IndexOf("bot token") >= 0, "it says where the token goes");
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
