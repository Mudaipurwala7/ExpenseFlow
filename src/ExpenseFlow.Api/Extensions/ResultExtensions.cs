using ExpenseFlow.Application.Common;
using Microsoft.AspNetCore.Mvc;

namespace ExpenseFlow.Api.Extensions;

internal static class ResultExtensions
{
    /// <summary>Maps an application <see cref="Error"/> to the matching problem response.</summary>
    public static ActionResult ToProblem(this ControllerBase controller, Error error)
    {
        if (error.Type == ErrorType.Validation)
        {
            foreach (var (field, messages) in error.ValidationErrors ?? new Dictionary<string, string[]>())
            {
                foreach (var message in messages)
                {
                    controller.ModelState.AddModelError(field, message);
                }
            }

            return controller.ValidationProblem(controller.ModelState);
        }

        var statusCode = error.Type switch
        {
            ErrorType.Unauthorized => StatusCodes.Status401Unauthorized,
            ErrorType.Forbidden => StatusCodes.Status403Forbidden,
            ErrorType.NotFound => StatusCodes.Status404NotFound,
            _ => StatusCodes.Status500InternalServerError,
        };

        return controller.Problem(
            detail: error.Message,
            statusCode: statusCode,
            extensions: new Dictionary<string, object?> { ["code"] = error.Code });
    }
}
