using System;
using Microsoft.Extensions.Configuration;

namespace CafeManagement.Client.Services;

public interface IAdminAccessService
{
    string GetConfiguredPin();
    bool ValidatePin(string? pin);
    bool ValidatePassword(string? password);
}

public class AdminAccessService : IAdminAccessService
{
    // BCrypt hash of '#admin123' (work factor 11)
    public const string DefaultAdminPasswordHash = "$2a$11$g4RDAU.RZag1ruCcWkh2C.SdwfBGbUv95w8Grur9bnOsq8R032CM.";

    private readonly IConfiguration _configuration;

    public AdminAccessService(IConfiguration configuration)
    {
        _configuration = configuration ?? throw new ArgumentNullException(nameof(configuration));
    }

    public string GetConfiguredPin()
    {
        var configuredHash = _configuration["AdminSettings:PasswordHash"];
        if (!string.IsNullOrWhiteSpace(configuredHash))
        {
            return "••••••••";
        }

        var configuredPin = _configuration["AdminSettings:Pin"];
        return string.IsNullOrWhiteSpace(configuredPin)
            ? "••••••••"
            : configuredPin.Trim();
    }

    public bool ValidatePin(string? pin)
    {
        return ValidatePassword(pin);
    }

    public bool ValidatePassword(string? password)
    {
        if (string.IsNullOrWhiteSpace(password))
        {
            return false;
        }

        var trimmed = password.Trim();

        // 1. Validate against BCrypt hash configured in appsettings.json
        var configuredHash = _configuration["AdminSettings:PasswordHash"];
        if (!string.IsNullOrWhiteSpace(configuredHash))
        {
            try
            {
                if (configuredHash.StartsWith("$2a$") || configuredHash.StartsWith("$2b$") || configuredHash.StartsWith("$2y$") || configuredHash.StartsWith("$2x$"))
                {
                    if (BCrypt.Net.BCrypt.Verify(trimmed, configuredHash.Trim()))
                    {
                        return true;
                    }
                }
            }
            catch
            {
                // Fallback check below
            }
        }

        // 2. Validate against default BCrypt hash for '#admin123'
        try
        {
            if (BCrypt.Net.BCrypt.Verify(trimmed, DefaultAdminPasswordHash))
            {
                return true;
            }
        }
        catch
        {
            // Fallback check below
        }

        // 3. Backward compatibility fallback for legacy plain PIN if still configured
        var configuredPin = _configuration["AdminSettings:Pin"];
        if (!string.IsNullOrWhiteSpace(configuredPin) && string.Equals(trimmed, configuredPin.Trim(), StringComparison.Ordinal))
        {
            return true;
        }

        return false;
    }
}
