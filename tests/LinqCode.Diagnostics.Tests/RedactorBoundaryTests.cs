using LinqCode.Diagnostics.Redaction;
using Xunit;

namespace LinqCode.Diagnostics.Tests;

/// <summary>
/// 日志脱敏的边界：各种秘密写法都要盖上，正常文本一个字符都不许动。
/// </summary>
/// <remarks>
/// 「盖住」用 DoesNotContain 明文来断言，而不是比对整段字符串 —— 换了掩码符号也不该让测试红。
/// 「不许误伤」用整段相等来断言：脱敏器最容易犯的错是把 <c>passwordless</c> 也想成密码字段。
/// </remarks>
public sealed class RedactorBoundaryTests
{
    [Theory]
    [InlineData("Server=db;Password=hunter2;", "hunter2")]
    [InlineData("password = \"hunter 2\"", "hunter 2")]
    [InlineData("pwd='p@ssw0rd'", "p@ssw0rd")]
    [InlineData("user id=sa;uid=sa", null)]
    [InlineData("api-key=abc123def", "abc123def")]
    [InlineData("token=ghp_9f8e7d6c5b4a", "ghp_9f8e7d6c5b4a")]
    [InlineData("Authorization: Bearer eyJhbGciOiJIUzI1NiJ9.payload.sig", "eyJhbGciOiJIUzI1NiJ9")]
    [InlineData("provider key sk-live-1234567890abcdef rejected", "1234567890abcdef")]
    public void AssignmentShapesAreMasked(string text, string? plaintext)
    {
        var redacted = Redactor.Redact(text);

        if (plaintext is not null)
        {
            Assert.DoesNotContain(plaintext, redacted, StringComparison.Ordinal);
        }

        Assert.Contains("***", redacted, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(@"at App.Run() in C:\Users\alice\secret.cs:line 12", "alice")]
    [InlineData(@"C:\Users\张三\项目\secret.cs", "张三")]
    public void UserProfilePathsAreNormalized(string text, string userName)
    {
        var redacted = Redactor.Redact(text);

        Assert.DoesNotContain(userName, redacted, StringComparison.Ordinal);
        Assert.Contains("%USERPROFILE%", redacted, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("passwordless=true")]
    [InlineData("the password field is empty")]
    [InlineData("token bucket refilled")]
    [InlineData("SELECT * FROM Users")]
    public void OrdinaryTextIsLeftUntouched(string text)
    {
        Assert.Equal(text, Redactor.Redact(text));
        Assert.False(Redactor.ContainsSecret(text));
    }

    [Fact]
    public void EmptyAssignmentIsNotTreatedAsASecret()
    {
        Assert.Equal("password=", Redactor.Redact("password="));
        Assert.False(Redactor.ContainsSecret("password="));
    }

    [Fact]
    public void RedactionIsIdempotent()
    {
        var once = Redactor.Redact("Password=hunter2; Api-Key=sk-live-1234567890");

        Assert.Equal(once, Redactor.Redact(once));
    }

    [Fact]
    public void NullAndEmptyAreEmptyStrings()
    {
        Assert.Equal(string.Empty, Redactor.Redact(null));
        Assert.Equal(string.Empty, Redactor.Redact(string.Empty));
        Assert.False(Redactor.ContainsSecret(null));
    }
}
