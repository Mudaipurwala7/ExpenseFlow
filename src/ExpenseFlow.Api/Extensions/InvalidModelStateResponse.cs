using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace ExpenseFlow.Api.Extensions;

/// <summary>
/// Shapes the automatic 400 that <c>[ApiController]</c> returns when binding fails, so a
/// malformed body reads like every other validation error: keyed by field path, without
/// CLR type names or parser positions.
/// </summary>
internal static class InvalidModelStateResponse
{
    public static IActionResult Create(ActionContext context)
    {
        var bodyParameters = context.ActionDescriptor.Parameters
            .Where(p => p.BindingInfo?.BindingSource == BindingSource.Body)
            .Select(p => p.Name)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var hasJsonError = context.ModelState.Keys.Any(k => k.StartsWith('$'));
        var errors = new ModelStateDictionary();

        foreach (var (key, entry) in context.ModelState)
        {
            if (entry.Errors.Count == 0) continue;

            if (key.StartsWith('$'))
            {
                // "$.lineItems[0].category" -> "lineItems[0].category"; "$" -> "body"
                var field = key.TrimStart('$').TrimStart('.');
                errors.AddModelError(
                    field.Length == 0 ? "body" : field,
                    field.Length == 0
                        ? "The request body is not valid JSON."
                        : "The value is missing, malformed or of the wrong type.");
            }
            else if (hasJsonError && bodyParameters.Contains(key))
            {
                // "The request field is required." is only an echo of the JSON error above.
            }
            else
            {
                foreach (var error in entry.Errors)
                {
                    errors.AddModelError(JsonNamingPolicy.CamelCase.ConvertName(key), error.ErrorMessage);
                }
            }
        }

        var problem = context.HttpContext.RequestServices
            .GetRequiredService<ProblemDetailsFactory>()
            .CreateValidationProblemDetails(context.HttpContext, errors);

        return new BadRequestObjectResult(problem) { ContentTypes = { "application/problem+json" } };
    }
}
