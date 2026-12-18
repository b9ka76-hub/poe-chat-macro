using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;

namespace PoeChatMacro
{
    // One published build, as GitHub describes it. The deserializer fills
    // these in by name, which the compiler cannot see.
#pragma warning disable 649
    // One published build, as GitHub describes it.
    [DataContract]
    internal class GhAsset
    {
        [DataMember(Name = "name")]
        public string Name;
        [DataMember(Name = "browser_download_url")]
        public string Url;
    }

    [DataContract]
    internal class GhRelease
    {
        [DataMember(Name = "tag_name")]
        public string Tag;
        [DataMember(Name = "body")]
        public string Body;
        [DataMember(Name = "draft")]
        public bool Draft;
        [DataMember(Name = "prerelease")]
        public bool Prerelease;
        [DataMember(Name = "assets")]
        public GhAsset[] Assets;
    }

#pragma warning restore 649

    // What the app shows the owner once it has asked GitHub.
    internal sealed class Release
    {
        public string Tag;
        public string Url;
        public string Notes;
    }

    // Self-update over GitHub releases. Nothing here touches the UI: every
    // call says what went wrong through an out parameter, so the form can
    // print the reason instead of dying on a thread it cannot see.
    internal static class Updater
    {
        // Bumped by hand with every release, and the tag must match it.
        public const string Version = "1.4.0";

        public const string Repo = "b9ka76-hub/poe-chat-macro";

        // The file the release carries. It holds the exe and the fonts and
        // deliberately NOT poe-chat-macro.json: an update must never
        // overwrite the owner's settings or his gateway key.
        public const string AssetName = "PoEChatMacro.zip";

        public const int TimeoutMs = 15000;

        // GitHub refuses a request without one, and refuses most generic ones.
        private const string UserAgent = "PoEChatMacro-updater";

        // Compares two dotted versions numerically. A leading "v" is ignored,
        // a missing part counts as zero, so "v1.2" and "1.2.0" are equal.
        // Anything unparsable sorts below everything, which means a tag the
        // owner typed wrong can never pose as an upgrade.
        public static int Compare(string a, string b)
        {
            int[] left = Parts(a);
            int[] right = Parts(b);
            int n = Math.Max(left.Length, right.Length);
            for (int i = 0; i < n; i++)
            {
                int x = i < left.Length ? left[i] : 0;
                int y = i < right.Length ? right[i] : 0;
                if (x != y) return x < y ? -1 : 1;
            }
            return 0;
        }

        public static bool IsNewer(string tag)
        {
            return Compare(tag, Version) > 0;
        }

        private static int[] Parts(string s)
        {
            if (s == null) return new int[0];
            string t = s.Trim();
            if (t.Length > 0 && (t[0] == 'v' || t[0] == 'V')) t = t.Substring(1);
            string[] chunks = t.Split('.');
            List<int> parts = new List<int>();
            for (int i = 0; i < chunks.Length; i++)
            {
                int value;
                if (!int.TryParse(chunks[i].Trim(), NumberStyles.Integer,
                        CultureInfo.InvariantCulture, out value) || value < 0)
                    break;
                parts.Add(value);
            }
            return parts.ToArray();
        }

        // Pulls the tag and the download link out of GitHub's answer. The
        // answer carries far more than this - authors, reactions, nested
        // objects - and all of it is ignored.
        public static Release Parse(string json, out string error)
        {
            error = null;
            if (string.IsNullOrEmpty(json))
            {
                error = "GitHub ответил пусто";
                return null;
            }
            GhRelease raw;
            try
            {
                DataContractJsonSerializer ser =
                    new DataContractJsonSerializer(typeof(GhRelease));
                using (MemoryStream ms = new MemoryStream(Encoding.UTF8.GetBytes(json)))
                    raw = (GhRelease)ser.ReadObject(ms);
            }
            catch (Exception ex)
            {
                error = "не разобрать ответ GitHub: " + ex.Message;
                return null;
            }
            if (raw == null || string.IsNullOrEmpty(raw.Tag))
            {
                error = "в ответе нет версии";
                return null;
            }
            if (raw.Draft)
            {
                error = "последний релиз ещё черновик";
                return null;
            }
            Release found = new Release();
            found.Tag = raw.Tag.Trim();
            found.Notes = raw.Body == null ? "" : raw.Body.Trim();
            if (raw.Assets != null)
            {
                for (int i = 0; i < raw.Assets.Length; i++)
                {
                    GhAsset a = raw.Assets[i];
                    if (a == null || a.Name == null) continue;
                    if (string.Equals(a.Name.Trim(), AssetName,
                            StringComparison.OrdinalIgnoreCase))
                    {
                        found.Url = a.Url;
                        break;
                    }
                }
            }
            if (string.IsNullOrEmpty(found.Url))
            {
                error = "в релизе " + found.Tag + " нет файла " + AssetName;
                return null;
            }
            return found;
        }

        public static string LatestUrl(string repo)
        {
            return "https://api.github.com/repos/" + repo + "/releases/latest";
        }

        // Asks GitHub what the newest published build is.
        public static Release Fetch(string repo, int timeoutMs, out string error)
        {
            string body = Get(LatestUrl(repo), timeoutMs, out error);
            if (body == null) return null;
            return Parse(body, out error);
        }

        private static string Get(string url, int timeoutMs, out string error)
        {
            error = null;
            try
            {
                Tls();
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
                req.Method = "GET";
                req.UserAgent = UserAgent;
                req.Accept = "application/vnd.github+json";
                req.Timeout = timeoutMs;
                req.ReadWriteTimeout = timeoutMs;
                using (WebResponse resp = req.GetResponse())
                using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                    return sr.ReadToEnd();
            }
            catch (WebException ex)
            {
                error = Explain(ex);
                return null;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return null;
            }
        }

        // A private repository answers 404 to an anonymous request, which
        // reads as "no such release" and would send the owner hunting for a
        // typo. Say what it actually means.
        private static string Explain(WebException ex)
        {
            HttpWebResponse resp = ex.Response as HttpWebResponse;
            if (resp == null) return "GitHub недоступен: " + ex.Message;
            int code = (int)resp.StatusCode;
            if (code == 404)
                return "релизов нет, либо репозиторий приватный (404)";
            if (code == 403)
                return "GitHub ограничил частоту запросов (403), попробуй позже";
            return "GitHub ответил " + code;
        }

        // .NET 4.0 negotiates TLS 1.0 by default and GitHub has refused that
        // for years; 3072 is Tls12, spelled as a number because the in-box
        // compiler's reference assemblies predate the name.
        private static void Tls()
        {
            try
            {
                ServicePointManager.SecurityProtocol =
                    ServicePointManager.SecurityProtocol | (SecurityProtocolType)3072;
            }
            catch (NotSupportedException) { }
        }

        // Downloads the release zip into its own empty folder and returns the
        // path. A half-written file from an earlier attempt is replaced.
        public static string Download(string url, int timeoutMs, out string error)
        {
            error = null;
            string dir = Path.Combine(Path.GetTempPath(), "poe-chat-macro-update");
            string zip = Path.Combine(dir, AssetName);
            try
            {
                Tls();
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                if (File.Exists(zip)) File.Delete(zip);
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
                req.Method = "GET";
                req.UserAgent = UserAgent;
                req.Timeout = timeoutMs;
                req.ReadWriteTimeout = timeoutMs;
                using (WebResponse resp = req.GetResponse())
                using (Stream src = resp.GetResponseStream())
                using (FileStream dst = new FileStream(zip, FileMode.Create, FileAccess.Write))
                {
                    byte[] buf = new byte[64 * 1024];
                    int read;
                    while ((read = src.Read(buf, 0, buf.Length)) > 0)
                        dst.Write(buf, 0, read);
                }
            }
            catch (WebException ex)
            {
                error = Explain(ex);
                return null;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return null;
            }
            if (!File.Exists(zip) || new FileInfo(zip).Length < 1024)
            {
                error = "скачанный файл пустой";
                return null;
            }
            return zip;
        }

        // The swap cannot happen inside the running program: Windows holds
        // the exe open while it runs. So we write a script that waits for
        // this process to die, unpacks over the folder and starts the new
        // build. Plain ASCII on purpose - a .cmd is read in the console code
        // page, and Cyrillic in it turns into garbage.
        public static string ScriptText(string zip, string appDir, string exePath, int pid)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append("@echo off\r\n");
            sb.Append("setlocal\r\n");
            sb.Append(":wait\r\n");
            sb.Append("tasklist /FI \"PID eq " + pid + "\" 2>nul | find \"" + pid + "\" >nul\r\n");
            sb.Append("if not errorlevel 1 (\r\n");
            sb.Append("  ping -n 2 127.0.0.1 >nul\r\n");
            sb.Append("  goto wait\r\n");
            sb.Append(")\r\n");
            sb.Append("powershell -NoProfile -ExecutionPolicy Bypass -Command " +
                      "\"Expand-Archive -LiteralPath '" + zip + "' -DestinationPath '" +
                      appDir + "' -Force\"\r\n");
            sb.Append("if errorlevel 1 (\r\n");
            sb.Append("  echo Update failed. The old build is untouched.\r\n");
            sb.Append("  pause\r\n");
            sb.Append(")\r\n");
            sb.Append("start \"\" \"" + exePath + "\"\r\n");
            sb.Append("del \"%~f0\"\r\n");
            return sb.ToString();
        }

        public static string WriteScript(string zip, string appDir, string exePath,
            int pid, out string error)
        {
            error = null;
            try
            {
                string path = Path.Combine(Path.GetTempPath(), "poe-chat-macro-update.cmd");
                File.WriteAllText(path, ScriptText(zip, appDir, exePath, pid),
                    Encoding.ASCII);
                return path;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return null;
            }
        }

        public static bool Launch(string script, out string error)
        {
            error = null;
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo(script);
                psi.UseShellExecute = true;
                psi.WindowStyle = ProcessWindowStyle.Hidden;
                Process.Start(psi);
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }
    }
}
