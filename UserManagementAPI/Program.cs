// This is the entry point of the User Management API application.
// The application is built using ASP.NET Core and provides CRUD operations for user management.
// Middleware for logging and error handling is configured in this file.
using Microsoft.AspNetCore.Builder;
using UserManagementAPI.Middleware;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.
builder.Services.AddControllers();

// Learn more about configuring Swagger/OpenAPI at https://aka.ms/aspnetcore/swashbuckle
builder.Services.AddEndpointsApiExplorer();

var app = builder.Build();
// Add the following using directive at the top of the file to ensure the Swagger UI extension method is available.  
// Configure the HTTP request pipeline.

app.UseHttpsRedirection();

// Add the simple logging middleware to the pipeline
app.UseSimpleLoggingMiddleware();

app.UseAuthorization();

app.MapControllers();

app.Run();