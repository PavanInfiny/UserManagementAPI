using System.Collections.Concurrent;
using System.Net.Mail;
using Microsoft.AspNetCore.Diagnostics; 


var builder = WebApplication.CreateBuilder(args);


builder.Services.AddOpenApi();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddLogging(configure => configure.AddConsole());


var app = builder.Build();


app.UseExceptionHandler(exceptionHandlerApp =>
{
    exceptionHandlerApp.Run(async context =>
    {
        context.Response.StatusCode = StatusCodes.Status500InternalServerError;
        context.Response.ContentType = "application/json";

        var exceptionHandlerPathFeature =
            context.Features.Get<IExceptionHandlerPathFeature>();

        if (exceptionHandlerPathFeature?.Error is Exception ex)
        {
            var logger = context.RequestServices.GetRequiredService<ILogger<Program>>();
            logger.LogError(ex, "An unhandled exception occurred: {ErrorMessage}", ex.Message);

            await context.Response.WriteAsJsonAsync(new
            {
                error = "An unexpected error occurred.",
                message = app.Environment.IsDevelopment() ? ex.Message : "Please try again later."
            });
        }
    });
});

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseHttpsRedirection();

app.UseMiddleware<AuthenticationMiddleware>();

app.UseMiddleware<LoggingMiddleware>();


var users = new ConcurrentDictionary<Guid, User>();

var seed = new User(Guid.NewGuid(), "Jane", "Doe", "jane.doe@example.com");
users[seed.Id] = seed;

static bool IsValidEmail(string email)
{
    if (string.IsNullOrWhiteSpace(email)) return false;
    try
    {
        var addr = new MailAddress(email);
        return addr.Address == email;
    }
    catch
    {
        return false;
    }
}

app.MapGet("/users", (int page = 1, int pageSize = 10) =>
{
    if (page < 1) page = 1;
    if (pageSize < 1 || pageSize > 100) pageSize = 10;

    var pagedUsers = users.Values
                          .OrderBy(u => u.FirstName)
                          .Skip((page - 1) * pageSize)
                          .Take(pageSize)
                          .ToList();

    return Results.Ok(pagedUsers);
})
.WithName("GetUsers");

app.MapGet("/users/{id:guid}", (Guid id) =>
{
    return users.TryGetValue(id, out var user)
        ? Results.Ok(user)
        : Results.NotFound();
})
.WithName("GetUserById");

app.MapPost("/users", (CreateUserDto dto) =>
{
    if (string.IsNullOrWhiteSpace(dto.FirstName) || string.IsNullOrWhiteSpace(dto.Email))
        return Results.BadRequest("FirstName and Email are required.");

    if (!IsValidEmail(dto.Email))
        return Results.BadRequest("Invalid email format.");

    if (users.Values.Any(u => u.Email.Equals(dto.Email.Trim(), StringComparison.OrdinalIgnoreCase)))
        return Results.Conflict("A user with this email already exists.");

    var user = new User(Guid.NewGuid(), dto.FirstName.Trim(), dto.LastName?.Trim(), dto.Email.Trim());
    users[user.Id] = user;
    return Results.Created($"/users/{user.Id}", user);
})
.WithName("CreateUser");

app.MapPut("/users/{id:guid}", (Guid id, UpdateUserDto dto) =>
{
    if (!users.TryGetValue(id, out var existing))
        return Results.NotFound();

    if (!string.IsNullOrWhiteSpace(dto.Email) && !IsValidEmail(dto.Email))
        return Results.BadRequest("Invalid email format.");

    if (!string.IsNullOrWhiteSpace(dto.Email) &&
        !dto.Email.Equals(existing.Email, StringComparison.OrdinalIgnoreCase) &&
        users.Values.Any(u => u.Id != id && u.Email.Equals(dto.Email.Trim(), StringComparison.OrdinalIgnoreCase)))
    {
        return Results.Conflict("Another user with this email already exists.");
    }

    var updated = existing with
    {
        FirstName = string.IsNullOrWhiteSpace(dto.FirstName) ? existing.FirstName : dto.FirstName.Trim(),
        LastName = dto.LastName is null ? existing.LastName : dto.LastName.Trim(),
        Email = string.IsNullOrWhiteSpace(dto.Email) ? existing.Email : dto.Email.Trim()
    };

    users[id] = updated;
    return Results.Ok(updated);
})
.WithName("UpdateUser");

app.MapDelete("/users/{id:guid}", (Guid id) =>
{
    return users.TryRemove(id, out _)
        ? Results.NoContent()
        : Results.NotFound();
})
.WithName("DeleteUser");

app.Run();

record User(Guid Id, string FirstName, string? LastName, string Email);
record CreateUserDto(string FirstName, string? LastName, string Email);
record UpdateUserDto(string? FirstName, string? LastName, string? Email);


public class LoggingMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ILogger<LoggingMiddleware> _logger;

    public LoggingMiddleware(RequestDelegate next, ILogger<LoggingMiddleware> logger)
    {
        _next = next;
        _logger = logger;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        _logger.LogInformation(
            "Request: {Method} {Path} from {RemoteIpAddress}",
            context.Request.Method,
            context.Request.Path,
            context.Connection.RemoteIpAddress);

        var originalBodyStream = context.Response.Body;
        using var responseBody = new MemoryStream();
        context.Response.Body = responseBody;

        await _next(context);
        context.Response.Body.Seek(0, SeekOrigin.Begin);
        string responseBodyText = await new StreamReader(context.Response.Body).ReadToEndAsync();
        context.Response.Body.Seek(0, SeekOrigin.Begin);

        _logger.LogInformation(
            "Response: {StatusCode} {ContentType} Body: {ResponseBody}",
            context.Response.StatusCode,
            context.Response.ContentType,
            responseBodyText.Length > 500 ? "[Body too large to log]" : responseBodyText); 

        await responseBody.CopyToAsync(originalBodyStream); 
    }
}

public class AuthenticationMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ILogger<AuthenticationMiddleware> _logger;
    private const string ExpectedToken = "my-secret-token-123"; 

    public AuthenticationMiddleware(RequestDelegate next, ILogger<AuthenticationMiddleware> logger)
    {
        _next = next;
        _logger = logger;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        if (context.Request.Path.StartsWithSegments("/openapi") ||
            context.Request.Path.StartsWithSegments("/swagger"))
        {
            await _next(context);
            return;
        }

        if (!context.Request.Headers.TryGetValue("Authorization", out var authHeader))
        {
            _logger.LogWarning("Authentication failed: No Authorization header.");
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            await context.Response.WriteAsJsonAsync(new { error = "Unauthorized", message = "Authorization header missing." });
            return;
        }

        var token = authHeader.ToString().Replace("Bearer ", "", StringComparison.OrdinalIgnoreCase).Trim();

        if (token != ExpectedToken)
        {
            _logger.LogWarning("Authentication failed: Invalid token provided.");
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            await context.Response.WriteAsJsonAsync(new { error = "Unauthorized", message = "Invalid token." });
            return;
        }

        _logger.LogInformation("Authentication successful for request.");
        await _next(context);
    }
}

