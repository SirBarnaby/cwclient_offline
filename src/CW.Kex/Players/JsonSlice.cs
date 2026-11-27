namespace CW.Kex.Players
{
    /// <summary>
    /// Cuts one value out of a JSON object's text without reading the rest. The game's weapon-set
    /// answer carries the whole attachment catalogue (two thirds of a megabyte, the same for
    /// everyone) beside the player's own few kilobytes; reading all of it stalls the menu for two
    /// seconds on every first visit to a player's tab.
    /// </summary>
    internal static class JsonSlice
    {
        /// <summary>The text of the value under <paramref name="key"/> at the top level of <paramref name="json"/>, or null.</summary>
        internal static string TopLevel(string json, string key)
        {
            if (json == null) return null;
            int i = 0, n = json.Length;
            while (i < n && json[i] != '{') i++;
            i++;
            while (i < n)
            {
                while (i < n && (char.IsWhiteSpace(json[i]) || json[i] == ',')) i++;
                if (i >= n || json[i] != '"') return null;
                int nameStart = ++i;
                while (i < n && json[i] != '"') i += json[i] == '\\' ? 2 : 1;
                if (i >= n) return null;
                bool wanted = i - nameStart == key.Length && string.CompareOrdinal(json, nameStart, key, 0, key.Length) == 0;
                i++;
                while (i < n && (char.IsWhiteSpace(json[i]) || json[i] == ':')) i++;
                int valueStart = i, depth = 0;
                bool text = false;
                for (; i < n; i++)
                {
                    char c = json[i];
                    if (text)
                    {
                        if (c == '\\') i++;
                        else if (c == '"') text = false;
                        continue;
                    }
                    if (c == '"') text = true;
                    else if (c == '{' || c == '[') depth++;
                    else if (c == '}' || c == ']')
                    {
                        if (depth == 0) break;               // the end of the whole object
                        if (--depth == 0) { i++; break; }    // the end of this value
                    }
                    else if (c == ',' && depth == 0) break;
                }
                if (text || depth != 0) return null;
                if (wanted) return json.Substring(valueStart, i - valueStart).Trim();
            }
            return null;
        }
    }
}
