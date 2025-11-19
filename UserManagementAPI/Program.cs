using System.Collections.Concurrent;
using System.Net.Mail; // Needed for MailAddress for email validation

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.
builder.Services.AddOpenApi();
builder.Services.AddEndpointsApiExplorer();

var app = builder.Build();

// --- Global Exception Handling (Added with Copilot's help!) ---
// This middleware catches any unhandled exceptions in the pipeline
// and returns a 500 Internal Server Error, preventing API crashes.
app.UseExceptionHandler(exceptionHandlerApp =>
{
    exceptionHandlerApp.Run(async context =>
    {
        context.Response.StatusCode = StatusCodes.Status500InternalServerError;
        context.Response.ContentType = "application/json";

        var exceptionHandlerPathFeature =
            context.Features.Get<Microsoft.AspNetCore.Diagnostics.IExceptionHandlerPathFeature>();

        if (exceptionHandlerPathFeature?.Error is Exception ex)
        {
            // In a real application, you'd log this exception using ILogger
            // For now, we'll return a more detailed message in development
            // and a generic one in production.
            await context.Response.WriteAsJsonAsync(new
            {
                error = "An unexpected error occurred.",
                message = app.Environment.IsDevelopment() ? ex.Message : "Please try again later."
            });
        }
    });
});

// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseHttpsRedirection();

// In-memory thread-safe store for User records
var users = new ConcurrentDictionary<Guid, User>();

// Seed example user
var seed = new User(Guid.NewGuid(), "Jane", "Doe", "jane.doe@example.com");
users[seed.Id] = seed;

// --- Helper for Email Validation (Suggested by Copilot!) ---
// This method checks if a string is a valid email format.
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

// CRUD endpoints

// List all users with pagination (Optimized with Copilot's help!)
app.MapGet("/users", (int page = 1, int pageSize = 10) =>
{
    // Ensure page and pageSize are within reasonable bounds
    if (page < 1) page = 1;
    if (pageSize < 1 || pageSize > 100) pageSize = 10; // Limit max page size to prevent abuse

    var pagedUsers = users.Values
                          .OrderBy(u => u.FirstName) // Order for consistent pagination results
                          .Skip((page - 1) * pageSize)
                          .Take(pageSize)
                          .ToList();

    return Results.Ok(pagedUsers);
})
.WithName("GetUsers");

// Get single user by id
app.MapGet("/users/{id:guid}", (Guid id) =>
{
    return users.TryGetValue(id, out var user)
        ? Results.Ok(user)
        : Results.NotFound();
})
.WithName("GetUserById");

// Create a new user (Enhanced with Copilot's validation suggestions!)
app.MapPost("/users", (CreateUserDto dto) =>
{
    // Basic validation for required fields
    if (string.IsNullOrWhiteSpace(dto.FirstName) || string.IsNullOrWhiteSpace(dto.Email))
        return Results.BadRequest("FirstName and Email are required.");

    // Email format validation
    if (!IsValidEmail(dto.Email))
        return Results.BadRequest("Invalid email format.");

    // Duplicate email check
    if (users.Values.Any(u => u.Email.Equals(dto.Email.Trim(), StringComparison.OrdinalIgnoreCase)))
        return Results.Conflict("A user with this email already exists.");

    var user = new User(Guid.NewGuid(), dto.FirstName.Trim(), dto.LastName?.Trim(), dto.Email.Trim());
    users[user.Id] = user;
    return Results.Created($"/users/{user.Id}", user);
})
.WithName("CreateUser");

// Update an existing user (Enhanced with Copilot's validation suggestions!)
app.MapPut("/users/{id:guid}", (Guid id, UpdateUserDto dto) =>
{
    if (!users.TryGetValue(id, out var existing))
        return Results.NotFound();

    // If email is provided in DTO, validate its format
    if (!string.IsNullOrWhiteSpace(dto.Email) && !IsValidEmail(dto.Email))
        return Results.BadRequest("Invalid email format.");

    // If email is provided and different from existing, check for duplicates with other users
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

// Delete a user
app.MapDelete("/users/{id:guid}", (Guid id) =>
{
    return users.TryRemove(id, out _)
        ? Results.NoContent()
        : Results.NotFound();
})
.WithName("DeleteUser");

app.Run();

// --- Record Definitions ---
record User(Guid Id, string FirstName, string? LastName, string Email);
record CreateUserDto(string FirstName, string? LastName, string Email);
record UpdateUserDto(string? FirstName, string? LastName, string? Email);