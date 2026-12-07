using CafeManagement.Application;
using CafeManagement.Infrastructure;
using CafeManagement.Infrastructure.Data;
using CafeManagement.Server.Extensions;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using System.Text;

var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    Args = args,
    ContentRootPath = AppContext.BaseDirectory,
    WebRootPath = Path.Combine(AppContext.BaseDirectory, "wwwroot")
});

builder.Services.AddApplication();
builder.Services.AddInfrastructure(builder.Configuration);

builder.Services.AddControllers();
builder.Services.AddCafeManagementServices();
builder.Services.AddHostedService<CafeManagement.Server.Services.SessionTimerService>();
builder.Services.AddHostedService<CafeManagement.Server.Services.DailyAllowanceResetService>();
builder.Services.AddHostedService<CafeManagement.Server.Services.ServerDiscoveryBroadcasterService>();
builder.Services.AddHostedService<CafeManagement.Server.Services.ServerWatchdogSupervisorService>();

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            ValidIssuer = builder.Configuration["JwtSettings:Issuer"],
            ValidAudience = builder.Configuration["JwtSettings:Audience"],
            IssuerSigningKey = new SymmetricSecurityKey(
                Encoding.UTF8.GetBytes(builder.Configuration["JwtSettings:Secret"] ?? "DefaultSecretKey12345678901234567890"))
        };
    });

builder.Services.AddCors(options =>
{
    options.AddPolicy("AllowAll", builder =>
    {
        builder.AllowAnyOrigin()
               .AllowAnyMethod()
               .AllowAnyHeader();
    });
});

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

// app.UseHttpsRedirection();

app.UseStaticFiles(); // Enable static file serving

app.UseCors("AllowAll");

app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();
app.MapHub<CafeManagement.Server.Hubs.CafeManagementHub>("/hub/cafemanagement");
app.MapHub<CafeManagement.Server.Hubs.CafeManagementHub>("/cafeManagementHub");

using (var scope = app.Services.CreateScope())
{
    var context = scope.ServiceProvider.GetRequiredService<CafeManagementDbContext>();
    context.Database.Migrate();
    EnsureDatabaseSchema(context);
}

app.Lifetime.ApplicationStarted.Register(() =>
{
    try
    {
        // Try to get the actual URL the app is listening on, fallback to 5000
        var url = app.Urls.FirstOrDefault() ?? "http://localhost:5000";
        url = url.Replace("*", "localhost").Replace("+", "localhost").Replace("[::]", "localhost").Replace("0.0.0.0", "localhost");
        var adminUrl = $"{url.TrimEnd('/')}/admin/";
        
        Console.WriteLine($"Opening Admin Dashboard in browser: {adminUrl}");
        
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
        {
            FileName = adminUrl,
            UseShellExecute = true
        });
    }
    catch (Exception ex)
    {
        Console.WriteLine($"Failed to automatically open browser: {ex.Message}");
    }
});

app.Run();

static void EnsureDatabaseSchema(CafeManagementDbContext context)
{
    try
    {
        var connection = context.Database.GetDbConnection();
        var wasClosed = connection.State != System.Data.ConnectionState.Open;
        if (wasClosed) connection.Open();
        try
        {
            using var command = connection.CreateCommand();
            command.CommandText = "PRAGMA table_info(Users);";
            var existingColumns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            using (var reader = command.ExecuteReader())
            {
                while (reader.Read())
                {
                    existingColumns.Add(reader["name"]?.ToString() ?? "");
                }
            }

            var missingColumns = new Dictionary<string, string>
            {
                { "Education", "TEXT NULL" },
                { "Gender", "TEXT NULL" },
                { "Profession", "TEXT NULL" },
                { "PlainPassword", "TEXT NULL" },
                { "PhoneNumber", "TEXT NULL" },
                { "LastDailyResetDate", "TEXT NULL" }
            };

            foreach (var col in missingColumns)
            {
                if (!existingColumns.Contains(col.Key))
                {
                    using var alterCmd = connection.CreateCommand();
                    alterCmd.CommandText = $"ALTER TABLE Users ADD COLUMN {col.Key} {col.Value};";
                    alterCmd.ExecuteNonQuery();
                    Console.WriteLine($"[DatabaseSchema] Added missing column {col.Key} to Users table.");
                }
            }

            // Check LockScreenConfigs for ShowTimeRemaining
            command.CommandText = "PRAGMA table_info(LockScreenConfigs);";
            var lockScreenCols = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            using (var reader = command.ExecuteReader())
            {
                while (reader.Read())
                {
                    lockScreenCols.Add(reader["name"]?.ToString() ?? "");
                }
            }
            if (!lockScreenCols.Contains("ShowTimeRemaining"))
            {
                using var alterCmd = connection.CreateCommand();
                alterCmd.CommandText = "ALTER TABLE LockScreenConfigs ADD COLUMN ShowTimeRemaining INTEGER NOT NULL DEFAULT 1;";
                alterCmd.ExecuteNonQuery();
                Console.WriteLine("[DatabaseSchema] Added missing column ShowTimeRemaining to LockScreenConfigs table.");
            }
        }
        finally
        {
            if (wasClosed) connection.Close();
        }
    }
    catch (Exception ex)
    {
        Console.WriteLine($"[DatabaseSchema] Warning: Schema verification encountered an error: {ex.Message}");
    }
}

