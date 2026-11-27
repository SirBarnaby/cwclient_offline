using System;
using System.IO;
using CW.Kex.Players;
using Xunit;

namespace CW.Kex.Fx.Tests
{
    public class JsonSliceTests
    {
        [Fact]
        public void One_value_is_cut_out_whole()
        {
            const string json = "{ \"mod_info\": {\"result\":0,\"list\":[{\"n\":\"a}\\\"]{\"},[1,2,{\"x\":[]}]]}, \"n\": 12 ,\"load\":{\"a\":{\"b\":\"}\"}},"
                                + "\"word\":\"lo,ad}\",\"load_suits\" : {\"0\":{\"name\":\"\\\\\"},\"1\":{}} , \"last\":[1,[2]]}";
            Assert.Equal("{\"a\":{\"b\":\"}\"}}", JsonSlice.TopLevel(json, "load"));
            Assert.Equal("{\"0\":{\"name\":\"\\\\\"},\"1\":{}}", JsonSlice.TopLevel(json, "load_suits"));
            Assert.Equal("12", JsonSlice.TopLevel(json, "n"));
            Assert.Equal("\"lo,ad}\"", JsonSlice.TopLevel(json, "word"));
            Assert.Equal("[1,[2]]", JsonSlice.TopLevel(json, "last"));
            Assert.Null(JsonSlice.TopLevel(json, "result"));   // only the top level counts
            Assert.Null(JsonSlice.TopLevel(json, "lo"));
            Assert.Null(JsonSlice.TopLevel("{\"load\":{\"a\":1", "load"));
            Assert.Null(JsonSlice.TopLevel("", "load"));
            Assert.Null(JsonSlice.TopLevel(null, "load"));
        }

        /// <summary>The server's real answer, when CW_MAIN_LOAD names a copy of it: the cut is what a full read gives.</summary>
        [Fact]
        public void The_real_answer_gives_the_same_parts_as_a_full_read()
        {
            string file = Environment.GetEnvironmentVariable("CW_MAIN_LOAD");
            if (string.IsNullOrEmpty(file) || !File.Exists(file)) return;
            string text = File.ReadAllText(file);
            using (var doc = System.Text.Json.JsonDocument.Parse(text))
            {
                foreach (string key in new[] { "load", "load_suits", "rarity_colors" })
                {
                    string cut = JsonSlice.TopLevel(text, key);
                    Assert.NotNull(cut);
                    using (var part = System.Text.Json.JsonDocument.Parse(cut))
                        Assert.Equal(doc.RootElement.GetProperty(key).GetRawText(), part.RootElement.GetRawText());
                }
            }
        }
    }
}
