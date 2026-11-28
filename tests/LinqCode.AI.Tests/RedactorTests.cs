using LinqCode.Abstractions.Ai;
using LinqCode.AI.Safety;
using Xunit;

namespace LinqCode.AI.Tests;

public sealed class RedactorTests
{
    [Fact]
    public void AuthorizationHeaderIsRemoved()
    {
        var text = Redactor.Redact("Authorization: Bearer sk-secret-value-12345678");

        Assert.DoesNotContain("sk-secret", text, StringComparison.Ordinal);
        Assert.Contains("***", text, StringComparison.Ordinal);
    }

    [Fact]
    public void ApiKeyAndPasswordAssignmentsAreRemoved()
    {
        var text = Redactor.Redact("api_key=abc123 password='p@ssw0rd' access_token: tok_9");

        Assert.DoesNotContain("abc123", text, StringComparison.Ordinal);
        Assert.DoesNotContain("p@ssw0rd", text, StringComparison.Ordinal);
        Assert.DoesNotContain("tok_9", text, StringComparison.Ordinal);
    }

    [Fact]
    public void StandaloneTokenIsRemoved()
    {
        var text = Redactor.Redact("provider said sk-proj-1234567890abcdef failed");

        Assert.DoesNotContain("1234567890", text, StringComparison.Ordinal);
        Assert.Contains("***", text, StringComparison.Ordinal);
    }

    [Fact]
    public void LongMessagesAreTruncated()
    {
        var text = Redactor.Redact(new string('a', 3000));

        Assert.Equal(2001, text.Length);
        Assert.EndsWith("…", text, StringComparison.Ordinal);
    }

    [Fact]
    public void ScriptDescriptionContainsOnlyLength()
    {
        Assert.Equal("len=13", Redactor.DescribeScript("SELECT 1 -- x"));
    }

    [Fact]
    public void RedactedTextNeverContainsProposalContent()
    {
        var script = "var secret = \"SELECT * FROM Users\";";
        var description = Redactor.DescribeScript(script);

        Assert.DoesNotContain("Users", description, StringComparison.Ordinal);
    }
}