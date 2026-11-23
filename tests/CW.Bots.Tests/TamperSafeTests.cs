using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace CW.Bots.Tests
{
    /// <summary>
    /// BaseNetPlayer.IsAlive, Nick and Health, PlayerInfo.Health and EntityNetPlayer.IsClientPlayer treat any caller
    /// outside the game's own assembly as tampering, and the game then closes the match. CW.Bots reads the fields
    /// behind them instead (playerInfo.dead, PlayerInfo.Nick); these checks keep it that way.
    /// </summary>
    public class TamperSafeTests
    {
        private static readonly Regex Forbidden = new Regex(
            "\"(get_)?(IsAlive|Health|IsClientPlayer)\"|TBaseNetPlayer,\\s*\"(get_)?Nick\"|Property\\(\"Nick\"\\)",
            RegexOptions.Compiled);

        private static string BotsSource()
        {
            for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            {
                string src = Path.Combine(dir.FullName, "src", "CW.Bots");
                if (Directory.Exists(src)) return src;
            }
            throw new DirectoryNotFoundException("src/CW.Bots not found above " + AppContext.BaseDirectory);
        }

        private static string[] SourceFiles()
        {
            string sep = Path.DirectorySeparatorChar.ToString();
            return Directory.GetFiles(BotsSource(), "*.cs", SearchOption.AllDirectories)
                .Where(f => !f.Contains(sep + "obj" + sep) && !f.Contains(sep + "bin" + sep))
                .ToArray();
        }

        [Fact]
        public void NoReflectionOnTheTamperCheckedGetters()
        {
            var hits = SourceFiles()
                .SelectMany(f => File.ReadAllLines(f).Select((line, i) => new { f, i, line }))
                .Where(x => !x.line.TrimStart().StartsWith("//") && Forbidden.IsMatch(x.line))
                .Select(x => Path.GetFileName(x.f) + ":" + (x.i + 1) + ": " + x.line.Trim())
                .ToList();
            Assert.True(hits.Count == 0, "tamper-checked getter used by reflection:\n" + string.Join("\n", hits));
        }

        [Fact]
        public void BotsDoNotPatchTheChatTheyCall()
        {
            // Bots speak through BaseServerGame.Chat, which reads Nick and IsAlive; a patched Chat makes those
            // calls look foreign. Human chat is hooked at BaseRpcNetPlayer.ChatFromClient instead.
            string chat = File.ReadAllText(Path.Combine(BotsSource(), "Patches", "Patch_Chat.cs"));
            Assert.DoesNotContain("TypeByName(\"BaseServerGame\")", chat);
            Assert.Contains("\"ChatFromClient\"", chat);
        }
    }
}
