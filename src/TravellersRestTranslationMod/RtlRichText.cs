using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace TravellersRestTranslationMod
{
    // Keep markup out of I2's @@-based tag substitution. Pair actual tag
    // names, then restore each pair according to its visual boundary order.
    internal static class RtlRichText
    {
        public static string Format(string text, Func<string, string> format)
        {
            var tags = new List<string>();
            var markers = new List<char>();
            var pairs = new List<int[]>();
            var stacks = new Dictionary<string, Stack<int>>(StringComparer.OrdinalIgnoreCase);
            int next = 0xE000;
            // I2 also treats {0}/{name} as tags and swaps adjacent indices.
            // Protect format arguments as atomic values, never paired tags:
            // the game substitutes season names/counts AFTER localization.
            var protectedText = Regex.Replace(text, @"\{\{[^{}\r\n]*\}\}|\{[^{}\r\n]+\}|</?([A-Za-z][A-Za-z0-9-]*)(?:\s+[^<>]*|=[^<>]*)?>", match =>
            {
                while (next <= 0xF8FF && text.IndexOf((char)next) >= 0) next++;
                if (next > 0xF8FF) throw new InvalidOperationException("Too many RTL markup markers.");
                int index = tags.Count;
                tags.Add(match.Value);
                markers.Add((char)next++);
                if (match.Value.StartsWith("{", StringComparison.Ordinal))
                    return " " + markers[index] + " ";
                string name = match.Groups[1].Value;
                Stack<int> stack;
                if (!stacks.TryGetValue(name, out stack))
                {
                    stack = new Stack<int>();
                    stacks.Add(name, stack);
                }
                if (match.Value.StartsWith("</", StringComparison.Ordinal))
                {
                    if (stack.Count > 0) pairs.Add(new[] { stack.Pop(), index });
                }
                else if (!string.Equals(name, "br", StringComparison.OrdinalIgnoreCase) &&
                         !string.Equals(name, "sprite", StringComparison.OrdinalIgnoreCase) &&
                         !string.Equals(name, "space", StringComparison.OrdinalIgnoreCase))
                {
                    stack.Push(index);
                }
                // I2 treats unknown codepoints as joining letters. Spaces
                // prevent the marker from changing an Arabic boundary glyph;
                // remove these guard spaces together with the marker below.
                return " " + markers[index] + " ";
            });

            string result = format(protectedText);
            if (string.IsNullOrEmpty(result)) return text;
            var restored = tags.ToArray();
            foreach (var pair in pairs)
            {
                if (result.IndexOf(markers[pair[0]]) > result.IndexOf(markers[pair[1]]))
                {
                    restored[pair[0]] = tags[pair[1]];
                    restored[pair[1]] = tags[pair[0]];
                }
            }
            for (int i = 0; i < markers.Count; i++)
            {
                int position = result.IndexOf(markers[i]);
                if (position < 0 || result.IndexOf(markers[i], position + 1) >= 0)
                    throw new InvalidOperationException("RTL formatter changed a markup boundary.");
            }
            for (int i = 0; i < markers.Count; i++)
                result = result.Replace(" " + markers[i] + " ", restored[i]);
            if (markers.Exists(marker => result.IndexOf(marker) >= 0))
                throw new InvalidOperationException("RTL formatter changed a markup guard.");
            return result;
        }
    }
}
