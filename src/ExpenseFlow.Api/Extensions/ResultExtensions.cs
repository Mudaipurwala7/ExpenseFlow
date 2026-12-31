using ExpenseFlow.Application.Common;
using Microsoft.AspNetCore.Mvc;

namespace ExpenseFlow.Api.Extensions;

internal static class ResultExtensions
{
    /// <summary>Maps an application <see cref="Error"/> to the matching problem response.</summary>
    public static ActionResult ToProblem(this ControllerBase controller, Error error)
    {
        switch (error.Type)
        {
            case ErrorType.Validation:
                foreach (var (field, messages) in error.ValidationErrors ?? new Dictionary<string, string[]>())
                {
                    foreach (var message in messages)
                    {
                        controller.ModelState.AddModelError(field, message);
                    }
                }

                return controller.ValidationProblem(controller.ModelState);

            case ErrorType.NotFound:
                return controller.Problem(detail: error.Message, statusCode: StatusCodes.Status404NotFound, title: "Resource not found");

            case ErrorType.Conflict:
                return controller.Problem(detail: error.Message, statusCode: StatusCodes.Status409Conflict, title: "Conflict");

            default:
                return controller.Problem(detail: error.Message, statusCode: StatusCodes.Status500InternalServerError);
        }
    }
}
