using Hestia.Modules.Finance.Domain.Exceptions;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Hestia.Modules.Finance.Endpoints;

/// <summary>
/// The answer to a statement that does not look like the account's (<see cref="AccountMismatchException"/>): 409 with
/// the code <see cref="AccountMismatchException.Code"/>, so the client asks whether to import it anyway. The platform's
/// handler (<c>ApiExceptionHandler</c>) answers every other exception: the finance exceptions derive from the platform's.
/// </summary>
public sealed class AccountMismatchHandler(IProblemDetailsService problemDetails) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext context, Exception exception, CancellationToken cancellationToken)
    {
        if (exception is not AccountMismatchException)
        {
            return false;
        }
        context.Response.StatusCode = StatusCodes.Status409Conflict;
        return await problemDetails.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = context,
            Exception = exception,
            ProblemDetails = new ProblemDetails
            {
                Status = StatusCodes.Status409Conflict,
                Title = "Account mismatch",
                Detail = exception.Message,
                Extensions = { ["code"] = AccountMismatchException.Code }
            }
        });
    }
}
