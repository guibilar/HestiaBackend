using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Hestia.Modules.Documents.Contracts;
using Hestia.Modules.Home.Contracts;
using Hestia.Modules.Home.Infrastructure;
using Hestia.Platform.Paging;
using Hestia.Testing;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Wolverine;

namespace Hestia.Modules.Home.Tests;

/// <summary>
/// The host with all modules (<see cref="HestiaApiFactory"/>), with a clock that the test controls: noon in Toronto on
/// October 14th, 2026 (<see cref="Today"/>), and the time zone of the Home module set to Toronto.
/// </summary>
public sealed class HomeHost : IAsyncDisposable
{
    public const string Home = "/api/home";
    public const string Items = "/api/home/items";
    public const string Rooms = "/api/home/rooms";
    public const string TimeZone = "America/Toronto";

    /// <summary>Noon in Toronto on October 14th, 2026.</summary>
    public static readonly DateTimeOffset Now = new(2026, 10, 14, 16, 0, 0, TimeSpan.Zero);

    public static readonly DateOnly Today = new(2026, 10, 14);

    private HttpClient? _client;

    private HomeHost(HestiaApiFactory factory, TestClock clock)
    {
        Factory = factory;
        Clock = clock;
    }

    public HestiaApiFactory Factory { get; }
    public TestClock Clock { get; }
    public HttpClient Client => _client ??= Factory.CreateClient();

    public static HomeHost Start(IReadOnlyDictionary<string, string?>? settings = null, Action<IServiceCollection>? services = null,
        bool signedIn = true, DateTimeOffset? now = null)
    {
        var clock = new TestClock(now ?? Now);
        return new HomeHost(new HestiaApiFactory(Settings(settings), Services(clock, services), signedIn), clock);
    }

    /// <summary>The test settings: the time zone of Home, Tasks, Today, and Alerts, and the Documents OCR off.</summary>
    public static Dictionary<string, string?> Settings(IReadOnlyDictionary<string, string?>? more = null) => TestHost.Settings(new Dictionary<string, string?>
    {
        ["Home:TimeZone"] = TimeZone,
        ["Tasks:TimeZone"] = TimeZone,
        ["Today:TimeZone"] = TimeZone,
        ["Alerts:TimeZone"] = TimeZone,
        ["Documents:Ocr:Enabled"] = "false"
    }, more);

    public static Action<IServiceCollection> Services(TimeProvider clock, Action<IServiceCollection>? more = null) => TestHost.WithClock(clock, more);

    public Task<T> WithDbAsync<T>(Func<HomeDbContext, Task<T>> action) =>
        Factory.WithScopeAsync(provider => action(provider.GetRequiredService<HomeDbContext>()));

    public async Task<RoomDto> CreateRoomAsync(string name, int? sortOrder = null)
    {
        var response = await Client.PostAsJsonAsync(Rooms, new CreateRoomRequest(name, sortOrder), HestiaApiFactory.Json);
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        return await response.ReadAsync<RoomDto>();
    }

    public async Task<List<RoomDto>> RoomsAsync() => await (await Client.GetAsync(Rooms)).ReadAsync<List<RoomDto>>();

    public async Task<ItemDto> CreateAsync(CreateItemRequest request)
    {
        var response = await Client.PostAsJsonAsync(Items, request, HestiaApiFactory.Json);
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        return await response.ReadAsync<ItemDto>();
    }

    public Task<ItemDto> CreateAsync(string name, Guid? roomId = null, decimal? price = null, DateOnly? warrantyUntil = null) =>
        CreateAsync(new CreateItemRequest(name, RoomId: roomId, PurchasePrice: price, WarrantyUntil: warrantyUntil));

    public async Task<ItemDto> GetAsync(Guid id)
    {
        var response = await Client.GetAsync($"{Items}/{id}");
        Assert.True(response.StatusCode == HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        return await response.ReadAsync<ItemDto>();
    }

    public async Task<PaginatedList<ItemSummaryDto>> ListAsync(string query = "")
    {
        var response = await Client.GetAsync($"{Items}?{query}");
        Assert.True(response.StatusCode == HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        return await response.ReadAsync<PaginatedList<ItemSummaryDto>>();
    }

    public async Task<HomeSummaryDto> SummaryAsync() => await (await Client.GetAsync($"{Home}/summary")).ReadAsync<HomeSummaryDto>();

    /// <summary>Uploads a small document (a PNG header is enough: the OCR is off) and returns it.</summary>
    public Task<DocumentDto> UploadDocumentAsync(string title, DateOnly? expiresOn = null) => Client.UploadDocumentAsync(title, expiresOn, "receipt.png");

    /// <summary>Delivers one event to its consumers, as the outbox sender does.</summary>
    public Task DeliverAsync(object message) => Factory.DeliverAsync(message);

    public static Task<HttpValidationProblemDetails> AssertBadRequestAsync(HttpResponseMessage response, string field) =>
        TestHost.AssertBadRequestAsync(response, field);

    public async ValueTask DisposeAsync()
    {
        _client?.Dispose();
        await Factory.DisposeAsync();
    }
}
