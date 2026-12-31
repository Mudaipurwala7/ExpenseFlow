using System.Text.Json.Serialization;
using ExpenseFlow.Api.ExceptionHandling;
using ExpenseFlow.Api.Extensions;
using ExpenseFlow.Application;
using ExpenseFlow.Infrastructure;
using Scalar.AspNetCore;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddApplication();
builder.Services.AddInfrastructure(builder.Configuration);

// Enums travel as names ("Submitted"), never as numbers. Controllers serialize with the MVC
// options; the OpenAPI generator reads the minimal-API options, so both get the converter.
var enumConverter = new JsonStringEnumConverter(namingPolicy: null, allowIntegerValues: false);
builder.Services.AddControllers()
    .AddJsonOptions(o => o.JsonSerializerOptions.Converters.Add(enumConverter))
    .ConfigureApiBehaviorOptions(o => o.InvalidModelStateResponseFactory = InvalidModelStateResponse.Create);
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(enumConverter));

builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<GlobalExceptionHandler>();

builder.Services.AddOpenApi(options =>
    options.AddDocumentTransformer((document, _, _) =>
    {
        document.Info.Title = "ExpenseFlow API";
        document.Info.Version = "v1";
        document.Info.Description = "Expense claims and approval workflow.";
        return Task.CompletedTask;
    }));

var app = builder.Build();

app.UseExceptionHandler();
app.UseStatusCodePages();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();                 // /openapi/v1.json
    app.MapScalarApiReference();      // /scalar

    await app.Services.MigrateAndSeedDevelopmentDataAsync();
}

app.MapHealthChecks("/health");
app.MapControllers();

app.Run();

/// <summary>Entry point; public so integration tests can use WebApplicationFactory.</summary>
public partial class Program;
