using System.Net;
using System.Text.Json.Nodes;
using ExpenseFlow.IntegrationTests.Infrastructure;

namespace ExpenseFlow.IntegrationTests;

public sealed class HealthAndOpenApiTests(ApiFixture api) : IntegrationTest(api)
{
    [Fact]
    public async Task Health_reports_healthy_without_a_token()
    {
        var response = await Api.AnonymousClient().GetAsync("/health");

        response.Expect(HttpStatusCode.OK);
        Assert.Equal("Healthy", response.Body);
    }

    [Fact]
    public async Task OpenApi_lists_every_endpoint_and_marks_the_ones_that_need_a_token()
    {
        var document = (await Api.AnonymousClient().GetAsync("/openapi/v1.json")).Expect(HttpStatusCode.OK).Json;

        var scheme = document["components"]!["securitySchemes"]!["Bearer"]!;
        Assert.Equal("http", scheme["type"]!.GetValue<string>());
        Assert.Equal("bearer", scheme["scheme"]!.GetValue<string>());

        var operations = document["paths"]!.AsObject()
            .SelectMany(path => path.Value!.AsObject(), (path, operation) =>
                $"{operation.Key.ToUpperInvariant()} {path.Key}{(operation.Value!["security"] is JsonArray { Count: > 0 } ? " [token]" : "")}")
            .Order();
        Assert.Equal(
            new[]
            {
                "POST /api/auth/login",
                "POST /api/auth/refresh",
                "POST /api/auth/logout [token]",
                "GET /api/expenses [token]",
                "POST /api/expenses [token]",
                "GET /api/expenses/{id} [token]",
                "POST /api/expenses/{id}/manager-approve [token]",
                "POST /api/expenses/{id}/finance-approve [token]",
                "POST /api/expenses/{id}/reject [token]",
                "GET /api/reports/department-spend [token]",
                "GET /api/reports/aging-queue [token]",
            }.Order(),
            operations);
    }

    [Fact]
    public async Task OpenApi_describes_the_idempotency_key()
    {
        var document = (await Api.AnonymousClient().GetAsync("/openapi/v1.json")).Json;

        var header = document["paths"]!["/api/expenses"]!["post"]!["parameters"]!.AsArray()
            .Single(p => p!["name"]!.GetValue<string>() == "Idempotency-Key")!;
        Assert.Equal("header", header["in"]!.GetValue<string>());
        Assert.False(string.IsNullOrEmpty(header["description"]?.GetValue<string>()));
    }
}
