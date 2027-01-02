using System.Text;
using System.Text.RegularExpressions;
using ModelContextProtocol;

namespace Hestia.Mcp;

/// <summary>
/// Gives a long text in pieces that a local model can read: part by part, or only the passages that have one of some
/// words. Lines stay whole where possible.
/// </summary>
public static class DocumentText
{
    public const int PartLength = 14_000;
    public const int MaxPassages = 12;
    private const int MaxWords = 15;
    private const int BlockLength = 800;
    private const int Around = 250;

    /// <summary>The passages in the order of the text, how often each word is in the text, and how many blocks matched.</summary>
    public sealed record Found(IReadOnlyList<string> Passages, IReadOnlyDictionary<string, int> Words, int Matches);

    public static IReadOnlyList<string> Parts(string text) => [.. Blocks(text, PartLength).Select(part => text[part].Trim())];

    /// <summary>The words of a request: each one counts alone, and a word of one letter does not count.</summary>
    public static IReadOnlyList<string> Words(string find)
    {
        List<string> words = [.. Regex.Matches(Plain(find), @"[\p{L}\p{N}]+").Select(match => match.Value)
            .Where(word => word.Length > 1).Distinct()];
        return words.Count is > 0 and <= MaxWords ? words : throw new McpException($"find must have 1 to {MaxWords} words.");
    }

    /// <summary>
    /// Finds the blocks that have one or more of the words. When there are too many, the blocks with more of the words,
    /// and with the rare words, win: "door" can be on each page, and "sticker" one time.
    /// </summary>
    public static Found Find(string text, IReadOnlyList<string> words)
    {
        // One character for each character of the text, so a position is the same in both.
        var plain = Plain(text);
        var patterns = words.ToDictionary(word => word, Pattern);
        var counts = words.ToDictionary(word => word, word => patterns[word].Count(plain));
        var matches = Blocks(text, BlockLength)
            .Select(block => (Block: block, Score: words.Where(word => patterns[word].IsMatch(plain[block])).Sum(word => 1d / counts[word])))
            .Where(block => block.Score > 0)
            .ToList();

        var passages = new List<(int Start, int End)>();
        foreach (var (block, _) in matches.OrderByDescending(match => match.Score).Take(MaxPassages).OrderBy(match => match.Block.Start.Value))
        {
            var start = WordStart(text, block.Start.Value - Around);
            var end = WordEnd(text, block.End.Value + Around);
            if (passages.Count > 0 && start <= passages[^1].End)
            {
                passages[^1] = (passages[^1].Start, end);
            }
            else
            {
                passages.Add((start, end));
            }
        }
        return new Found([.. passages.Select(passage => text[passage.Start..passage.End].Trim())], counts, matches.Count);
    }

    /// <summary>The word with its usual English endings: "signs" finds "sign" and "signs", but not "signature".</summary>
    private static Regex Pattern(string word)
    {
        var stem = word.Length > 4 && word.EndsWith("ies", StringComparison.Ordinal) ? word[..^3] + "y"
            : word.Length > 3 && word.EndsWith('s') && !word.EndsWith("ss", StringComparison.Ordinal) ? word[..^1]
            : word;
        var forms = stem.EndsWith('y') ? $"{Regex.Escape(stem[..^1])}(?:y|ies|ied)"
            : stem.EndsWith('e') ? $"{Regex.Escape(stem[..^1])}(?:e|es|ed|ing)"
            : $"{Regex.Escape(stem)}(?:s|es|ed|ing)?";
        return new Regex($@"(?<![\p{{L}}\p{{N}}]){forms}(?![\p{{L}}\p{{N}}])", RegexOptions.CultureInvariant);
    }

    /// <summary>Lower case and without accents, with the same length as <paramref name="text"/>.</summary>
    private static string Plain(string text) => string.Create(text.Length, text, static (target, source) =>
    {
        for (var i = 0; i < source.Length; i++)
        {
            var letter = source[i];
            target[i] = char.ToLowerInvariant(
                letter < 128 || char.IsSurrogate(letter) ? letter : letter.ToString().Normalize(NormalizationForm.FormD)[0]);
        }
    });

    /// <summary>The whole text in blocks of at most <paramref name="length"/>, each to the end of a line, or else of a word.</summary>
    private static IEnumerable<Range> Blocks(string text, int length)
    {
        for (var start = 0; start < text.Length;)
        {
            var end = Math.Min(start + length, text.Length);
            if (end < text.Length)
            {
                var half = start + (length / 2);
                var line = text.LastIndexOf('\n', end - 1, end - half);
                var space = line >= 0 ? line : text.LastIndexOf(' ', end - 1, end - half);
                end = space >= 0 ? space + 1 : char.IsHighSurrogate(text[end - 1]) ? end - 1 : end;
            }
            yield return start..end;
            start = end;
        }
    }

    private static int WordStart(string text, int position)
    {
        while (position > 0 && !char.IsWhiteSpace(text[position - 1]))
        {
            position--;
        }
        return Math.Max(position, 0);
    }

    private static int WordEnd(string text, int position)
    {
        while (position < text.Length && !char.IsWhiteSpace(text[position]))
        {
            position++;
        }
        return Math.Min(position, text.Length);
    }
}
