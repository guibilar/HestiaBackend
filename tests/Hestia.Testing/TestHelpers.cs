using System.Net;
using System.Net.Http.Headers;
using Hestia.Modules.Documents.Contracts;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Wolverine;

namespace Hestia.Testing;

/// <summary>A clock that a test sets and moves.</summary>
public sealed class TestClock(DateTimeOffset now) : TimeProvider
{
    public DateTimeOffset Now { get; set; } = now;

    public override DateTimeOffset GetUtcNow() => Now;
}

/// <summary>Small helpers for the tests.</summary>
public static class Wait
{
    /// <summary>Reads until <paramref name="done"/> is true, or 15 seconds passed. Returns the last value.</summary>
    public static async Task<T> UntilAsync<T>(Func<Task<T>> read, Func<T, bool> done)
    {
        var deadline = DateTimeOffset.UtcNow.AddSeconds(15);
        while (true)
        {
            var value = await read();
            if (done(value) || DateTimeOffset.UtcNow > deadline)
            {
                return value;
            }
            await Task.Delay(50);
        }
    }
}

/// <summary>The setup that the test hosts of the modules share.</summary>
public static class TestHost
{
    /// <summary>The settings of a host: <paramref name="settings"/>, then <paramref name="more"/> (it wins).</summary>
    public static Dictionary<string, string?> Settings(IReadOnlyDictionary<string, string?> settings, IReadOnlyDictionary<string, string?>? more = null)
    {
        var all = new Dictionary<string, string?>(settings);
        foreach (var (key, value) in more ?? new Dictionary<string, string?>())
        {
            all[key] = value;
        }
        return all;
    }

    /// <summary>The services of a host with the clock of the test, then <paramref name="more"/>.</summary>
    public static Action<IServiceCollection> WithClock(TimeProvider clock, Action<IServiceCollection>? more = null) => services =>
    {
        services.RemoveAll<TimeProvider>();
        services.AddSingleton(clock);
        more?.Invoke(services);
    };

    /// <summary>Delivers one event through Wolverine, as the outbox sender does: all its consumers run, and the call waits for them.</summary>
    public static async Task DeliverAsync(this HestiaApiFactory factory, object message)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IMessageBus>().InvokeAsync(message);
    }

    /// <summary>Uploads a small document (a PNG header is enough when the OCR is off) and returns it.</summary>
    public static async Task<DocumentDto> UploadDocumentAsync(this HttpClient client, string title, DateOnly? expiresOn = null, string fileName = "file.png")
    {
        using var form = new MultipartFormDataContent();
        form.Add(new StringContent(title), "title");
        if (expiresOn is { } day)
        {
            form.Add(new StringContent(day.ToString("yyyy-MM-dd")), "expiresOn");
        }
        // New content for each document (the bytes after the header differ).
        var file = new ByteArrayContent([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, .. Guid.NewGuid().ToByteArray()]);
        file.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        form.Add(file, "files", fileName);
        var response = await client.PostAsync("/api/documents", form);
        if (response.StatusCode != HttpStatusCode.Created)
        {
            throw new InvalidOperationException($"The upload answered {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        }
        return await response.ReadAsync<DocumentDto>();
    }

    /// <summary>Checks that the answer is a 400 validation problem with an error for <paramref name="field"/>. Returns the problem.</summary>
    public static async Task<HttpValidationProblemDetails> AssertBadRequestAsync(HttpResponseMessage response, string field)
    {
        if (response.StatusCode != HttpStatusCode.BadRequest)
        {
            throw new InvalidOperationException($"Expected 400, but the answer is {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        }
        var problem = await response.ReadAsync<HttpValidationProblemDetails>();
        if (!problem.Errors.ContainsKey(field))
        {
            throw new InvalidOperationException($"No error for {field}: {string.Join(", ", problem.Errors.Keys)}");
        }
        return problem;
    }
}
