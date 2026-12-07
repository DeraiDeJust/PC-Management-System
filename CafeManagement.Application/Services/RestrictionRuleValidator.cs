using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using CafeManagement.Core.Enums;

namespace CafeManagement.Application.Services;

public static class RestrictionRuleValidator
{
    private static readonly HashSet<string> CriticalSystemExecutables = new(StringComparer.OrdinalIgnoreCase)
    {
        "explorer.exe",
        "svchost.exe",
        "csrss.exe",
        "services.exe",
        "lsass.exe",
        "smss.exe",
        "winlogon.exe",
        "taskhostw.exe",
        "cafemanagement.client.exe",
        "cafemanagement.server.exe"
    };

    public static bool TryNormalize(
        RestrictionRuleType type,
        string? value,
        out string normalizedValue,
        out string errorMessage)
    {
        normalizedValue = string.Empty;
        errorMessage = string.Empty;

        if (string.IsNullOrWhiteSpace(value))
        {
            errorMessage = "Rule value is required.";
            return false;
        }

        var candidate = value.Trim();
        switch (type)
        {
            case RestrictionRuleType.WebsiteDomain:
                return TryNormalizeWebsiteDomain(candidate, out normalizedValue, out errorMessage);
            case RestrictionRuleType.ApplicationSha256:
                return TryNormalizeApplication(candidate, out normalizedValue, out errorMessage);
            default:
                errorMessage = "Unsupported restriction rule type.";
                return false;
        }
    }

    private static bool TryNormalizeWebsiteDomain(
        string value,
        out string normalizedValue,
        out string errorMessage)
    {
        normalizedValue = string.Empty;
        errorMessage = "Enter a domain only, optionally prefixed with *. (for example, example.com).";

        var hasWildcard = value.StartsWith("*.", StringComparison.Ordinal);
        var host = hasWildcard ? value[2..] : value;
        host = host.TrimEnd('.');

        if (host.Length is 0 or > 253 || host.Contains('*') ||
            host.Contains('/') || host.Contains(':') || host.Contains('@') ||
            host.Any(char.IsWhiteSpace) || IPAddress.TryParse(host, out _))
        {
            return false;
        }

        try
        {
            host = new IdnMapping().GetAscii(host).ToLowerInvariant();
        }
        catch (ArgumentException)
        {
            return false;
        }

        if (Uri.CheckHostName(host) != UriHostNameType.Dns)
            return false;

        normalizedValue = hasWildcard ? $"*.{host}" : host;
        errorMessage = string.Empty;
        return true;
    }

    private static bool TryNormalizeApplication(
        string value,
        out string normalizedValue,
        out string errorMessage)
    {
        normalizedValue = string.Empty;
        errorMessage = string.Empty;

        var clean = value.Trim().Trim('"', '\'');

        // 1. Check if it is a 64-character SHA-256 hex string
        if (clean.Length == 64 && clean.All(Uri.IsHexDigit))
        {
            normalizedValue = clean.ToUpperInvariant();
            return true;
        }

        // 2. Otherwise treat as an executable name (.exe)
        var fileName = Path.GetFileName(clean).Trim();
        if (string.IsNullOrWhiteSpace(fileName))
        {
            errorMessage = "Masukkan nama file executable (contoh: notepad.exe) atau 64 karakter hash SHA-256.";
            return false;
        }

        var invalidChars = Path.GetInvalidFileNameChars();
        if (fileName.IndexOfAny(invalidChars) >= 0)
        {
            errorMessage = "Nama file executable mengandung karakter yang tidak valid.";
            return false;
        }

        if (!fileName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            fileName += ".exe";
        }

        fileName = fileName.ToLowerInvariant();

        if (CriticalSystemExecutables.Contains(fileName))
        {
            errorMessage = $"Aplikasi sistem '{fileName}' tidak dapat diblokir demi keamanan sistem.";
            return false;
        }

        if (fileName.Length > 253)
        {
            errorMessage = "Nama file executable terlalu panjang (maksimum 253 karakter).";
            return false;
        }

        normalizedValue = fileName;
        return true;
    }
}