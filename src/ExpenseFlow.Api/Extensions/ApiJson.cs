using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace ExpenseFlow.Api.Extensions;

/// <summary>Serializes exactly like a controller returning the object itself.</summary>
public sealed class ApiJson
{
    public const string ContentType = "application/json; charset=utf-8";

    private readonly JsonSerializerOptions _options;

    public ApiJson(IOptions<JsonOptions> options)
    {
        var configured = options.Value.JsonSerializerOptions;

        // MVC's output formatter falls back to the relaxed encoder when none is configured.
        // Without the same fallback, "é" would be written as "\u00e9" here but not there.
        _options = new JsonSerializerOptions(configured)
        {
            Encoder = configured.Encoder ?? JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        };
    }

    public string Serialize<T>(T value) => JsonSerializer.Serialize(value, _options);
}
