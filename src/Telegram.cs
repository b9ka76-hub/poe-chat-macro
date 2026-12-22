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
        // Nobody is waiting on the round message, and a timeout costs him the
        // state of it - measured on his own evening: three "Время ожидания
        // операции истекло" in a row, on a link that answered in 0.18 s a
        // minute later. So the background writes wait longer and try twice.
        public const int SlowMs = 20000;
        public const int RetryMs = 2000;
        // Telegram lets a bot upload 50 MB; 45 keeps clear of the edge.
        public const int MaxDocumentBytes = 47185920;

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
            + "Скопируй его целиком в поле \"Токен бота\" на этой вкладке, рядом "
            + "с галочкой \"Писать, когда пати собрана\".\r\n\r\n"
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
            + "ШАГ 6. Журнал и сводка (по желанию).\r\n"
            + "Программа всегда пишет журнал: папка logs рядом с exe, файл "
            + "journal-ДАТА.txt, по строке на событие - что прочитала, что "
            + "решила, кого позвала, что показал экран. Включать его не "
            + "нужно. Галочка \"Daily summary in Telegram\" раз в сутки "
            + "присылает цифры за прошлый день одним сообщением, без звука, "
            + "и только числа. Кнопка \"Upload log\" присылает сам журнал "
            + "(и архив с картинками калибровок, если они есть) в чат бота - "
            + "его можно просто переслать. Осторожно: в журнале ники других "
            + "игроков и их сообщения, он уходит только в твой чат с ботом.\r\n\r\n"
            + "Если что-то не так:\r\n"
            + "- \"Unauthorized\" - токен скопирован не целиком или не тот;\r\n"
            + "- \"напиши боту любое сообщение\" - пропущен шаг 3;\r\n"
            + "- сообщение не ушло во время забега - причина будет в ленте "
            + "решений на вкладке Basic.\r\n\r\n"
            + "В чате бота всегда не больше двух сообщений: одно про круг, "
            + "оно правится на месте и молчит, и одно про собранную пати - "
            + "вот оно и приходит уведомлением, а на следующем START "
            + "удаляется.\r\n\r\n"
            + "Токен лежит в poe-chat-macro.json рядом с ключом gateway. "
            + "Обновление этот файл не трогает, так что настраивать заново "
            + "после апдейта не нужно.";

        // The message itself. He asked for the time and nothing else - no
        // nicknames - so this is deliberately one line.
        public static string Filled(double seconds)
        {
            return "Пати собрана за " + Mmss(seconds);
        }

        // The round message: one line on where the round stands, one on the
        // counts. Built here, next to everything else that goes over the wire,
        // so the suite can hold it to its wording.
        //
        // onlyGameFull leaves the slot count out, because in that mode it
        // stops nothing and "Позвано: 6 из 5" reads as a bug rather than as
        // the owner's own setting.
        public static string Status(double seconds, bool running, bool partyFull,
                                    int invited, int slots, int arrived, bool onlyGameFull)
        {
            if (seconds < 0 && !running) return "Круг не начат";

            string head;
            if (partyFull) head = Filled(seconds);
            else if (running) head = "Круг идёт " + Mmss(seconds);
            else head = "Круг остановлен, шёл " + Mmss(seconds);

            // The limit is printed next to the number it actually limits. With
            // the game deciding, invites are unbounded and the party size is
            // what ends the round, so "из N" belongs there instead.
            string count = onlyGameFull
                ? "Позвано: " + invited.ToString(CultureInfo.InvariantCulture)
                    + ", в пати: " + arrived.ToString(CultureInfo.InvariantCulture)
                    + " из " + slots.ToString(CultureInfo.InvariantCulture)
                : "Позвано: " + invited.ToString(CultureInfo.InvariantCulture)
                    + " из " + slots.ToString(CultureInfo.InvariantCulture)
                    + ", в пати: " + arrived.ToString(CultureInfo.InvariantCulture);

            return head + "\r\n" + count;
        }

        private static string Mmss(double seconds)
        {
            int total = (int)Math.Round(seconds);
            if (total < 0) total = 0;
            return (total / 60).ToString(CultureInfo.InvariantCulture) + ":"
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

        public static string EditUrl(string token)
        {
            return Api + Trim(token) + "/editMessageText";
        }

        public static string DocumentUrl(string token)
        {
            return Api + Trim(token) + "/sendDocument";
        }

        public static string DeleteUrl(string token)
        {
            return Api + Trim(token) + "/deleteMessage";
        }

        // silent is for the round message: an edit never notifies, but
        // CREATING it does, and it is created on the first round and again
        // whenever he deletes it by hand. Only the full-party push is meant to
        // reach his phone.
        public static string SendBody(string chat, string text, bool silent)
        {
            return "chat_id=" + Uri.EscapeDataString(Trim(chat))
                + "&text=" + Uri.EscapeDataString(text == null ? "" : text)
                + "&disable_notification=" + (silent ? "true" : "false");
        }

        // Sends one message. False means it did not go out, and error says why
        // in the owner's own language.
        public static bool Send(string token, string chat, string text, int timeoutMs, out string error)
        {
            int ignored;
            return Send(token, chat, text, timeoutMs, false, out ignored, out error);
        }

        public static bool Send(string token, string chat, string text, int timeoutMs,
                                out int messageId, out string error)
        {
            return Send(token, chat, text, timeoutMs, false, out messageId, out error);
        }

        // id comes back through the caller's own variable, never through a
        // shared field: two sends can be in the air at once (the round message
        // and the full-party push), and a static would let them swap ids - the
        // round edits would then rewrite the push and the next round would
        // delete the wrong message.
        public static bool Send(string token, string chat, string text, int timeoutMs,
                                bool silent, out int messageId, out string error)
        {
            messageId = 0;
            error = "";
            if (Trim(token).Length == 0) { error = "не заполнен токен бота"; return false; }
            if (Trim(chat).Length == 0) { error = "не найден чат - нажми \"Найти мой чат\""; return false; }
            if (text == null || text.Trim().Length == 0) { error = "пустое сообщение"; return false; }

            string answer = Post(SendUrl(token), SendBody(chat, text, silent), timeoutMs, out error);
            if (answer == null) return false;
            if (!Ok(answer))
            {
                error = Description(answer);
                return false;
            }
            messageId = IdFrom(answer);
            return true;
        }

        // Rewrites the round message in place. Silent for the owner: an edit
        // raises no notification, which is the whole reason it is an edit.
        public static bool Edit(string token, string chat, int messageId, string text,
                                int timeoutMs, out string error)
        {
            error = "";
            if (Trim(token).Length == 0) { error = "не заполнен токен бота"; return false; }
            if (Trim(chat).Length == 0) { error = "не найден чат"; return false; }
            if (messageId <= 0) { error = "нечего править"; return false; }
            if (text == null || text.Trim().Length == 0) { error = "пустое сообщение"; return false; }

            string body = "chat_id=" + Uri.EscapeDataString(Trim(chat))
                + "&message_id=" + messageId.ToString(CultureInfo.InvariantCulture)
                + "&text=" + Uri.EscapeDataString(text);
            string answer = Post(EditUrl(token), body, timeoutMs, out error);
            if (answer == null) return false;
            if (!Ok(answer)) { error = Description(answer); return false; }
            return true;
        }

        // Takes the full-party message away when the next round starts. A bot
        // may only delete its own message for 48 hours, so a round two days
        // later simply leaves it - see Gone().
        public static bool Delete(string token, string chat, int messageId,
                                  int timeoutMs, out string error)
        {
            error = "";
            if (Trim(token).Length == 0) { error = "не заполнен токен бота"; return false; }
            if (Trim(chat).Length == 0) { error = "не найден чат"; return false; }
            if (messageId <= 0) { error = "нечего удалять"; return false; }

            string body = "chat_id=" + Uri.EscapeDataString(Trim(chat))
                + "&message_id=" + messageId.ToString(CultureInfo.InvariantCulture);
            string answer = Post(DeleteUrl(token), body, timeoutMs, out error);
            if (answer == null) return false;
            if (!Ok(answer)) { error = Description(answer); return false; }
            return true;
        }

        // The upload body, built by hand as bytes: the file is a PNG or a zip
        // and must reach Telegram without passing through any encoding. Only
        // the text parts are UTF-8; the file is copied in raw. A caption that
        // is null or empty leaves its part out.
        public static byte[] DocumentBody(string chat, string fileName, byte[] file,
                                          string caption, string boundary)
        {
            var ms = new MemoryStream();
            string name = (fileName == null ? "" : fileName)
                .Replace("\"", "").Replace("\r", "").Replace("\n", "");
            Part(ms, "--" + boundary + "\r\nContent-Disposition: form-data; name=\"chat_id\"\r\n\r\n"
                + Trim(chat) + "\r\n");
            if (!string.IsNullOrEmpty(caption))
                Part(ms, "--" + boundary + "\r\nContent-Disposition: form-data; name=\"caption\"\r\n\r\n"
                    + caption + "\r\n");
            Part(ms, "--" + boundary + "\r\nContent-Disposition: form-data; name=\"document\"; filename=\""
                + name + "\"\r\nContent-Type: application/octet-stream\r\n\r\n");
            if (file != null) ms.Write(file, 0, file.Length);
            Part(ms, "\r\n--" + boundary + "--\r\n");
            return ms.ToArray();
        }

        private static void Part(MemoryStream ms, string text)
        {
            byte[] b = Encoding.UTF8.GetBytes(text);
            ms.Write(b, 0, b.Length);
        }

        // Sends a file as a document. Every refusal is decided before a socket
        // is opened; failures after that come back through error, never as a
        // throw.
        public static bool SendDocument(string token, string chat, string path, string caption,
                                        int timeoutMs, out string error)
        {
            error = "";
            if (Trim(token).Length == 0) { error = "не заполнен токен бота"; return false; }
            if (Trim(chat).Length == 0) { error = "не найден чат - нажми \"Найти мой чат\""; return false; }

            byte[] file;
            string name;
            try
            {
                if (string.IsNullOrEmpty(path) || !File.Exists(path))
                {
                    error = "нечего отправлять - файла нет";
                    return false;
                }
                long size = new FileInfo(path).Length;
                if (size > MaxDocumentBytes)
                {
                    error = "файл слишком большой: "
                        + (size / 1048576).ToString(CultureInfo.InvariantCulture)
                        + " МБ, Telegram принимает до "
                        + (MaxDocumentBytes / 1048576).ToString(CultureInfo.InvariantCulture) + " МБ";
                    return false;
                }
                file = File.ReadAllBytes(path);
                name = Path.GetFileName(path);
            }
            catch (Exception ex) { error = "не прочитать файл: " + ex.Message; return false; }

            string boundary = "----poe" + Guid.NewGuid().ToString("N");
            byte[] body = DocumentBody(chat, name, file, caption, boundary);
            string answer = PostBytes(DocumentUrl(token), body,
                "multipart/form-data; boundary=" + boundary, timeoutMs, out error);
            if (answer == null) return false;
            if (!Ok(answer)) { error = Description(answer); return false; }
            return true;
        }

        // The message is not there any more - he deleted it by hand, or it is
        // older than the 48 hours a bot may reach back. Not worth telling him
        // about: the program just starts a new one.
        public static bool Gone(string error)
        {
            if (string.IsNullOrEmpty(error)) return false;
            return error.IndexOf("not found", StringComparison.OrdinalIgnoreCase) >= 0
                || error.IndexOf("message to delete", StringComparison.OrdinalIgnoreCase) >= 0
                || error.IndexOf("message can't be deleted", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        // Telegram refuses an edit that would change nothing. After a restart
        // the program does not remember what it last wrote, so it will ask for
        // exactly that - and being told "no change" means the message already
        // says the right thing.
        public static bool Unchanged(string error)
        {
            if (string.IsNullOrEmpty(error)) return false;
            return error.IndexOf("not modified", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        // The id Telegram reports for a message it just accepted.
        public static int IdFrom(string json)
        {
            if (string.IsNullOrEmpty(json)) return 0;
            const string key = "\"message_id\":";
            string flat = json.Replace(" ", "");
            int at = flat.IndexOf(key, StringComparison.Ordinal);
            if (at < 0) return 0;
            int i = at + key.Length;
            var sb = new StringBuilder();
            while (i < flat.Length && flat[i] >= '0' && flat[i] <= '9') { sb.Append(flat[i]); i++; }
            int id;
            if (!int.TryParse(sb.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out id))
                return 0;
            return id;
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
            return PostBytes(url, Encoding.UTF8.GetBytes(body),
                "application/x-www-form-urlencoded", timeoutMs, out error);
        }

        private static string PostBytes(string url, byte[] data, string contentType,
                                        int timeoutMs, out string error)
        {
            error = "";
            try
            {
                Tls();
                var req = (HttpWebRequest)WebRequest.Create(url);
                req.Method = "POST";
                req.ContentType = contentType;
                req.Timeout = timeoutMs;
                req.ReadWriteTimeout = timeoutMs;
                req.UserAgent = "PoEChatMacro";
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
