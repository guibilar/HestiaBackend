using System.Collections.Concurrent;
using Hestia.Modules.Alerts.Contracts;
using Hestia.Modules.Documents.Application;
using Hestia.Modules.Documents.Contracts;
using Hestia.Modules.Inbox.Application.Mail;
using Hestia.Modules.Inbox.Contracts;
using Hestia.Platform.Paging;
using Hestia.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using MimeKit;

namespace Hestia.Modules.Inbox.Tests;

/// <summary>T102: emails to the Inbox mailbox become notes, and their attachments documents.</summary>
public sealed class MailTests : IDisposable
{
    private static readonly byte[] Png = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNkYAAAAAYAAjCB0C8AAAAASUVORK5CYII=");

    private readonly string _storage = Directory.CreateTempSubdirectory("hestia-inbox-mail-").FullName;

    public void Dispose() => Directory.Delete(_storage, recursive: true);

    /// <summary>A mailbox in memory: the new emails, and the ones marked done.</summary>
    private sealed class FakeMailbox : IInboxMailbox
    {
        public List<InboxMail> New { get; } = [];
        public ConcurrentBag<string> Done { get; } = [];

        public Task<IReadOnlyList<InboxMail>> ReadNewAsync(int max, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<InboxMail>>(New.Where(m => !Done.Contains(m.Uid)).Take(max).ToList());

        public Task DoneAsync(IReadOnlyCollection<string> uids, CancellationToken cancellationToken)
        {
            foreach (var uid in uids)
            {
                Done.Add(uid);
            }
            return Task.CompletedTask;
        }
    }

    /// <summary>Documents that fail as a full disk would.</summary>
    private sealed class FailingIntake : IDocumentIntake
    {
        public Task<DocumentDto> AddAsync(DocumentIntake intake, CancellationToken cancellationToken = default) =>
            throw new IOException("No space left on device.");

        public Task RemoveAsync(Guid documentId, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    /// <summary>The real Documents, but a file named "bad.png" fails while <see cref="Fail"/> is set.</summary>
    private sealed class FlakyIntake(IDocumentIntake inner, FlakyIntake.Switch state) : IDocumentIntake
    {
        public sealed class Switch
        {
            public bool Fail { get; set; } = true;
        }

        public Task<DocumentDto> AddAsync(DocumentIntake intake, CancellationToken cancellationToken = default) =>
            state.Fail && intake.Files.Any(f => f.FileName == "bad.png")
                ? throw new IOException("No space left on device.")
                : inner.AddAsync(intake, cancellationToken);

        public Task RemoveAsync(Guid documentId, CancellationToken cancellationToken = default) =>
            inner.RemoveAsync(documentId, cancellationToken);
    }

    private HestiaApiFactory Host(FakeMailbox mailbox, Action<IServiceCollection>? services = null) => new(
        new Dictionary<string, string?>
        {
            ["Documents:StoragePath"] = _storage,
            ["Documents:Ocr:Enabled"] = "false",
            // The worker stays off; the tests run the reader themselves.
            ["Inbox:Mail:AllowedSenders"] = "me@example.com, @hydro.example"
        },
        collection =>
        {
            collection.RemoveAll<IInboxMailbox>();
            collection.AddSingleton<IInboxMailbox>(mailbox);
            services?.Invoke(collection);
        });

    private static Task<InboxMailResult> ReadAsync(HestiaApiFactory factory) =>
        factory.WithScopeAsync(services => services.GetRequiredService<InboxMailReader>().ReadAsync(CancellationToken.None));

    [Fact]
    public async Task AnEmailFromAnAllowedSender_BecomesANote_WithItsAttachmentsAsDocuments()
    {
        var mailbox = new FakeMailbox();
        mailbox.New.Add(new InboxMail("1", "<bill-1@hydro.example>", "bills@hydro.example", "Hydro <bills@hydro.example>",
            "Your October bill", "Amount due: $84.12\nDue on November 5.",
            [new InboxMailAttachment("bill.png", Png), new InboxMailAttachment("terms.docx", [1, 2, 3, 4, 5])]));
        mailbox.New.Add(new InboxMail("2", "<spam@else.example>", "promo@else.example", "Promo", "Buy now", "Cheap!", []));
        await using var factory = Host(mailbox);
        var client = factory.CreateClient();

        var result = await ReadAsync(factory);

        Assert.Equal(new InboxMailResult(Notes: 1, Documents: 1, Ignored: 1, Duplicates: 0), result);
        // Both emails are done: the ignored one is not read again.
        Assert.Equal(["1", "2"], mailbox.Done.Order());
        var note = Assert.Single((await (await client.GetAsync("/api/inbox")).ReadAsync<PaginatedList<InboxItemDto>>()).Items);
        Assert.Equal((InboxSource.Email, "Hydro <bills@hydro.example>"), (note.Source, note.From));
        Assert.StartsWith("Your October bill\n\nAmount due: $84.12\nDue on November 5.\n\nNot added to Documents: terms.docx", note.Text);
        var documentId = Assert.Single(note.DocumentIds!);
        var document = await (await client.GetAsync($"/api/documents/{documentId}")).ReadAsync<DocumentDto>();
        Assert.Equal("bill", document.Title);
        Assert.Equal(["email"], document.Tags);
        Assert.Contains("Your October bill", document.Notes);
    }

    [Fact]
    public async Task TheSameEmailAgain_MakesNoSecondNote()
    {
        var mailbox = new FakeMailbox();
        var mail = new InboxMail("1", "<a@example.com>", "me@example.com", "Me <me@example.com>", "Idea", null, []);
        mailbox.New.Add(mail);
        await using var factory = Host(mailbox);
        await ReadAsync(factory);

        // The move to the done folder failed: the same email comes again with a new uid.
        mailbox.New.Add(mail with { Uid = "7" });
        var again = await ReadAsync(factory);

        Assert.Equal(1, again.Duplicates);
        Assert.Single((await (await factory.CreateClient().GetAsync("/api/inbox")).ReadAsync<PaginatedList<InboxItemDto>>()).Items);
    }

    [Fact]
    public async Task AnEmailThatFails_StillMarksTheEmailsBeforeItDone()
    {
        var mailbox = new FakeMailbox();
        // No Message-ID: only the done mark keeps it from becoming a note again.
        mailbox.New.Add(new InboxMail("1", null, "me@example.com", "me@example.com", "Idea", null, []));
        mailbox.New.Add(new InboxMail("2", "<b@example.com>", "me@example.com", "me@example.com", "Bill", null,
            [new InboxMailAttachment("bill.png", Png)]));
        await using var factory = Host(mailbox, services =>
        {
            services.RemoveAll<IDocumentIntake>();
            services.AddScoped<IDocumentIntake, FailingIntake>();
        });

        await Assert.ThrowsAsync<IOException>(() => ReadAsync(factory));
        await Assert.ThrowsAsync<IOException>(() => ReadAsync(factory));

        Assert.Equal(["1"], mailbox.Done);
        var note = Assert.Single((await (await factory.CreateClient().GetAsync("/api/inbox")).ReadAsync<PaginatedList<InboxItemDto>>()).Items);
        Assert.Equal("Idea", note.Text);
    }

    [Fact]
    public async Task AnEmailThatFails_LeavesNoDocuments_SoTheNextReadDoesNotAddThemTwice()
    {
        var mailbox = new FakeMailbox();
        mailbox.New.Add(new InboxMail("1", "<two@example.com>", "me@example.com", "me@example.com", "Bills", null,
            [new InboxMailAttachment("good.png", Png), new InboxMailAttachment("bad.png", Png)]));
        var state = new FlakyIntake.Switch();
        await using var factory = Host(mailbox, services =>
        {
            services.AddSingleton(state);
            services.RemoveAll<IDocumentIntake>();
            services.AddScoped<IDocumentIntake>(provider => new FlakyIntake(
                new DocumentIntakeService(provider.GetRequiredService<DocumentService>()), state));
        });

        await Assert.ThrowsAsync<IOException>(() => ReadAsync(factory));
        state.Fail = false;
        Assert.Equal(2, (await ReadAsync(factory)).Documents);

        var documents = await (await factory.CreateClient().GetAsync("/api/documents")).ReadAsync<PaginatedList<DocumentSummaryDto>>();
        Assert.Equal(2, documents.TotalCount);
    }

    [Fact]
    public async Task AnEmailWithNulCharacters_BecomesANoteWithoutThem()
    {
        // PostgreSQL refuses NUL in text: the save failed, and the email failed again at each read.
        var mailbox = new FakeMailbox();
        mailbox.New.Add(new InboxMail("1", "<n@example.com>\0", "me@example.com", "Me\0 <me@example.com>", "Ide\0a", "Line\0 one", []));
        await using var factory = Host(mailbox);

        var result = await ReadAsync(factory);

        Assert.Equal(1, result.Notes);
        var note = Assert.Single((await (await factory.CreateClient().GetAsync("/api/inbox")).ReadAsync<PaginatedList<InboxItemDto>>()).Items);
        Assert.Equal(("Idea\n\nLine one", "Me <me@example.com>"), (note.Text, note.From));
    }

    [Fact]
    public async Task ASenderWithSpacesPastTheLimit_IsTrimmed_NotCut()
    {
        // Longer than the limit only with its spaces: the cut after the trim went past the end.
        var mailbox = new FakeMailbox();
        mailbox.New.Add(new InboxMail("1", null, "me@example.com", "Me <me@example.com>" + new string(' ', InboxLimits.MaxFromLength),
            "Idea", null, []));
        await using var factory = Host(mailbox);

        Assert.Equal(1, (await ReadAsync(factory)).Notes);
        var note = Assert.Single((await (await factory.CreateClient().GetAsync("/api/inbox")).ReadAsync<PaginatedList<InboxItemDto>>()).Items);
        Assert.Equal("Me <me@example.com>", note.From);
    }

    [Fact]
    public void ANote_HasTheSubject_ThenTheText_AndIsCutToTheLimit()
    {
        var mail = new InboxMail("1", null, "me@example.com", "me@example.com", null, new string('x', 5000), []);

        var text = InboxMailReader.NoteText(mail, []);

        Assert.StartsWith("Email from me@example.com\n\nxxx", text);
        Assert.Equal(InboxLimits.MaxTextLength, text.Length);
        Assert.EndsWith("…", text);
    }

    [Fact]
    public async Task ACut_DoesNotSplitAnEmoji()
    {
        // Half of an emoji is not valid text: PostgreSQL refuses it.
        var from = new string('x', InboxLimits.MaxFromLength - 1) + "😀";
        var mailbox = new FakeMailbox();
        mailbox.New.Add(new InboxMail("1", null, "me@example.com", from, null, new string('x', InboxLimits.MaxTextLength) + "😀", []));
        await using var factory = Host(mailbox);

        Assert.Equal(1, (await ReadAsync(factory)).Notes);
        var note = Assert.Single((await (await factory.CreateClient().GetAsync("/api/inbox")).ReadAsync<PaginatedList<InboxItemDto>>()).Items);
        Assert.Equal(new string('x', InboxLimits.MaxFromLength - 1), note.From);
        var subject = new string('x', InboxLimits.MaxTextLength - 2) + "😀";
        var text = InboxMailReader.NoteText(new InboxMail("2", null, "me@example.com", "me@example.com", subject, "More", []), []);
        Assert.Equal(new string('x', InboxLimits.MaxTextLength - 2) + "…", text);
    }

    [Fact]
    public void AMimeMessage_GivesTheSender_TheText_OfAnHtmlBody_AndTheFiles()
    {
        var builder = new BodyBuilder { HtmlBody = "<html><style>p{}</style><body><p>Hello&nbsp;<b>there</b></p><p>Line two</p></body></html>" };
        builder.Attachments.Add("receipt.pdf", [37, 80, 68, 70], new ContentType("application", "pdf"));
        var message = new MimeMessage { Subject = "Receipt", MessageId = "m-1@example.com" };
        message.From.Add(new MailboxAddress("Ana Souza", "Ana@Example.com"));
        message.Body = builder.ToMessageBody();

        var mail = ImapInboxMailbox.Read("9", message);

        Assert.Equal(("9", "m-1@example.com", "Ana@Example.com", "Ana Souza <Ana@Example.com>", "Receipt"),
            (mail.Uid, mail.MessageId, mail.FromAddress, mail.From, mail.Subject));
        Assert.Equal("Hello there\nLine two", mail.Text?.Replace(" ", " "));
        var file = Assert.Single(mail.Attachments);
        Assert.Equal(("receipt.pdf", 4), (file.FileName, file.Content.Length));
    }

    [Fact]
    public void AnHtmlBodyMadeToBeSlow_IsReadInLinearTime()
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        HtmlText.ToText(string.Concat(Enumerable.Repeat("<script>", 200_000)));
        HtmlText.ToText(new string('<', 1_000_000));
        HtmlText.ToText("<p>" + new string('x', 5_000_000));
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10), $"took {watch.Elapsed}");
        Assert.Equal("a\nb", HtmlText.ToText("<SCRIPT type=x>alert(1)</script >a<br/><style>p{}</style>b"));
    }

    private static HeaderList Headers(params string[] lines)
    {
        var message = MimeMessage.Load(new MemoryStream(System.Text.Encoding.ASCII.GetBytes(string.Join("\r\n", lines) + "\r\n\r\nBody")));
        return message.Headers;
    }

    private static readonly InboxMailOptions Strict = new() { AllowedSenders = "me@example.com, @hydro.example", MaxMessageSizeMb = 1 };

    [Theory]
    // DMARC passed for the sender's domain.
    [InlineData("mx.example.net; dkim=pass header.i=@example.com; spf=pass smtp.mailfrom=me@example.com; dmarc=pass (p=NONE) header.from=example.com", "me@example.com", true)]
    // DKIM of the sender's domain, or of a parent domain.
    [InlineData("mx.example.net; dkim=pass header.d=example.com header.s=s1", "me@example.com", true)]
    [InlineData("mx.example.net; dkim=pass header.d=hydro.example", "bills@mail.hydro.example", true)]
    // DKIM of another domain, a failed DMARC, or DMARC for another domain.
    [InlineData("mx.example.net; dkim=pass header.d=evil.example; spf=pass smtp.mailfrom=evil.example", "me@example.com", false)]
    [InlineData("mx.example.net; dkim=fail header.d=example.com; dmarc=fail header.from=example.com", "me@example.com", false)]
    [InlineData("mx.example.net; dmarc=pass header.from=evil.example", "me@example.com", false)]
    [InlineData("mx.example.net; none", "me@example.com", false)]
    public void OnlyAnAuthenticatedSender_Counts(string results, string from, bool authenticated) =>
        Assert.Equal(authenticated, InboxMailCheck.IsAuthenticated(Headers($"Authentication-Results: {results}", $"From: {from}"), from, null));

    [Fact]
    public void OnlyTheHeaderOfTheReceivingServer_Counts()
    {
        // The receiving server adds its header on top; the sender wrote the one below.
        var headers = Headers(
            "Authentication-Results: mx.google.com; dmarc=fail header.from=example.com",
            "Authentication-Results: mx.google.com; dmarc=pass header.from=example.com",
            "From: me@example.com");
        Assert.False(InboxMailCheck.IsAuthenticated(headers, "me@example.com", null));
        Assert.False(InboxMailCheck.IsAuthenticated(headers, "me@example.com", "mx.google.com"));

        // With the server's name, a header of another server on top does not count.
        var other = Headers(
            "Authentication-Results: relay.example.org; dmarc=fail header.from=example.com",
            "Authentication-Results: mx.google.com; dmarc=pass header.from=example.com",
            "From: me@example.com");
        Assert.True(InboxMailCheck.IsAuthenticated(other, "me@example.com", "mx.google.com"));
        Assert.False(InboxMailCheck.IsAuthenticated(other, "me@example.com", null));

        Assert.False(InboxMailCheck.IsAuthenticated(Headers("From: me@example.com"), "me@example.com", null));
    }

    [Fact]
    public void AnEmail_IsRefused_WhenTheSenderIsNotAllowed_NotAuthenticated_OrTheEmailIsTooLarge()
    {
        const string pass = "Authentication-Results: mx.example.net; dmarc=pass header.from=example.com";
        Assert.Null(InboxMailCheck.Refusal(Strict, Headers(pass, "From: Me <me@example.com>"), 1000));
        Assert.Contains("allowed", InboxMailCheck.Refusal(Strict, Headers(pass, "From: you@example.com"), 1000));
        Assert.Contains("authenticate", InboxMailCheck.Refusal(Strict, Headers("From: me@example.com"), 1000));
        Assert.Contains("larger", InboxMailCheck.Refusal(Strict, Headers(pass, "From: me@example.com"), 2 * 1024 * 1024));
        // A mail server without the header: the check can be turned off.
        var open = new InboxMailOptions { AllowedSenders = "me@example.com", RequireAuthentication = false };
        Assert.Null(InboxMailCheck.Refusal(open, Headers("From: me@example.com"), null));

        var mail = ImapInboxMailbox.HeadersOnly("4", Headers("From: Me <me@example.com>", "Subject: Hi", "Message-ID: <x@example.com>"), "why");
        Assert.Equal(("4", "x@example.com", "me@example.com", "Me <me@example.com>", "Hi", "why"),
            (mail.Uid, mail.MessageId, mail.FromAddress, mail.From, mail.Subject, mail.Refused));
        Assert.Empty(mail.Attachments);
    }

    [Fact]
    public async Task AnEmailThatTheMailboxRefused_BecomesNoNote_AndIsMarkedDone()
    {
        var mailbox = new FakeMailbox();
        mailbox.New.Add(new InboxMail("1", "<r@example.com>", "me@example.com", "me@example.com", "Fake", null, [], "not authenticated"));
        using var factory = Host(mailbox);

        var result = await ReadAsync(factory);

        Assert.Equal(new InboxMailResult(0, 0, 1, 0), result);
        Assert.Contains("1", mailbox.Done);
    }

    [Theory]
    [InlineData("me@example.com", true)]
    [InlineData("ME@Example.com", true)]
    [InlineData("bills@hydro.example", true)]
    [InlineData("bills@hydro.example.evil", false)]
    [InlineData("you@example.com", false)]
    public void OnlyTheAllowedSenders_AreTaken(string address, bool allowed) =>
        Assert.Equal(allowed, new InboxMailOptions { AllowedSenders = "me@example.com; @hydro.example" }.Allows(address));

    [Fact]
    public void TheMailbox_NeedsItsSettings_AndAllowedSenders_WhenItIsOn()
    {
        Assert.True(new InboxMailOptions().IsValid());
        Assert.False(new InboxMailOptions { Enabled = true, Host = "imap.example.com", Username = "u", Password = "p" }.IsValid());
        Assert.True(new InboxMailOptions { Enabled = true, Host = "imap.example.com", Username = "u", Password = "p", AllowedSenders = "me@example.com" }.IsValid());
    }

    [Fact]
    public async Task ReadsThatFailForAnHour_RaiseAWarning_AndASuccessResolvesIt()
    {
        var state = new InboxMailState();
        var options = new FixedOptions(new InboxMailOptions { Enabled = true, Username = "hestia.inbox@example.com" });
        var alerts = new InboxMailAlerts(state, options);
        var zone = TimeZoneInfo.FindSystemTimeZoneById("America/Toronto");
        var start = new DateTimeOffset(2026, 10, 16, 12, 0, 0, TimeSpan.Zero);
        AlertCheckContext At(DateTimeOffset now) => new(DateOnly.FromDateTime(now.Date), zone, now);

        state.Failed(start, "Authentication failed.");
        Assert.Empty((await alerts.CheckAsync(At(start.AddMinutes(59)), CancellationToken.None)).Alerts);
        var alert = Assert.Single((await alerts.CheckAsync(At(start.AddMinutes(61)), CancellationToken.None)).Alerts);
        Assert.Equal((InboxMailAlerts.Key, AlertSeverity.Warning), (alert.Key, alert.Severity));
        Assert.Equal(AlertValue.Plain("Authentication failed."), alert.Values["error"]);

        state.Succeeded(start.AddMinutes(70));
        var after = await alerts.CheckAsync(At(start.AddMinutes(71)), CancellationToken.None);
        Assert.Empty(after.Alerts);
        Assert.Contains(InboxMailAlerts.Key, after.Covered);
    }

    private sealed class FixedOptions(InboxMailOptions value) : IOptionsMonitor<InboxMailOptions>
    {
        public InboxMailOptions CurrentValue => value;

        public InboxMailOptions Get(string? name) => value;

        public IDisposable? OnChange(Action<InboxMailOptions, string?> listener) => null;
    }
}
