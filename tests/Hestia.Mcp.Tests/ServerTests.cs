using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.TestHost;
using ModelContextProtocol;

namespace Hestia.Mcp.Tests;

/// <summary>The access to the tool server, its settings, and what it does without Hestia.</summary>
public class ServerTests
{
    [Fact]
    public async Task EveryCall_NeedsTheAccessToken()
    {
        await using var server = await AssistantFixture.StartAsync(new Answer(HttpStatusCode.OK));
        var client = server.GetTestClient();

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health/live")).StatusCode);
        // The read-only token of Hestia does not open the tool server either.
        foreach (var token in new[] { null, "wrong", AssistantFixture.ReadOnlyToken })
        {
            client.DefaultRequestHeaders.Authorization = token is null ? null : new AuthenticationHeaderValue("Bearer", token);
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync("/mcp", new { })).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/other")).StatusCode);
        }
    }

    [Theory]
    [InlineData("Mcp:Token", "short")]
    [InlineData("Mcp:Token", "")]
    [InlineData("Mcp:Token", AssistantFixture.ReadOnlyToken)]
    [InlineData("Hestia:ReadOnlyToken", "")]
    [InlineData("Hestia:Url", "hestia-api")]
    [InlineData("Hestia:TimeZone", "Mars/Olympus")]
    public async Task AWrongSetting_StopsTheServerAtStart(string key, string value)
    {
        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => AssistantFixture.StartAsync(new Answer(HttpStatusCode.OK), new() { [key] = value }));

        Assert.Contains(key, error.Message);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, "HESTIA_READONLY_TOKEN")]
    [InlineData(HttpStatusCode.InternalServerError, "not available now")]
    [InlineData(null, "does not answer")]
    public async Task AFailureOfHestia_IsAnErrorThatTheModelCanTell(HttpStatusCode? status, string expected)
    {
        await using var server = await AssistantFixture.StartAsync(new Answer(status));
        await using var mcp = await AssistantFixture.ConnectAsync(server);

        var (text, isError) = await AssistantFixture.CallRawAsync(mcp, "today_overview");

        Assert.True(isError);
        Assert.Contains(expected, text);
    }

    [Theory]
    [InlineData("this_week", "2026-12-28", "2027-01-01")]
    [InlineData("last_week", "2026-12-21", "2026-12-27")]
    [InlineData("This month", "2027-01-01", "2027-01-01")]
    [InlineData("last_month", "2026-12-01", "2026-12-31")]
    [InlineData("last_30_days", "2026-12-03", "2027-01-01")]
    [InlineData("last_12_months", "2026-01-02", "2027-01-01")]
    [InlineData("last_year", "2026-01-01", "2026-12-31")]
    [InlineData("null", "2026-12-01", "2026-12-31")]
    public void Periods(string period, string from, string to)
    {
        var range = Arguments.Range(period, "", null, new DateOnly(2027, 1, 1), "last_month");

        Assert.Equal((DateOnly.Parse(from), DateOnly.Parse(to)), range);
    }

    [Fact]
    public void Periods_RefuseWhatTheyDoNotKnow()
    {
        Assert.Throws<McpException>(() => Arguments.Range("soon", null, null, new DateOnly(2027, 1, 1), "all"));
        Assert.Throws<McpException>(() => Arguments.Range(null, "2026-02-01", "2026-01-01", new DateOnly(2027, 1, 1), "all"));
    }

    [Fact]
    public void Results_LeaveOutNoise_AndSayWhenTheyAreCut()
    {
        var today = new DateOnly(2027, 1, 1);

        Assert.Equal("""{"today":"2027-01-01 Friday","result":{"items":[],"row":{"name":"Café","done":false}}}""",
            ToolResult.Of(today, JsonNode.Parse("""{"items":[],"row":{"name":"Café","color":"#fff","tags":[],"note":null,"done":false}}""")));
        Assert.Contains("[cut: 10 more characters]", ToolResult.Of(today, new JsonObject { ["text"] = new string('a', ToolResult.MaxText + 10) }));

        var long_ = ToolResult.Of(today, new JsonArray([.. Enumerable.Range(0, 5000).Select(number => (JsonNode)$"row {number}")]));
        Assert.Contains("[This result is cut", long_);
        Assert.InRange(long_.Length, ToolResult.MaxCharacters, ToolResult.MaxCharacters + 200);
    }

    /// <summary>Hestia with one answer to everything; null: no connection.</summary>
    private sealed class Answer(HttpStatusCode? status) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            status is { } code
                ? Task.FromResult(new HttpResponseMessage(code) { Content = JsonContent.Create(new { }) })
                : throw new HttpRequestException("No connection.");
    }
}
