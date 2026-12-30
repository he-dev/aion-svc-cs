using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Aion.Data;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Wiretap.Core;
using Wiretap.Data;
using Wiretap.Util;

namespace Aion.Util.Mvc;

public class HandleRequestException
(
    ILogger<HandleRequestException> logger
) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(
        HttpContext context,
        Exception exception,
        CancellationToken cancellationToken)
    {
        using var scope = logger.BeginScopeAbout(Code.CallerOf<HandleRequestException>(),
        [
            ("request.method", context.Request.Method),
            ("request.path", context.Request.Path.Value)
        ]);

        var problem = new ProblemDetails
        {
            Instance = context.Request.Path,
            Extensions =
            {
                ["traceId"] = Activity.Current?.TraceId.ToString() ?? context.TraceIdentifier
            }
        };

        switch (exception)
        {
            case DataConstraintException:
                problem.Status = StatusCodes.Status400BadRequest;
                problem.Title = "Invalid request.";
                problem.Detail = exception.Message;

                logger.Wired.Halt.LogWarning(
                    "Process {request.method} {request.path} - {activity.event:l}: {request.issue}",
                    Wired.FromScope, Wired.FromScope, Wired.FromScope, exception.Message);
                break;

            default:
                problem.Status = StatusCodes.Status500InternalServerError;
                problem.Title = "Unable to process the request.";

                logger.Wired.Fail.LogError(
                    exception,
                    "Process {request.method} {request.path} - {activity.event:l}",
                    Wired.FromScope, Wired.FromScope, Wired.FromScope);
                break;
        }

        await Results.Problem(problem).ExecuteAsync(context);
        return true;
    }
}
