using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace TravellersRestTranslationMod
{
    // Input is already shaped visual-order text. Pack words from its right
    // edge, but preserve the visual order INSIDE each resulting line.
    internal static class RtlWordWrap
    {
        private sealed class Atom
        {
            public string Text;
            public string[] Styles;
        }

        public static string Wrap(string text, float width, Func<string, float> measure)
        {
            if (string.IsNullOrEmpty(text) || width <= 0 ||
                !Regex.IsMatch(text, @"[\uFB50-\uFDFF\uFE70-\uFEFF]")) return text;
            // TextAnimator prepends this empty sentinel when text changes.
            // Non-empty noparse regions still use the conservative fallback.
            text = text.Replace("<noparse></noparse>", "");
            var paragraphs = new List<List<Atom>> { new List<Atom>() };
            var styles = new List<string>();
            foreach (Match token in Regex.Matches(text, @"<[^>]+>|\r\n|[\s\S]"))
            {
                string value = token.Value;
                if (value == "\n" || value == "\r" || value == "\r\n" || value == "\u2028" || value == "\u2029" ||
                    Regex.IsMatch(value, @"^<br\s*/?>$", RegexOptions.IgnoreCase))
                {
                    paragraphs.Add(new List<Atom>());
                    continue;
                }
                if (value.StartsWith("<", StringComparison.Ordinal))
                {
                    var tag = Regex.Match(value, @"^<(/?)([a-zA-Z][a-zA-Z0-9-]*)(?:\s[^>]*|=[^>]*)?>$");
                    if (!tag.Success) return text; // Leave unknown markup intact.
                    string name = tag.Groups[2].Value.ToLowerInvariant();
                    if (name == "sprite" || name == "space")
                    {
                        paragraphs[paragraphs.Count - 1].Add(new Atom { Text = value, Styles = styles.ToArray() });
                        continue;
                    }
                    if (tag.Groups[1].Value == "/")
                    {
                        if (styles.Count == 0 || Name(styles[styles.Count - 1]) != name) return text;
                        styles.RemoveAt(styles.Count - 1);
                    }
                    else
                    {
                        // These are paired span tags; layout/control tags need
                        // their own semantics and must not be duplicated.
                        if (!Regex.IsMatch(name, @"^(color|size|b|i|u|s|link|font|material|mark|sub|sup|cspace|voffset)$")) return text;
                        styles.Add(value);
                    }
                    continue;
                }
                paragraphs[paragraphs.Count - 1].Add(new Atom { Text = value, Styles = styles.ToArray() });
            }
            if (styles.Count != 0) return text;
            var output = new List<string>();
            foreach (var atoms in paragraphs)
            {
                if (!atoms.Exists(a => Regex.IsMatch(a.Text, @"[\uFB50-\uFDFF\uFE70-\uFEFF]")))
                {
                    output.Add(Render(atoms, 0, atoms.Count));
                    continue;
                }
                var starts = new List<int>();
                var ends = new List<int>();
                for (int i = 0; i < atoms.Count;)
                {
                    if (string.IsNullOrWhiteSpace(atoms[i].Text)) { i++; continue; }
                    starts.Add(i);
                    while (i < atoms.Count && !string.IsNullOrWhiteSpace(atoms[i].Text)) i++;
                    ends.Add(i);
                }
                if (starts.Count == 0) { output.Add(""); continue; }
                int last = starts.Count - 1;
                while (last >= 0)
                {
                    int first = last;
                    // Never split a shaped word/ligature. A single overwide
                    // word remains for TMP's normal overflow policy to handle.
                    while (first > 0 && measure(Render(atoms, starts[first - 1], ends[last])) <= width)
                        first--;
                    output.Add(Render(atoms, starts[first], ends[last]));
                    last = first - 1;
                }
            }
            return string.Join("\n", output);
        }

        private static string Name(string tag) => Regex.Match(tag, @"^<([a-zA-Z][a-zA-Z0-9-]*)").Groups[1].Value.ToLowerInvariant();

        private static string Render(List<Atom> atoms, int start, int end)
        {
            var result = new StringBuilder();
            string[] active = new string[0];
            for (int i = start; i < end; i++)
            {
                var next = atoms[i].Styles;
                int common = 0;
                while (common < active.Length && common < next.Length && active[common] == next[common]) common++;
                for (int n = active.Length - 1; n >= common; n--) result.Append("</").Append(Name(active[n])).Append('>');
                for (int n = common; n < next.Length; n++) result.Append(next[n]);
                result.Append(atoms[i].Text);
                active = next;
            }
            for (int n = active.Length - 1; n >= 0; n--) result.Append("</").Append(Name(active[n])).Append('>');
            return result.ToString();
        }
    }
}
