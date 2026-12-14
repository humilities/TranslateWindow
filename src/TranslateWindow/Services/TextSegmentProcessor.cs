using System.Text;
using TranslateWindow.Models;

namespace TranslateWindow.Services;

public readonly record struct WordBox(string Text, double X, double Y, double Width, double Height)
{
    public double Right => X + Width;
    public double Bottom => Y + Height;
}

/// <summary>
/// Splits OCR lines across wide horizontal gaps (e.g., menu bars or table columns)
/// and filters out non-translatable noise.
/// </summary>
public static class TextSegmentProcessor
{
    public static List<OcrSegment> SplitLineWords(
        IReadOnlyList<WordBox> words,
        double scaleBack = 1.0,
        double horizontalSplitRatio = 1.65)
    {
        var results = new List<OcrSegment>();
        if (words.Count == 0)
            return results;

        double clampedRatio = Math.Clamp(horizontalSplitRatio, 0.9, 4.0);
        var currentGroup = new List<WordBox> { words[0] };

        for (int i = 1; i < words.Count; i++)
        {
            var prev = words[i - 1];
            var curr = words[i];
            double gap = curr.X - prev.Right;
            double refHeight = Math.Max(prev.Height, curr.Height);
            double splitThreshold = Math.Max(refHeight * clampedRatio, 18.0);

            if (gap > splitThreshold)
            {
                AddGroupIfValid(results, currentGroup, scaleBack);
                currentGroup.Clear();
            }

            currentGroup.Add(curr);
        }

        AddGroupIfValid(results, currentGroup, scaleBack);
        return results;
    }

    private static void AddGroupIfValid(List<OcrSegment> results, List<WordBox> group, double scaleBack)
    {
        if (group.Count == 0)
            return;

        string text = JoinWordsSmart(group);
        if (string.IsNullOrWhiteSpace(text))
            return;

        double minX = group.Min(w => w.X);
        double minY = group.Min(w => w.Y);
        double maxR = group.Max(w => w.Right);
        double maxB = group.Max(w => w.Bottom);

        int x = (int)Math.Round(minX * scaleBack);
        int y = (int)Math.Round(minY * scaleBack);
        int w = Math.Max(1, (int)Math.Round((maxR - minX) * scaleBack));
        int h = Math.Max(1, (int)Math.Round((maxB - minY) * scaleBack));

        results.Add(new OcrSegment
        {
            Text = text,
            Bounds = new PixelRect(x, y, w, h)
        });
    }

    /// <summary>
    /// Joins OCR words without adding spurious spaces between CJK characters,
    /// while preserving single spaces between Latin words.
    /// </summary>
    public static string JoinWordsSmart(IReadOnlyList<WordBox> words)
    {
        var sb = new StringBuilder();
        for (int i = 0; i < words.Count; i++)
        {
            string part = words[i].Text.Trim();
            if (part.Length == 0) continue;

            if (sb.Length > 0)
            {
                char prevChar = sb[^1];
                char nextChar = part[0];
                if (!(IsCjk(prevChar) && IsCjk(nextChar)))
                {
                    sb.Append(' ');
                }
            }

            sb.Append(part);
        }
        return sb.ToString().Trim();
    }

    public static bool ShouldTranslate(string text, string targetLanguage, bool skipAlreadyTarget)
    {
        if (string.IsNullOrWhiteSpace(text))
            return false;

        string trimmed = text.Trim();
        if (trimmed.Length < 2)
            return false;

        int letterCount = 0;
        int latinLetterCount = 0;
        int cjkCount = 0;

        foreach (char ch in trimmed)
        {
            if (IsCjk(ch))
            {
                cjkCount++;
                letterCount++;
            }
            else if (char.IsLetter(ch))
            {
                letterCount++;
                if (ch <= 0x024F)
                    latinLetterCount++;
            }
        }

        // Skip pure numbers, timestamps, version numbers like "v1.2.3", punctuation, etc.
        if (letterCount < 2)
            return false;

        // If target is Chinese and text is already mostly Chinese with negligible foreign text, skip it.
        if (skipAlreadyTarget && targetLanguage.StartsWith("zh", StringComparison.OrdinalIgnoreCase))
        {
            if (cjkCount > 0 && latinLetterCount <= 2 && (double)cjkCount / letterCount >= 0.5)
                return false;
        }

        // If target is English and text is already purely Latin ASCII, skip it.
        if (skipAlreadyTarget && targetLanguage.StartsWith("en", StringComparison.OrdinalIgnoreCase))
        {
            if (latinLetterCount == letterCount && cjkCount == 0)
                return false;
        }

        return true;
    }

    public static bool IsCjk(char ch) =>
        (ch >= '\u4E00' && ch <= '\u9FFF') ||
        (ch >= '\u3400' && ch <= '\u4DBF') ||
        (ch >= '\u3040' && ch <= '\u30FF') ||
        (ch >= '\uAC00' && ch <= '\uD7AF');
}
