using System;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;

namespace PoeChatMacro
{
    // One thing Telegram handed us: a button press (CallbackId and Data set) or
    // a plain message (Text set). ChatId is the chat it came from.
    internal struct TgUpdate
    {
        public long UpdateId;
        public string CallbackId, Data, Text, ChatId;
    }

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
            + "Скопируй его целиком в поле \"Bot token\": Settings -> Telegram, "
            + "под галочкой \"Telegram when the party is full\".\r\n\r\n"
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
            + "решений на Session.\r\n\r\n"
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

        // ---- questions: buttons, presses, and the one poller ----------------

        // The three buttons under a question: two on the first row, Игнор alone
        // below it. The ids ride in callback_data and come back with the press;
        // Telegram caps them at 64 bytes, which is the caller's to respect.
        public static string Keyboard(string idAnswer, string idInvite, string idIgnore)
        {
            return "{\"inline_keyboard\":[["
                + Button("Ответить и позвать", idAnswer) + ","
                + Button("Позвать", idInvite) + "],["
                + Button("Игнор", idIgnore) + "]]}";
        }

        private static string Button(string caption, string data)
        {
            return "{\"text\":\"" + JsonEsc(caption) + "\",\"callback_data\":\"" + JsonEsc(data) + "\"}";
        }

        // Only what can occur in our own captions and ids. Cyrillic goes out as
        // it is: the body is UTF-8 and percent-encoded on its way, like the text.
        private static string JsonEsc(string s)
        {
            if (s == null) return "";
            var sb = new StringBuilder();
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c == '"') sb.Append("\\\"");
                else if (c == '\\') sb.Append("\\\\");
                else if (c < ' ') sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                else sb.Append(c);
            }
            return sb.ToString();
        }

        public static string AnswerUrl(string token)
        {
            return Api + Trim(token) + "/answerCallbackQuery";
        }

        public static string MarkupUrl(string token)
        {
            return Api + Trim(token) + "/editMessageReplyMarkup";
        }

        // A question with its buttons. Not silent: it is meant to reach his phone.
        public static bool SendWithKeyboard(string token, string chat, string text, string keyboard,
                                            int timeoutMs, out int messageId, out string error)
        {
            messageId = 0;
            error = "";
            if (Trim(token).Length == 0) { error = "не заполнен токен бота"; return false; }
            if (Trim(chat).Length == 0) { error = "не найден чат - нажми \"Найти мой чат\""; return false; }
            if (text == null || text.Trim().Length == 0) { error = "пустое сообщение"; return false; }

            string body = SendBody(chat, text, false);
            if (!string.IsNullOrEmpty(keyboard))
                body += "&reply_markup=" + Uri.EscapeDataString(keyboard);
            string answer = Post(SendUrl(token), body, timeoutMs, out error);
            if (answer == null) return false;
            if (!Ok(answer)) { error = Description(answer); return false; }
            messageId = IdFrom(answer);
            return true;
        }

        // Tells Telegram a press arrived, which stops the spinner on the button.
        // text, if any, shows to him as a short toast.
        public static bool AnswerCallback(string token, string callbackId, string text,
                                          int timeoutMs, out string error)
        {
            error = "";
            if (Trim(token).Length == 0) { error = "не заполнен токен бота"; return false; }
            if (Trim(callbackId).Length == 0) { error = "нечего подтверждать"; return false; }

            string body = "callback_query_id=" + Uri.EscapeDataString(Trim(callbackId));
            if (!string.IsNullOrEmpty(text)) body += "&text=" + Uri.EscapeDataString(text);
            string answer = Post(AnswerUrl(token), body, timeoutMs, out error);
            if (answer == null) return false;
            if (!Ok(answer)) { error = Description(answer); return false; }
            return true;
        }

        // Swaps the buttons under a message. An empty keyboard takes them off.
        public static bool EditMarkup(string token, string chat, int messageId, string keyboard,
                                      int timeoutMs, out string error)
        {
            error = "";
            if (Trim(token).Length == 0) { error = "не заполнен токен бота"; return false; }
            if (Trim(chat).Length == 0) { error = "не найден чат"; return false; }
            if (messageId <= 0) { error = "нечего править"; return false; }

            string markup = string.IsNullOrEmpty(keyboard) ? "{\"inline_keyboard\":[]}" : keyboard;
            string body = "chat_id=" + Uri.EscapeDataString(Trim(chat))
                + "&message_id=" + messageId.ToString(CultureInfo.InvariantCulture)
                + "&reply_markup=" + Uri.EscapeDataString(markup);
            string answer = Post(MarkupUrl(token), body, timeoutMs, out error);
            if (answer == null) return false;
            if (!Ok(answer)) { error = Description(answer); return false; }
            return true;
        }

        // One long poll. Telegram lets a bot hold exactly one getUpdates at a
        // time - a second one kills the first with "Conflict" - so there must be
        // one caller, and it must pass the offset it got from ParseUpdates: an
        // update below the offset is confirmed and never comes again, which is
        // what keeps one press from inviting a player twice.
        //
        // The wait on Telegram's side is the timeout minus a margin, so the
        // answer arrives before our own socket gives up. Nothing is locked here.
        public static bool Poll(string token, long offset, int timeoutMs, out string raw, out string error)
        {
            return Poll(token, offset, timeoutMs, null, out raw, out error);
        }

        // The same, with the request handed to `born` the moment it exists.
        // getUpdates is the one call this program makes that is MEANT to hang:
        // Telegram holds it for the long-poll timeout, twelve seconds of the
        // fifteen below. A window that is closing cannot wait that out, so the
        // caller keeps the request and aborts it - the thread then comes back
        // with a WebException, which Failed() turns into an ordinary error,
        // and the loop sees it was asked to stop.
        public static bool Poll(string token, long offset, int timeoutMs,
                                Action<HttpWebRequest> born, out string raw, out string error)
        {
            raw = "";
            error = "";
            if (Trim(token).Length == 0) { error = "не заполнен токен бота"; return false; }

            int wait = timeoutMs / 1000 - 3;
            if (wait < 0) wait = 0;
            if (wait > 50) wait = 50;
            string body = "offset=" + offset.ToString(CultureInfo.InvariantCulture)
                + "&timeout=" + wait.ToString(CultureInfo.InvariantCulture)
                + "&allowed_updates=" + Uri.EscapeDataString("[\"message\",\"callback_query\"]");
            string answer = Post(UpdatesUrl(token), body, timeoutMs, born, out error);
            if (answer == null) return false;
            if (!Ok(answer)) { error = Description(answer); return false; }
            raw = answer;
            return true;
        }

        // Somebody else is on getUpdates - a second copy of the program, or this
        // one racing itself. The caller should back off, not retry at once.
        public static bool Conflicted(string error)
        {
            if (string.IsNullOrEmpty(error)) return false;
            return error.StartsWith("Conflict", StringComparison.OrdinalIgnoreCase)
                || error.IndexOf("terminated by other", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        public static TgUpdate[] ParseUpdates(string json, out long nextOffset)
        {
            return ParseUpdates(json, 0L, out nextOffset);
        }

        // Reads a getUpdates answer. current is the offset the caller holds;
        // it comes back unchanged when there is nothing new or the text is
        // malformed or cut short (the two-argument form passes 0, "unchanged").
        // The scan is structural: a key is only taken at its own depth, because
        // a press nests the message it sits under, with a "text" and a chat id
        // of its own that are not the press's.
        public static TgUpdate[] ParseUpdates(string json, long current, out long nextOffset)
        {
            nextOffset = current;
            var none = new TgUpdate[0];
            try
            {
                if (string.IsNullOrEmpty(json)) return none;
                int a = SkipWs(json, 0);
                if (a >= json.Length || json[a] != '{') return none;
                int end = Span(json, a);
                if (end < 0 || SkipWs(json, end) != json.Length) return none;
                if (Field(json, "ok") != "true") return none;
                string result = Field(json, "result");
                if (result == null || result.Length == 0 || result[0] != '[') return none;
                var items = Elements(result);
                if (items == null) return none;

                var list = new System.Collections.Generic.List<TgUpdate>();
                long top = -1;
                for (int i = 0; i < items.Count; i++)
                {
                    long id;
                    if (!long.TryParse(Field(items[i], "update_id") ?? "", NumberStyles.Integer,
                        CultureInfo.InvariantCulture, out id)) continue;
                    if (id > top) top = id;

                    var u = new TgUpdate();
                    u.UpdateId = id;
                    u.CallbackId = ""; u.Data = ""; u.Text = ""; u.ChatId = "";
                    string cb = Field(items[i], "callback_query");
                    string msg = Field(items[i], "message");
                    if (cb != null && cb.Length > 0 && cb[0] == '{')
                    {
                        u.CallbackId = Str(Field(cb, "id"));
                        u.Data = Str(Field(cb, "data"));
                        u.ChatId = ChatOf(Field(cb, "message"));
                        if (u.CallbackId.Length > 0) list.Add(u);
                    }
                    else if (msg != null && msg.Length > 0 && msg[0] == '{')
                    {
                        u.Text = Str(Field(msg, "text"));
                        u.ChatId = ChatOf(msg);
                        if (u.ChatId.Length > 0) list.Add(u);
                    }
                }
                if (top >= 0 && top + 1 > current) nextOffset = top + 1;
                return list.ToArray();
            }
            catch (Exception)
            {
                nextOffset = current;
                return none;
            }
        }

        private static string ChatOf(string message)
        {
            if (message == null) return "";
            string chat = Field(message, "chat");
            if (chat == null) return "";
            long id;
            if (!long.TryParse(Field(chat, "id") ?? "", NumberStyles.Integer,
                CultureInfo.InvariantCulture, out id)) return "";
            return id.ToString(CultureInfo.InvariantCulture);
        }

        private static int SkipWs(string s, int i)
        {
            while (i < s.Length && (s[i] == ' ' || s[i] == '\t' || s[i] == '\r' || s[i] == '\n')) i++;
            return i;
        }

        // Where the JSON value that starts at i ends (exclusive), or -1 if the
        // text runs out first. Strings are skipped whole, so a brace or a quote
        // inside a message cannot unbalance the scan.
        private static int Span(string s, int i)
        {
            if (i >= s.Length) return -1;
            char c = s[i];
            if (c == '"') return StringEnd(s, i);
            if (c == '{' || c == '[')
            {
                int depth = 0;
                while (i < s.Length)
                {
                    c = s[i];
                    if (c == '"')
                    {
                        i = StringEnd(s, i);
                        if (i < 0) return -1;
                        continue;
                    }
                    if (c == '{' || c == '[') depth++;
                    else if (c == '}' || c == ']')
                    {
                        depth--;
                        if (depth == 0) return i + 1;
                    }
                    i++;
                }
                return -1;
            }
            int j = i;
            while (j < s.Length && ",}] \t\r\n".IndexOf(s[j]) < 0) j++;
            return j > i ? j : -1;
        }

        private static int StringEnd(string s, int i)
        {
            i++;
            while (i < s.Length)
            {
                if (s[i] == '\\') { i += 2; continue; }
                if (s[i] == '"') return i + 1;
                i++;
            }
            return -1;
        }

        // The raw value of a key at the top level of an object, or null.
        private static string Field(string obj, string key)
        {
            if (obj == null) return null;
            int i = SkipWs(obj, 0);
            if (i >= obj.Length || obj[i] != '{') return null;
            i++;
            while (true)
            {
                i = SkipWs(obj, i);
                if (i >= obj.Length || obj[i] != '"') return null;
                int ke = StringEnd(obj, i);
                if (ke < 0) return null;
                string name = Unescape(obj.Substring(i + 1, ke - i - 2));
                i = SkipWs(obj, ke);
                if (i >= obj.Length || obj[i] != ':') return null;
                i = SkipWs(obj, i + 1);
                int ve = Span(obj, i);
                if (ve < 0) return null;
                if (name == key) return obj.Substring(i, ve - i);
                i = SkipWs(obj, ve);
                if (i >= obj.Length || obj[i] != ',') return null;
                i++;
            }
        }

        // The raw elements of an array, or null if it is cut short.
        private static System.Collections.Generic.List<string> Elements(string arr)
        {
            var list = new System.Collections.Generic.List<string>();
            int i = SkipWs(arr, 0);
            if (i >= arr.Length || arr[i] != '[') return null;
            i = SkipWs(arr, i + 1);
            if (i < arr.Length && arr[i] == ']') return list;
            while (true)
            {
                i = SkipWs(arr, i);
                int e = Span(arr, i);
                if (e < 0) return null;
                list.Add(arr.Substring(i, e - i));
                i = SkipWs(arr, e);
                if (i >= arr.Length) return null;
                if (arr[i] == ']') return list;
                if (arr[i] != ',') return null;
                i++;
            }
        }

        // A raw JSON string value, unquoted and unescaped; anything else is "".
        private static string Str(string raw)
        {
            if (raw == null || raw.Length < 2 || raw[0] != '"') return "";
            return Unescape(raw.Substring(1, raw.Length - 2));
        }

        private static string Unescape(string s)
        {
            if (s.IndexOf('\\') < 0) return s;
            var sb = new StringBuilder();
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c != '\\' || i + 1 >= s.Length) { sb.Append(c); continue; }
                char n = s[++i];
                if (n == 'n') sb.Append('\n');
                else if (n == 'r') sb.Append('\r');
                else if (n == 't') sb.Append('\t');
                else if (n == 'b') sb.Append('\b');
                else if (n == 'f') sb.Append('\f');
                else if (n == 'u' && i + 4 < s.Length)
                {
                    int code;
                    if (int.TryParse(s.Substring(i + 1, 4), NumberStyles.HexNumber,
                        CultureInfo.InvariantCulture, out code))
                    {
                        sb.Append((char)code);
                        i += 4;
                    }
                    else sb.Append('u');
                }
                else sb.Append(n);
            }
            return sb.ToString();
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

        // Telegram holds a bot to about one message a second per chat, and when
        // it has had enough it says so AND says for how long: 429, the
        // description "Too Many Requests: retry after 5", and the same number
        // again as parameters.retry_after in the body. Asking again before that
        // is up is what makes it hold the chat longer, so the caller must wait.
        public static bool RateLimited(string error)
        {
            if (string.IsNullOrEmpty(error)) return false;
            return error.IndexOf("Too Many Requests", StringComparison.OrdinalIgnoreCase) >= 0
                || error.IndexOf(RetryKey, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        // What a rate limit costs when Telegram names no number we can read:
        // asking again at once is the one answer that is certainly wrong.
        public const int RateWaitMs = 5000;
        // And the longest wait that is a number rather than a misreading: an
        // hour is the longest Telegram asks for.
        public const int MaxRateWaitMs = 3600000;

        // How long Telegram asked to be left alone, in milliseconds; 0 when it
        // asked nothing of the kind. The number is read out of the description,
        // which is what every call here hands back - it carries the same
        // seconds as parameters.retry_after, and the body is gone by then.
        public static int RetryAfterMs(string error)
        {
            if (!RateLimited(error)) return 0;
            int seconds = RetryAfterSeconds(error);
            if (seconds <= 0) return RateWaitMs;
            if (seconds > MaxRateWaitMs / 1000) return MaxRateWaitMs;
            return seconds * 1000;
        }

        private const string RetryKey = "retry after";

        // The digits after "retry after", or 0 when there are none. Nine at
        // most: a longer run of them is not a number of seconds.
        private static int RetryAfterSeconds(string error)
        {
            int at = error.IndexOf(RetryKey, StringComparison.OrdinalIgnoreCase);
            if (at < 0) return 0;
            int i = at + RetryKey.Length;
            while (i < error.Length && error[i] == ' ') i++;
            var sb = new StringBuilder();
            while (i < error.Length && error[i] >= '0' && error[i] <= '9' && sb.Length < 9)
                sb.Append(error[i++]);
            int n;
            if (!int.TryParse(sb.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out n))
                return 0;
            return n;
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
            return Post(url, body, timeoutMs, null, out error);
        }

        private static string Post(string url, string body, int timeoutMs,
                                   Action<HttpWebRequest> born, out string error)
        {
            return PostBytes(url, Encoding.UTF8.GetBytes(body),
                "application/x-www-form-urlencoded", timeoutMs, born, out error);
        }

        private static string PostBytes(string url, byte[] data, string contentType,
                                        int timeoutMs, out string error)
        {
            return PostBytes(url, data, contentType, timeoutMs, null, out error);
        }

        private static string PostBytes(string url, byte[] data, string contentType,
                                        int timeoutMs, Action<HttpWebRequest> born, out string error)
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
                if (born != null) born(req);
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
