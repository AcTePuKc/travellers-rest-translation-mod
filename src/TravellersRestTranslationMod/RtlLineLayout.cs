using System;
using TMPro;
using UnityEngine;

namespace TravellersRestTranslationMod
{
    internal static class RtlLineLayout
    {
        // I2 produces visual-order strings. TMP wraps them from the wrong end.
        // Reverse only soft-wrapped lines within each explicit paragraph.
        public static void Apply(TMP_TextInfo info)
        {
            if (info == null || info.lineCount < 2 || info.characterCount == 0) return;
            int start = 0;
            for (int line = 0; line < info.lineCount; line++)
            {
                var current = info.lineInfo[line];
                bool hardBreak = false;
                for (int i = current.firstCharacterIndex; i <= current.lastCharacterIndex && i < info.characterCount; i++)
                {
                    char c = info.characterInfo[i].character;
                    if (c == '\n' || c == '\r' || c == '\u2028' || c == '\u2029') hardBreak = true;
                }
                if (hardBreak || line == info.lineCount - 1)
                {
                    ReverseParagraph(info, start, line);
                    start = line + 1;
                }
            }
        }

        private static void ReverseParagraph(TMP_TextInfo info, int start, int end)
        {
            if (end <= start) return;
            // Recursive TMP auto-sizing passes can return through the same hook.
            // Already reversed geometry must not be flipped back a second time.
            if (info.lineInfo[start].baseline <= info.lineInfo[end].baseline) return;
            bool shapedArabic = false;
            for (int i = info.lineInfo[start].firstCharacterIndex;
                 i <= info.lineInfo[end].lastCharacterIndex && i < info.characterCount; i++)
            {
                char c = info.characterInfo[i].character;
                if ((c >= '\uFB50' && c <= '\uFDFF') || (c >= '\uFE70' && c <= '\uFEFF')) shapedArabic = true;
            }
            if (!shapedArabic) return;

            // Reflect line boxes, rather than baselines, so size tags retain
            // their original line height and cannot make adjacent lines overlap.
            float top = info.lineInfo[start].ascender;
            float bottom = info.lineInfo[end].descender;
            float right = float.MinValue;
            for (int line = start; line <= end; line++)
                right = Math.Max(right, info.lineInfo[line].lineExtents.max.x);
            for (int line = start; line <= end; line++)
            {
                var bounds = info.lineInfo[line];
                float offset = top + bottom - bounds.ascender - bounds.descender;
                float horizontal = right - bounds.lineExtents.max.x;
                for (int i = bounds.firstCharacterIndex; i <= bounds.lastCharacterIndex && i < info.characterCount; i++)
                {
                    var character = info.characterInfo[i];
                    if (character.isVisible)
                    {
                        var vertices = info.meshInfo[character.materialReferenceIndex].vertices;
                        for (int corner = 0; corner < 4; corner++)
                        {
                            vertices[character.vertexIndex + corner].y += offset;
                            vertices[character.vertexIndex + corner].x += horizontal;
                        }
                    }
                    character.bottomLeft.x += horizontal;
                    character.topLeft.x += horizontal;
                    character.topRight.x += horizontal;
                    character.bottomRight.x += horizontal;
                    character.origin += horizontal;
                    character.xAdvance += horizontal;
                    character.bottomLeft.y += offset;
                    character.topLeft.y += offset;
                    character.topRight.y += offset;
                    character.bottomRight.y += offset;
                    character.baseLine += offset;
                    character.ascender += offset;
                    character.descender += offset;
                    info.characterInfo[i] = character;
                }
                bounds.baseline += offset;
                bounds.ascender += offset;
                bounds.descender += offset;
                bounds.lineExtents.min.y += offset;
                bounds.lineExtents.max.y += offset;
                bounds.lineExtents.min.x += horizontal;
                bounds.lineExtents.max.x += horizontal;
                info.lineInfo[line] = bounds;
            }
        }
    }
}
