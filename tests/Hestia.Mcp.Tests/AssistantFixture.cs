using System.Collections.Concurrent;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Hestia.Testing;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace Hestia.Mcp.Tests;

/// <summary>
/// The real chain: an MCP client, the tool server, and the real host of Hestia with its real sign-in and read-only token.
/// </summary>
public sealed class AssistantFixture : IAsyncLifetime
{
    public const string ReadOnlyToken = "a-read-only-token-long-enough-for-the-check";
    public const string AccessToken = "an-access-token-long-enough-for-the-tool-server";
    private const string Password = "a-long-enough-password";

    private readonly HestiaApiFactory _hestia = new(new Dictionary<string, string?>
    {
        ["Documents:Ocr:Enabled"] = "false",
        ["Identity:ReadOnlyToken"] = ReadOnlyToken,
        ["Identity:InitialUser:Username"] = "owner",
        ["Identity:InitialUser:Password"] = Password
    }, signedIn: false);

    private WebApplication? _server;

    /// <summary>The user, signed in with full access, to put data into Hestia.</summary>
    public HttpClient Owner { get; private set; } = null!;

    public McpClient Mcp { get; private set; } = null!;

    /// <summary>Each request that the tool server sent to Hestia, with the answer.</summary>
    public ConcurrentQueue<(string Method, string Path, int Status)> Requests { get; } = [];

    public async ValueTask InitializeAsync()
    {
        Owner = _hestia.CreateClient();
        (await Owner.PostAsJsonAsync("/api/Auth/login", new { username = "owner", password = Password })).EnsureSuccessStatusCode();

        _server = await StartAsync(new RecordRequests(Requests) { InnerHandler = _hestia.Server.CreateHandler() });
        Mcp = await ConnectAsync(_server);
    }

    public async ValueTask DisposeAsync()
    {
        await Mcp.DisposeAsync();
        await _server!.DisposeAsync();
        await _hestia.DisposeAsync();
    }

    /// <summary>Starts a tool server that sends its requests to <paramref name="hestia"/>.</summary>
    public static async Task<WebApplication> StartAsync(HttpMessageHandler hestia, Dictionary<string, string?>? settings = null)
    {
        var server = McpHost.Build([], builder =>
        {
            builder.WebHost.UseTestServer();
            builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Hestia:Url"] = "http://localhost",
                ["Hestia:ReadOnlyToken"] = ReadOnlyToken,
                ["Hestia:TimeZone"] = "America/Toronto",
                ["Mcp:Token"] = AccessToken
            });
            builder.Configuration.AddInMemoryCollection(settings ?? []);
            builder.Services.AddHttpClient<HestiaClient>().ConfigurePrimaryHttpMessageHandler(() => hestia);
        });
        await server.StartAsync();
        return server;
    }

    public static Task<McpClient> ConnectAsync(WebApplication server) =>
        McpClient.CreateAsync(new HttpClientTransport(new HttpClientTransportOptions
        {
            Endpoint = new Uri("http://localhost/mcp"),
            TransportMode = HttpTransportMode.StreamableHttp,
            AdditionalHeaders = new Dictionary<string, string> { ["Authorization"] = $"Bearer {AccessToken}" }
        }, server.GetTestClient()));

    /// <summary>Calls a tool that must work, and gives its "result".</summary>
    public async Task<JsonNode> CallAsync(string tool, object? arguments = null)
    {
        var (text, isError) = await CallRawAsync(Mcp, tool, arguments);
        Assert.False(isError, $"{tool}: {text}");
        return JsonNode.Parse(text)!["result"]!;
    }

    public static async Task<(string Text, bool IsError)> CallRawAsync(McpClient mcp, string tool, object? arguments = null)
    {
        var values = arguments?.GetType().GetProperties().ToDictionary(property => property.Name, property => property.GetValue(arguments));
        var result = await mcp.CallToolAsync(tool, values);
        return (Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text, result.IsError == true);
    }

    /// <summary>Adds something as the user, and gives the answer.</summary>
    public async Task<JsonNode> AddAsync(string path, object body)
    {
        var response = await Owner.PostAsJsonAsync(path, body);
        Assert.True(response.IsSuccessStatusCode, $"{path}: {response.StatusCode} {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<JsonNode>())!;
    }

    /// <summary>Uploads a document as the user, and gives its id.</summary>
    public async Task<string> AddDocumentAsync(string title, string kind)
    {
        var file = new ByteArrayContent("%PDF-1.4\n%%EOF"u8.ToArray());
        file.Headers.ContentType = new("application/pdf");
        using var form = new MultipartFormDataContent
        {
            { new StringContent(title), "title" }, { new StringContent(kind), "kind" }, { file, "files", "file.pdf" }
        };
        var response = await Owner.PostAsync("/api/documents", form);
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return (string)(await response.Content.ReadFromJsonAsync<JsonNode>())!["id"]!;
    }

    private sealed class RecordRequests(ConcurrentQueue<(string, string, int)> requests) : DelegatingHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var response = await base.SendAsync(request, cancellationToken);
            requests.Enqueue((request.Method.Method, request.RequestUri!.AbsolutePath, (int)response.StatusCode));
            return response;
        }
    }
}
