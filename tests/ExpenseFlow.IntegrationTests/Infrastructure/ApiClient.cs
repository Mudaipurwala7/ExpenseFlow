using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ExpenseFlow.IntegrationTests.Infrastructure;

/// <summary>Sends requests and reads each response completely, so tests can compare exact bodies.</summary>
public sealed class ApiClient(HttpClient http, string? accessToken)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public Task<ApiResponse> GetAsync(string path) => SendAsync(HttpMethod.Get, path, json: null);

    /// <param name="path">Relative URL.</param>
    /// <param name="body">An object to serialize, or a string that is sent as it is.</param>
    /// <param name="idempotencyKeys">One header per value.</param>
    public Task<ApiResponse> PostAsync(string path, object body, params string[] idempotencyKeys) =>
        SendAsync(HttpMethod.Post, path, body as string ?? JsonSerializer.Serialize(body), idempotencyKeys);

    private async Task<ApiResponse> SendAsync(HttpMethod method, string path, string? json, params string[] idempotencyKeys)
    {
        using var request = new HttpRequestMessage(method, path);
        if (accessToken is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        if (json is not null) request.Content = new StringContent(json, Encoding.UTF8, "application/json");
        foreach (var key in idempotencyKeys) request.Headers.TryAddWithoutValidation("Idempotency-Key", key);

        using var response = await http.SendAsync(request, Ct);
        return new ApiResponse(
            response.StatusCode,
            response.Content.Headers.ContentType?.ToString(),
            response.Headers.Location?.ToString(),
            response.Headers.TryGetValues("Idempotency-Replayed", out var replayed) ? replayed.Single() : null,
            await response.Content.ReadAsStringAsync(Ct));
    }
}

public sealed record ApiResponse(HttpStatusCode Status, string? ContentType, string? Location, string? Replayed, string Body)
{
    private JsonNode? _json;

    public JsonNode Json => _json ??= JsonNode.Parse(Body)!;

    public Guid Id => Json["id"]!.GetValue<Guid>();
    public string RowVersion => Text("rowVersion");

    public string Text(string property) => Json[property]!.GetValue<string>();

    /// <summary>Asserts success and returns the response, for steps that only prepare a test.</summary>
    public ApiResponse Expect(HttpStatusCode status)
    {
        Assert.True(Status == status, $"Expected {(int)status} but got {(int)Status}: {Body}");
        return this;
    }

    /// <summary>Asserts an RFC 7807 response with this status and, if given, this code.</summary>
    public ApiResponse ExpectProblem(HttpStatusCode status, string? code = null)
    {
        Expect(status);
        Assert.StartsWith("application/problem+json", ContentType);
        Assert.Equal((int)status, Json["status"]!.GetValue<int>());
        if (code is not null) Assert.Equal(code, Text("code"));
        return this;
    }

    /// <summary>Asserts a 400 whose errors cover exactly these fields.</summary>
    public void ExpectInvalid(params string[] fields)
    {
        ExpectProblem(HttpStatusCode.BadRequest);
        Assert.Equal(fields.Order(), Json["errors"]!.AsObject().Select(e => e.Key).Order());
    }
}
