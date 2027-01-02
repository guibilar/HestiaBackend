using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using ModelContextProtocol;

namespace Hestia.Mcp.Tests;

/// <summary>How a model reads a long document, and that an empty result does not look like an answer.</summary>
public class DocumentTests
{
    private const string Rule = "14. The tenant must not put any sign or notice on the entrance door without written consent.";

    /// <summary>A lease of about 60,000 characters, with the rule near its end.</summary>
    private static readonly string Lease = string.Join('\n',
        [.. Enumerable.Range(0, 700).Select(line => $"Clause {line}: the tenant pays the rent on the first day of the month, by bank transfer."),
            Rule, .. Enumerable.Range(0, 50).Select(line => $"Annex {line}: the landlord keeps the heating in good order.")]);

    [Fact]
    public void Parts_HaveTheWholeText()
    {
        var parts = DocumentText.Parts(Lease);

        Assert.True(parts.Count > 3);
        Assert.Equal(Lease, string.Join('\n', parts));
        Assert.All(parts, part => Assert.InRange(part.Length, 1, DocumentText.PartLength));
        Assert.Equal(20_000, DocumentText.Parts(new string('a', 20_000)).Sum(part => part.Length));
    }

    [Fact]
    public void Find_TakesEachWordAlone_AndPrefersTheRareOnes()
    {
        var found = DocumentText.Find(Lease, DocumentText.Words("sticker, signs door TENANT"));

        Assert.Contains(found.Passages, passage => passage.Contains(Rule));
        Assert.Equal((0, 1, 1, 701), (found.Words["sticker"], found.Words["signs"], found.Words["door"], found.Words["tenant"]));
        Assert.True(found.Matches > DocumentText.MaxPassages);
        Assert.InRange(found.Passages.Sum(passage => passage.Length), 1, 17_000);
    }

    [Theory]
    [InlineData("signs", "No sign here", 1)]
    [InlineData("sign", "The signature is assigned", 0)]
    [InlineData("damages", "Damaged, damaging, damage", 3)]
    [InlineData("policies", "One policy", 1)]
    [InlineData("quebec", "Québec", 1)]
    [InlineData("glass", "glass glasses", 2)]
    public void Find_KnowsTheUsualEndings(string word, string text, int times) =>
        Assert.Equal(times, DocumentText.Find(text, DocumentText.Words(word)).Words[word]);

    [Fact]
    public void Words_NeedOneOrMore() => Assert.Throws<McpException>(() => DocumentText.Words("? !"));

    [Fact]
    public async Task ReadDocument_FindsTheRule_InOneCall()
    {
        var result = await ReadAsync(Lease, new { document = "Lease", find = "sticker door emergency pet rescue alteration damage notice sign" });

        Assert.Contains(result["passages"]!.AsArray(), passage => ((string)passage!).Contains(Rule));
        Assert.Equal(1, (int)result["timesInTheText"]!["door"]!);
        Assert.Contains("before you say", (string?)result["hint"]);
    }

    [Fact]
    public async Task ReadDocument_WithoutAMatch_SaysWhatToDoNext()
    {
        var result = await ReadAsync(Lease, new { document = "Lease", find = "elephant" });

        Assert.Empty(result["passages"]!.AsArray());
        Assert.Contains("other words", (string?)result["hint"]);
    }

    [Fact]
    public async Task ReadDocument_GivesAShortTextAsAWhole_AndALongOneInParts()
    {
        var whole = await ReadAsync(Rule, new { document = "Lease", find = "elephant" });
        var second = await ReadAsync(Lease, new { document = "Lease", part = 2 });

        Assert.Equal(Rule, (string?)whole["text"]);
        Assert.Equal(DocumentText.Parts(Lease)[1], (string?)second["text"]);
        Assert.Contains("part 2 of", (string?)second["hint"]);
    }

    [Fact]
    public async Task ReadDocument_WithoutText_SaysSo()
    {
        var result = await ReadAsync(null, new { document = "Lease", find = "door" });

        Assert.Contains("no text", (string?)result["hint"]);
        Assert.Contains("Pending", (string?)result["warning"]);
    }

    [Fact]
    public async Task ReadDocument_WithMoreThanOneMatch_GivesTheIds()
    {
        var (text, isError) = await CallAsync(new Documents(Lease, count: 2), "read_document", new { document = "Lease" });

        Assert.True(isError);
        Assert.Contains($"Lease 2 = {Documents.Id(2)}", text);
    }

    [Fact]
    public async Task AnEmptySearch_TellsTheModelToUseFewerWords()
    {
        foreach (var (tool, arguments) in new (string, object)[]
                 { ("documents", new { text = "sticker entrance door", kind = "Lease" }), ("search", new { words = "sticker entrance door" }) })
        {
            var (text, isError) = await CallAsync(new Documents(Lease, count: 0), tool, arguments);

            Assert.False(isError, text);
            Assert.Contains("one word only", text);
        }
        var (list, _) = await CallAsync(new Documents(Lease), "documents", new { kind = "Lease" });
        Assert.Contains("call read_document", list);
    }

    private static async Task<JsonNode> ReadAsync(string? ocrText, object arguments)
    {
        var (text, isError) = await CallAsync(new Documents(ocrText), "read_document", arguments);
        Assert.False(isError, text);
        Assert.DoesNotContain("[This result is cut", text);
        return JsonNode.Parse(text)!["result"]!;
    }

    private static async Task<(string Text, bool IsError)> CallAsync(HttpMessageHandler hestia, string tool, object arguments)
    {
        await using var server = await AssistantFixture.StartAsync(hestia);
        await using var mcp = await AssistantFixture.ConnectAsync(server);
        return await AssistantFixture.CallRawAsync(mcp, tool, arguments);
    }

    /// <summary>Hestia with some leases that all have the same text.</summary>
    private sealed class Documents(string? ocrText, int count = 1) : HttpMessageHandler
    {
        public static string Id(int number) => $"00000000-0000-0000-0000-00000000000{number}";

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var rows = Enumerable.Range(1, count).Select(number => new { id = Id(number), title = $"Lease {number}", kind = "Lease" });
            object answer = request.RequestUri!.AbsolutePath switch
            {
                "/api/documents" => new { items = rows, totalCount = count },
                "/api/search" => new { total = count },
                _ => new { id = Id(1), title = "Lease 1", kind = "Lease", ocrStatus = ocrText is null ? "Pending" : "Done", ocrText }
            };
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(answer) });
        }
    }
}
