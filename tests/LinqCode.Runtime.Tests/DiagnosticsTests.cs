using LinqCode.Diagnostics.Redaction;
using Xunit;

namespace LinqCode.Runtime.Tests;

public sealed class DiagnosticsTests
{
    [Theory]
    [InlineData("Server=db;Password=hunter2;Database=app", "Password=***")]
    [InlineData("pwd=hunter2;Data Source=file.db", "pwd=***")]
    [InlineData("User Id=sa;Initial Catalog=app", "User Id=***")]
    [InlineData("api_key=abc123;", "api_key=***")]
    [InlineData("token=topsecret", "token=***")]
    public void ConnectionSecretsAreRedacted(string input, string expected)
    {
        var result = Redactor.Redact(input);

        Assert.Contains(expected, result, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("hunter2", result, StringComparison.Ordinal);
        Assert.DoesNotContain("abc123", result, StringComparison.Ordinal);
        Assert.DoesNotContain("topsecret", result, StringComparison.Ordinal);
    }

    [Fact]
    public void ApiKeysBearerTokensAndUserPathsAreRedacted()
    {
        var result = Redactor.Redact(
            @"调用 sk-abcdef123456 与 Authorization: Bearer abc.def.ghi12345，路径 C:\Users\alice\query.linq");

        Assert.DoesNotContain("abcdef123456", result, StringComparison.Ordinal);
        Assert.DoesNotContain("abc.def.ghi12345", result, StringComparison.Ordinal);
        Assert.DoesNotContain(@"C:\Users\alice", result, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("sk-***", result, StringComparison.Ordinal);
        Assert.Contains("Bearer ***", result, StringComparison.Ordinal);
        Assert.Contains("%USERPROFILE%", result, StringComparison.Ordinal);
    }

    [Fact]
    public void ContainsSecretDetectsSensitiveText()
    {
        Assert.True(Redactor.ContainsSecret("Password=hidden"));
        Assert.True(Redactor.ContainsSecret("sk-1234567890"));
        Assert.False(Redactor.ContainsSecret("select * from People"));
        Assert.False(Redactor.ContainsSecret(null));
    }

    [Fact]
    public void CleanTextIsUnchanged()
    {
        const string text = "SELECT Id, Name FROM People WHERE Age > 40";

        Assert.Equal(text, Redactor.Redact(text));
    }
}
