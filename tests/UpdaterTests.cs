using System;

namespace PoeChatMacro
{
    // The update path, minus the network. Fetch and Launch are not exercised:
    // one needs GitHub, the other restarts the program.
    internal static class UpdaterTests
    {
        public static void RunAll()
        {
            Versions();
            Answers();
            Script();
        }

        private static void Versions()
        {
            TestKit.Suite("Update: version order");

            TestKit.Ok(Updater.Compare("1.2.0", "1.1.0") > 0, "a bigger minor is newer");
            TestKit.Ok(Updater.Compare("v1.2.0", "1.2.0") == 0, "a leading v means nothing");
            TestKit.Ok(Updater.Compare("1.2", "1.2.0") == 0, "a missing part is zero");
            TestKit.Ok(Updater.Compare("1.10.0", "1.9.0") > 0, "10 beats 9, not '1' beats '9'");
            TestKit.Ok(Updater.Compare("1.0.0", "1.0.1") < 0, "a smaller patch is older");
            TestKit.Ok(Updater.Compare("junk", "1.0.0") < 0, "an unparsable tag never poses as newer");
            TestKit.Ok(Updater.Compare(null, "1.0.0") < 0, "no tag never poses as newer");
            TestKit.Ok(!Updater.IsNewer(Updater.Version), "the build we are is not an update");
        }

        // GitHub's real answer carries author, uploader, reactions and a
        // dozen other members this program has no contract for. If the
        // parser choked on them the whole feature would be dead on arrival,
        // so the sample below keeps that shape.
        private const string Real = @"{
          ""url"": ""https://api.github.com/repos/o/r/releases/1"",
          ""author"": { ""login"": ""o"", ""id"": 7, ""site_admin"": false },
          ""tag_name"": ""v1.2.0"",
          ""draft"": false,
          ""prerelease"": false,
          ""body"": ""fixes the slot words"",
          ""reactions"": { ""url"": ""x"", ""+1"": 0, ""total_count"": 0 },
          ""assets"": [
            { ""id"": 1, ""name"": ""notes.txt"", ""size"": 12,
              ""uploader"": { ""login"": ""o"" },
              ""browser_download_url"": ""https://example.invalid/notes.txt"" },
            { ""id"": 2, ""name"": ""PoEChatMacro.zip"", ""size"": 1181850,
              ""uploader"": { ""login"": ""o"" },
              ""browser_download_url"": ""https://example.invalid/PoEChatMacro.zip"" }
          ]
        }";

        private static void Answers()
        {
            TestKit.Suite("Update: reading GitHub's answer");

            string error;
            Release r = Updater.Parse(Real, out error);
            TestKit.Ok(r != null, "a real-shaped answer parses");
            if (r != null)
            {
                TestKit.Eq(r.Tag, "v1.2.0", "the tag comes back");
                TestKit.Eq(r.Url, "https://example.invalid/PoEChatMacro.zip",
                    "the zip is picked, not the first asset");
                TestKit.Eq(r.Notes, "fixes the slot words", "the notes come back");
            }

            Updater.Parse(Real.Replace("\"draft\": false", "\"draft\": true"), out error);
            TestKit.Ok(error != null && error.IndexOf("черновик") >= 0,
                "a draft release is not offered");

            Updater.Parse(Real.Replace("PoEChatMacro.zip", "something-else.zip"), out error);
            TestKit.Ok(error != null && error.IndexOf("нет файла") >= 0,
                "a release without the zip says so");

            Updater.Parse("not json at all", out error);
            TestKit.Ok(error != null, "garbage is an error, not a crash");

            Updater.Parse("", out error);
            TestKit.Ok(error != null, "an empty answer is an error, not a crash");

            TestKit.Eq(Updater.LatestUrl("a/b"),
                "https://api.github.com/repos/a/b/releases/latest", "the endpoint is built right");
        }

        private static void Script()
        {
            TestKit.Suite("Update: the swap script");

            string s = Updater.ScriptText(@"C:\t\PoEChatMacro.zip", @"C:\app",
                @"C:\app\PoEChatMacro.exe", 4242);

            TestKit.Ok(s.IndexOf("PID eq 4242") >= 0, "it waits for this very process");
            TestKit.Ok(s.IndexOf("goto wait") >= 0, "it loops until the exe is gone");
            TestKit.Ok(s.IndexOf("Expand-Archive") >= 0, "it unpacks the zip");
            TestKit.Ok(s.IndexOf(@"C:\app") >= 0, "it unpacks into the app folder");
            TestKit.Ok(s.IndexOf(@"start """" ""C:\app\PoEChatMacro.exe""") >= 0,
                "it starts the new build");
            TestKit.Ok(s.IndexOf("del \"%~f0\"") >= 0, "it deletes itself");

            bool ascii = true;
            for (int i = 0; i < s.Length; i++)
                if (s[i] > 127) ascii = false;
            TestKit.Ok(ascii, "it is plain ASCII, so the console code page cannot mangle it");
        }
    }
}
