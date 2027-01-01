using System.Text;

namespace Hestia.Platform.Persistence;

/// <summary>
/// The rules that the full-text searches of the modules share (PostgreSQL): a search has no accents ("quebec" finds
/// "Québec", and the other way), and finds the start of a word ("toast" finds "Toaster"). The index and the search text
/// both lose their accents with the same table, so the index needs no PostgreSQL extension: <c>unaccent</c> is not
/// immutable, and a generated column refuses it.
/// </summary>
public static class FullText
{
    /// <summary>The letters with an accent; <see cref="Plain"/> has the letter without it at the same place.</summary>
    internal const string Accented = "ÀÁÂÃÄÅàáâãäåÇçÈÉÊËèéêëÌÍÎÏìíîïÑñÒÓÔÕÖØòóôõöøÙÚÛÜùúûüÝýŸÿŠšŽž";

    internal const string Plain = "AAAAAAaaaaaaCcEEEEeeeeIIIIiiiiNnOOOOOOooooooUUUUuuuuYyYySsZz";

    /// <summary>A text search words as SQL, for a generated column: <paramref name="sql"/> without accents.</summary>
    /// <param name="configuration">The text search configuration: <c>english</c> or <c>simple</c>.</param>
    /// <param name="sql">A SQL text that is never null.</param>
    public static string VectorSql(string configuration, string sql) =>
        $"to_tsvector('{configuration}'::regconfig, translate(normalize({sql}), '{Accented}', '{Plain}'))";

    /// <summary>
    /// A search text for the queries: <c>Web</c> for <c>websearch_to_tsquery</c>, and <c>Prefix</c> for
    /// <c>to_tsquery</c> in the "simple" configuration, where each word is the start of a word. <c>Prefix</c> is empty
    /// (it finds nothing) for a search with an operator ("exact phrase", -not, or): the person asked for exact words.
    /// </summary>
    public static (string Web, string Prefix) Query(string text)
    {
        var web = WithoutAccents(text);
        var words = web.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (web.Contains('"') || words.Any(word => word.StartsWith('-') || word.Equals("or", StringComparison.OrdinalIgnoreCase)))
        {
            return (web, string.Empty);
        }
        // Quoted, so a character that is an operator of to_tsquery is only text. One letter is not the start of a word:
        // it would find almost everything.
        var prefixes = words
            .Where(word => word.Any(char.IsLetterOrDigit))
            .Select(word => $"'{word.Replace("\\", "\\\\").Replace("'", "''")}'{(word.Length > 1 ? ":*" : string.Empty)}");
        return (web, string.Join(" & ", prefixes));
    }

    private static string WithoutAccents(string text)
    {
        var result = new StringBuilder(text.Normalize());
        for (var i = 0; i < Accented.Length; i++)
        {
            result.Replace(Accented[i], Plain[i]);
        }
        return result.ToString();
    }
}
