using Hestia.Modules.Finance.Application.Models;
using Hestia.Modules.Finance.Application.Services.Interfaces;
using Hestia.Modules.Finance.Contracts;
using Hestia.Platform.Auth;
using Hestia.Platform.Exceptions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;

namespace Hestia.Modules.Finance.Endpoints;

/// <summary>The transactions: add one, import a statement, list, correct, delete and restore, and link to a budget.</summary>
public static class TransactionEndpoints
{
    private const long MaxStatementBytes = 5 * 1024 * 1024;

    // The limit covers the whole multipart body: room for the form's own parts, so a file of up to the 5 MB the clients
    // allow isn't refused for a few hundred bytes of headers.
    private const long MaxRequestBytes = MaxStatementBytes + 64 * 1024;

    public static void Map(IEndpointRouteBuilder finance)
    {
        var transactions = finance.MapGroup("/Transaction");

        transactions.MapPost("", async Task<Created<TransactionOutputDto>> (TransactionInputDto transaction, ITransactionService service,
                CancellationToken cancellationToken) =>
                TypedResults.Created((string?)null,
                    (await service.AddAsync(transaction.ToModel(), transaction.AllowDuplicate, cancellationToken)).ToOutput()))
            .WithName("AddTransaction")
            .WithSummary("Adds a transaction by hand. One that looks like a stored transaction gets 409, unless allowDuplicate is set.");

        transactions.MapPost("/Import", async Task<Results<Ok<ImportResultDto>, ValidationProblem, ProblemHttpResult>> (HttpRequest request,
                IStatementImportService service, CancellationToken cancellationToken) =>
            {
                var form = await ReadImportFormAsync(request, cancellationToken);
                if (form is null)
                {
                    return TypedResults.Problem(statusCode: StatusCodes.Status413PayloadTooLarge, detail: "The statement is larger than 5 MB.");
                }

                var file = form.Files.GetFile("file") ?? throw new InvalidInputException("file", "The file field is required.");
                if (file.Length == 0)
                {
                    throw new InvalidInputException("file", "The statement file is empty.");
                }
                if (file.Length > MaxStatementBytes)
                {
                    return TypedResults.Problem(statusCode: StatusCodes.Status413PayloadTooLarge, detail: "The statement is larger than 5 MB.");
                }

                var import = ReadImport(form);
                if (InputValidationFilter.Validate(import) is { Count: > 0 } errors)
                {
                    return TypedResults.ValidationProblem(errors);
                }

                await using var stream = file.OpenReadStream();
                var result = await service.ImportAsync(stream, import.AccountId!.Value, import.Confirmed, cancellationToken);
                return TypedResults.Ok(result.ToOutput());
            })
            .WithName("ImportStatement")
            .WithSummary("Imports a statement file into an account. Importing an overlapping statement again only adds new rows.")
            .WithDescription(
                "multipart/form-data with the fields: file (the statement, 5 MB at most), accountId, and confirmed (true or " +
                "false). A file that doesn't look like the account's is refused with 409 (code \"account-mismatch\") unless confirmed is true.");

        transactions.MapPost("/Filter", async (TransactionFilterDto? filter, ITransactionService service, CancellationToken cancellationToken) =>
            {
                // The whole start and end days, as IFinanceQueries reads them for the other modules.
                var days = FinanceQueries.WholeDays(filter ?? new TransactionFilterDto());
                return (await service.FilterAsync(days, cancellationToken)).Map(TransactionMapping.ToOutput);
            })
            .ReadOnlyQuery()
            .WithName("FilterTransactions")
            .WithSummary("A page of transactions that match the criteria (all optional). The body can be empty.");

        transactions.MapPut("/{id:guid}", async (Guid id, TransactionUpdateDto update, ITransactionService service, CancellationToken cancellationToken) =>
                (await service.UpdateAsync(id, update.Description, update.CategoryId!.Value, update.Flow, update.Note, update.TagIds, cancellationToken))
                .ToOutput())
            .WithName("UpdateTransaction")
            .WithSummary("Corrects a transaction's description, category, flow, note and tags.")
            .WithDescription("A changed category or flow is then locked against rule changes.");

        transactions.MapPost("/ApplyRules", async (ITransactionService service, CancellationToken cancellationToken) =>
                (await service.ApplyRulesAsync(cancellationToken)).ToOutput())
            .WithName("ApplyTransactionRules")
            .WithSummary("Re-applies the current category and flow rules to stored transactions.");

        transactions.MapDelete("/{id:guid}", async Task<NoContent> (Guid id, ITransactionService service, CancellationToken cancellationToken) =>
            {
                await service.HideAsync(id, cancellationToken);
                return TypedResults.NoContent();
            })
            .WithName("DeleteTransaction")
            .WithSummary("Deletes a transaction from lists, reports and budgets.")
            .WithDescription(
                "It is kept hidden rather than removed, so importing a statement that contains it again doesn't add it back. Restore undoes it.");

        transactions.MapPost("/{id:guid}/Restore", async Task<NoContent> (Guid id, ITransactionService service, CancellationToken cancellationToken) =>
            {
                await service.RestoreAsync(id, cancellationToken);
                return TypedResults.NoContent();
            })
            .WithName("RestoreTransaction")
            .WithSummary("Brings back a deleted (hidden) transaction.");

        transactions.MapPut("/{id:guid}/TransferChecked", async (Guid id, TransferCheckInputDto check, ITransactionService service,
                CancellationToken cancellationToken) =>
                (await service.SetTransferCheckedAsync(id, check.Checked!.Value, cancellationToken)).ToOutput())
            .WithName("SetTransferChecked")
            .WithSummary("Marks a transfer with no other side as checked (the unmatched transfers leave it out), or takes the mark off.")
            .WithDescription("Only a transfer can be marked. The mark moves no balance and changes no report.");

        transactions.MapPost("/Bulk", async (TransactionBulkUpdateDto update, ITransactionService service, CancellationToken cancellationToken) =>
                (await service.BulkUpdateAsync(
                    new BulkUpdate(update.TransactionIds, update.CategoryId, update.Flow, update.BudgetId, update.UnlinkBudget, update.AddTagId,
                        update.RemoveTagId), cancellationToken)).ToOutput())
            .WithName("BulkUpdateTransactions")
            .WithSummary("Sets a category, a flow, a budget or a tag on many transactions at once (up to 500).")
            .WithDescription("A flow that doesn't fit a transaction's direction leaves that one's as it is; the notes say how many.");

        transactions.MapPost("/LinkTransaction", async Task<NoContent> (TransactionLinkInputDto link, ITransactionService service,
                CancellationToken cancellationToken) =>
            {
                await service.LinkTransactionToBudgetAsync(link.BudgetId, link.TransactionId, cancellationToken);
                return TypedResults.NoContent();
            })
            .WithName("LinkTransactionToBudget")
            .WithSummary("Counts a transaction towards a budget.");

        transactions.MapPost("/UnlinkTransaction/{id:guid}", async Task<NoContent> (Guid id, ITransactionService service,
                CancellationToken cancellationToken) =>
            {
                await service.UnlinkTransactionFromBudgetAsync(id, cancellationToken);
                return TypedResults.NoContent();
            })
            .WithName("UnlinkTransactionFromBudget")
            .WithSummary("Stops counting a transaction towards its budget.");
    }

    /// <summary>
    /// Reads the import form. Not with form binding: the minimal API form binding asks for an antiforgery token, and
    /// these endpoints use the session cookie with SameSite=Strict instead (D5). Null: the body is over the limit.
    /// </summary>
    private static async Task<IFormCollection?> ReadImportFormAsync(HttpRequest request, CancellationToken cancellationToken)
    {
        if (!request.HasFormContentType)
        {
            throw new InvalidInputException("file", "Send the statement as multipart/form-data, with the file in the field \"file\".");
        }
        if (request.ContentLength > MaxRequestBytes)
        {
            return null;
        }
        if (request.HttpContext.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limit)
        {
            limit.MaxRequestBodySize = MaxRequestBytes;
        }
        try
        {
            return await request.ReadFormAsync(new FormOptions { MultipartBodyLengthLimit = MaxRequestBytes }, cancellationToken);
        }
        catch (Exception exception) when (exception is InvalidDataException or BadHttpRequestException { StatusCode: StatusCodes.Status413PayloadTooLarge })
        {
            return null;
        }
    }

    private static StatementImportDto ReadImport(IFormCollection form)
    {
        var import = new StatementImportDto();
        if (form["accountId"].FirstOrDefault() is { Length: > 0 } accountId)
        {
            import.AccountId = Guid.TryParse(accountId, out var id)
                ? id
                : throw new InvalidInputException(nameof(StatementImportDto.AccountId), $"The value '{accountId}' is not valid for AccountId.");
        }
        if (form["confirmed"].FirstOrDefault() is { Length: > 0 } confirmed)
        {
            import.Confirmed = bool.TryParse(confirmed, out var value)
                ? value
                : throw new InvalidInputException(nameof(StatementImportDto.Confirmed), $"The value '{confirmed}' is not valid for Confirmed.");
        }
        return import;
    }
}
