using System.Text.Json.Serialization;
using ExpenseFlow.Api.ExceptionHandling;
using ExpenseFlow.Api.Extensions;
using ExpenseFlow.Api.OpenApi;
using ExpenseFlow.Api.Security;
using ExpenseFlow.Application;
using ExpenseFlow.Application.Abstractions;
using ExpenseFlow.Infrastructure;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Scalar.AspNetCore;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddApplication();
builder.Services.AddInfrastructure(builder.Configuration);

builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICurrentUser, CurrentUser>();
builder.Services.ConfigureOptions<JwtBearerSetup>();
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();
builder.Services.AddAuthorization(Policies.Configure);

// Enums travel as names ("Submitted"), never as numbers. Controllers serialize with the MVC
// options; the OpenAPI generator reads the minimal-API options, so both get the converter.
var enumConverter = new JsonStringEnumConverter(namingPolicy: null, allowIntegerValues: false);
builder.Services.AddControllers()
    .AddJsonOptions(o => o.JsonSerializerOptions.Converters.Add(enumConverter))
    .ConfigureApiBehaviorOptions(o => o.InvalidModelStateResponseFactory = InvalidModelStateResponse.Create);
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(enumConverter));

builder.Services.AddSingleton<ApiJson>();

builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<GlobalExceptionHandler>();

builder.Services.AddOpenApi(options =>
{
    options.AddDocumentTransformer<BearerSecurityTransformer>();
    options.AddDocumentTransformer((document, _, _) =>
    {
        document.Info.Title = "ExpenseFlow API";
        document.Info.Version = "v1";
        document.Info.Description = "Expense claims and approval workflow.";
        return Task.CompletedTask;
    });
});

var app = builder.Build();

app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseAuthentication();
app.UseAuthorization();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi().AllowAnonymous();       // /openapi/v1.json
    app.MapScalarApiReference(options => options    // /scalar
        .AddPreferredSecuritySchemes(JwtBearerDefaults.AuthenticationScheme)).AllowAnonymous();

    await app.Services.MigrateAndSeedDevelopmentDataAsync();
}

app.MapHealthChecks("/health").AllowAnonymous();
app.MapControllers();

app.Run();

/// <summary>Entry point; public so integration tests can use WebApplicationFactory.</summary>
public partial class Program;
