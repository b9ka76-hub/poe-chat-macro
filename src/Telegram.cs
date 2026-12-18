using System;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;

namespace PoeChatMacro
{
    // The one notice the owner asked for: a Telegram message when the party is
    // full, so he can lie on his phone while the macro spams.
    //
    // Nothing here touches the UI and nothing here throws: every call reports
    // what went wrong through an out parameter, because it is called from the
    // watcher's path and a thread nobody is watching must not die.
    //
    // A bot, not the desktop client: the phone gets the push even with the PC's
    // Telegram closed, and the whole call is one HTTPS POST - the same shape of
    // request the gateway already makes.
    internal static class Tg
    {
        // Telegram's own address. A field, not a const, so the suite can point
        // the whole path at a local listener and exercise the real sockets;
        // nothing in the program ever writes to it.
        public static string Api = "https://api.telegram.org/bot";
        public const int TimeoutMs = 8000;

        // The memo behind the "Как настроить" button. It lives here, next to
        // the code it describes, so the steps and the calls cannot drift
        // apart - and the test below holds it to naming every step.
        public const string Howto =
            "Оповещение в Telegram: что куда нажать\r\n"
            + "======================================\r\n\r\n"
            + "ШАГ 1. Заведи бота.\r\n"
            + "В Telegram найди @BotFather, напиши ему /newbot. Он спросит имя "
            + "бота, потом логин (должен заканчиваться на bot, например "
            + "poe_party_bot). В ответ выдаст токен - длинную строку вида\r\n"
            + "    8123456789:AAHxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxx\r\n\r\n"
            + "ШАГ 2. Вставь токен.\r\n"
            + "Скопируй его целиком в поле \"bot token\" на этой вкладке, рядом "
            + "с галочкой Telegram when the party is full.\r\n\r\n"
            + "ШАГ 3. Напиши своему боту.\r\n"
            + "Открой чат с ним в Telegram и отправь любое сообщение, хоть "
            + "\"привет\". Без этого бот не имеет права писать тебе первым - "
            + "это правило Telegram, обойти его нельзя.\r\n\r\n"
            + "ШАГ 4. Нажми \"Найти мой чат\".\r\n"
            + "Программа сама найдёт твой чат по последнему сообщению и пришлёт "
            + "проверочное. Пришло - всё работает.\r\n\r\n"
            + "ШАГ 5. Поставь галочку.\r\n"
            + "Дальше, когда пати соберётся, в телегу придёт одна строка: "
            + "\"Пати собрана за 1:12\". Один раз за круг, ничего больше.\r\n\r\n"
            + "Если что-то не так:\r\n"
            + "- \"Unauthorized\" - токен скопирован не целиком или не тот;\r\n"
            + "- \"напиши боту любое сообщение\" - пропущен шаг 3;\r\n"
            + "- сообщение не ушло во время забега - причина будет в ленте "
            + "решений на вкладке Basic.\r\n\r\n"
            + "Токен лежит в poe-chat-macro.json рядом с ключом gateway. "
            + "Обновление этот файл не трогает, так что настраивать заново "
            + "после апдейта не нужно.";

        // The message itself. He asked for the time and nothing else - no
        // nicknames - so this is deliberately one line.
        public static string Filled(double seconds)
        {
            int total = (int)Math.Round(seconds);
            if (total < 0) total = 0;
            return "Пати собрана за "
                + (total / 60).ToString(CultureInfo.InvariantCulture) + ":"
                + (total % 60).ToString("00", CultureInfo.InvariantCulture);
        }

        public static string SendUrl(string token)
        {
            return Api + Trim(token) + "/sendMessage";
        }

        public static string UpdatesUrl(string token)
        {
            return Api + Trim(token) + "/getUpdates";
        }

        public static string SendBody(string chat, string text)
        {
            return "chat_id=" + Uri.EscapeDataString(Trim(chat))
                + "&text=" + Uri.EscapeDataString(text == null ? "" : text)
                + "&disable_notification=false";
        }

        // Sends one message. False means it did not go out, and error says why
        // in the owner's own language.
        public static bool Send(string token, string chat, string text, int timeoutMs, out string error)
        {
            error = "";
            if (Trim(token).Length == 0) { error = "не заполнен токен бота"; return false; }
            if (Trim(chat).Length == 0) { error = "не найден чат - нажми \"Найти мой чат\""; return false; }
            if (text == null || text.Trim().Length == 0) { error = "пустое сообщение"; return false; }

            string answer = Post(SendUrl(token), SendBody(chat, text), timeoutMs, out error);
            if (answer == null) return false;
            if (!Ok(answer))
            {
                error = Description(answer);
                return false;
            }
            return true;
        }

        // Finds the chat to write to: whoever wrote to the bot last. That is
        // him, because he was just told to write to it - which is cheaper than
        // making him hunt for a numeric id.
        public static bool FindChat(string token, int timeoutMs, out string error)
        {
            Chat = "";
            error = "";
            if (Trim(token).Length == 0) { error = "не заполнен токен бота"; return false; }

            string answer = Get(UpdatesUrl(token), timeoutMs, out error);
            if (answer == null) return false;

            string id = ChatFrom(answer, out error);
            if (id.Length == 0) return false;
            Chat = id;
            return true;
        }

        // Where FindChat leaves what it found. A field, because the caller is
        // the form and the call is made on a worker thread.
        public static string Chat = "";

        // Pulls the newest chat id out of a getUpdates answer. Written as a
        // scan rather than a deserializer: the reply nests six levels deep and
        // only one number in it matters.
        public static string ChatFrom(string json, out string error)
        {
            error = "";
            if (string.IsNullOrEmpty(json)) { error = "Telegram ничего не ответил"; return ""; }
            if (!Ok(json)) { error = Description(json); return ""; }

            const string key = "\"chat\":{\"id\":";
            string flat = json.Replace(" ", "");
            int at = flat.LastIndexOf(key, StringComparison.Ordinal);
            if (at < 0)
            {
                error = "напиши боту любое сообщение и нажми ещё раз";
                return "";
            }

            int i = at + key.Length;
            var sb = new StringBuilder();
            if (i < flat.Length && flat[i] == '-') { sb.Append('-'); i++; }
            while (i < flat.Length && flat[i] >= '0' && flat[i] <= '9') { sb.Append(flat[i]); i++; }

            string id = sb.ToString();
            if (id.Length == 0 || id == "-")
            {
                error = "непонятный ответ Telegram";
                return "";
            }
            return id;
        }

        private static bool Ok(string json)
        {
            if (json == null) return false;
            return json.Replace(" ", "").IndexOf("\"ok\":true", StringComparison.Ordinal) >= 0;
        }

        // Telegram says why it refused in "description"; passing it on as it
        // came is more use than a wording of our own.
        private static string Description(string json)
        {
            if (json == null) return "Telegram ничего не ответил";
            const string key = "\"description\":\"";
            int at = json.IndexOf(key, StringComparison.Ordinal);
            if (at < 0) return "Telegram отказал";
            int from = at + key.Length;
            int to = json.IndexOf('"', from);
            if (to <= from) return "Telegram отказал";
            return json.Substring(from, to - from);
        }

        private static string Trim(string s)
        {
            return s == null ? "" : s.Trim();
        }

        private static string Post(string url, string body, int timeoutMs, out string error)
        {
            error = "";
            try
            {
                Tls();
                var req = (HttpWebRequest)WebRequest.Create(url);
                req.Method = "POST";
                req.ContentType = "application/x-www-form-urlencoded";
                req.Timeout = timeoutMs;
                req.ReadWriteTimeout = timeoutMs;
                req.UserAgent = "PoEChatMacro";
                byte[] data = Encoding.UTF8.GetBytes(body);
                req.ContentLength = data.Length;
                using (Stream s = req.GetRequestStream()) s.Write(data, 0, data.Length);
                return Read(req);
            }
            catch (WebException ex) { return Failed(ex, out error); }
            catch (Exception ex) { error = ex.Message; return null; }
        }

        private static string Get(string url, int timeoutMs, out string error)
        {
            error = "";
            try
            {
                Tls();
                var req = (HttpWebRequest)WebRequest.Create(url);
                req.Method = "GET";
                req.Timeout = timeoutMs;
                req.ReadWriteTimeout = timeoutMs;
                req.UserAgent = "PoEChatMacro";
                return Read(req);
            }
            catch (WebException ex) { return Failed(ex, out error); }
            catch (Exception ex) { error = ex.Message; return null; }
        }

        private static string Read(HttpWebRequest req)
        {
            using (var resp = (HttpWebResponse)req.GetResponse())
            using (var r = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                return r.ReadToEnd();
        }

        // Telegram answers a bad token with 401 and a body that says why, and
        // .NET turns that into an exception - so the body is worth reading.
        private static string Failed(WebException ex, out string error)
        {
            error = ex.Message;
            try
            {
                if (ex.Response != null)
                {
                    using (var r = new StreamReader(ex.Response.GetResponseStream(), Encoding.UTF8))
                    {
                        string body = r.ReadToEnd();
                        if (body.Length > 0)
                        {
                            error = Description(body);
                            return null;
                        }
                    }
                }
            }
            catch (Exception) { }
            return null;
        }

        // .NET 4.0 offers TLS 1.0 by default and Telegram refuses it, exactly
        // as the gateway does. 3072 is Tls12 as a number: the in-box reference
        // assemblies predate the name.
        private static void Tls()
        {
            try
            {
                ServicePointManager.SecurityProtocol =
                    ServicePointManager.SecurityProtocol | (SecurityProtocolType)3072;
            }
            catch (NotSupportedException) { }
        }
    }
}
