using CafeManagement.Application.Services;
using CafeManagement.Core.Enums;
using Xunit;

namespace CafeManagement.Tests;

public class RestrictionRuleValidatorTests
{
    [Theory]
    [InlineData("Example.COM", "example.com")]
    [InlineData("*.Example.com.", "*.example.com")]
    [InlineData("bücher.de", "xn--bcher-kva.de")]
    public void TryNormalize_WebsiteDomain_NormalizesDomain(string input, string expected)
    {
        var isValid = RestrictionRuleValidator.TryNormalize(
            RestrictionRuleType.WebsiteDomain,
            input,
            out var normalized,
            out var error);

        Assert.True(isValid, error);
        Assert.Equal(expected, normalized);
    }

    [Theory]
    [InlineData("https://example.com/path")]
    [InlineData("example.com:443")]
    [InlineData("127.0.0.1")]
    [InlineData("*.exa*mple.com")]
    public void TryNormalize_WebsiteDomain_RejectsNonDomainInput(string input)
    {
        var isValid = RestrictionRuleValidator.TryNormalize(
            RestrictionRuleType.WebsiteDomain,
            input,
            out _,
            out _);

        Assert.False(isValid);
    }

    [Fact]
    public void TryNormalize_Application_UppercasesValidSha256()
    {
        var hash = new string('a', 64);

        var isValid = RestrictionRuleValidator.TryNormalize(
            RestrictionRuleType.ApplicationSha256,
            hash,
            out var normalized,
            out var error);

        Assert.True(isValid, error);
        Assert.Equal(new string('A', 64), normalized);
    }

    [Theory]
    [InlineData("notepad.exe", "notepad.exe")]
    [InlineData("Notepad.EXE", "notepad.exe")]
    [InlineData("notepad", "notepad.exe")]
    [InlineData(@"C:\Windows\System32\calc.exe", "calc.exe")]
    [InlineData("\"RobloxPlayerBeta.exe\"", "robloxplayerbeta.exe")]
    public void TryNormalize_Application_NormalizesExeNames(string input, string expected)
    {
        var isValid = RestrictionRuleValidator.TryNormalize(
            RestrictionRuleType.ApplicationSha256,
            input,
            out var normalized,
            out var error);

        Assert.True(isValid, error);
        Assert.Equal(expected, normalized);
    }

    [Theory]
    [InlineData("explorer.exe")]
    [InlineData("svchost.exe")]
    [InlineData("cafemanagement.client.exe")]
    [InlineData("cafemanagement.server.exe")]
    public void TryNormalize_Application_RejectsCriticalSystemExes(string input)
    {
        var isValid = RestrictionRuleValidator.TryNormalize(
            RestrictionRuleType.ApplicationSha256,
            input,
            out _,
            out var error);

        Assert.False(isValid);
        Assert.Contains("tidak dapat diblokir", error);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("bad|name.exe")]
    [InlineData("invalid*file.exe")]
    public void TryNormalize_Application_RejectsInvalidInput(string input)
    {
        var isValid = RestrictionRuleValidator.TryNormalize(
            RestrictionRuleType.ApplicationSha256,
            input,
            out _,
            out _);

        Assert.False(isValid);
    }
}