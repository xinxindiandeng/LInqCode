namespace LinqCode.Extensibility;

/// <summary>语言插件：只提供词法与编译参数，编译由宿主执行。</summary>
public interface ILanguageProvider
{
    string Id { get; }

    string DisplayNameKey { get; }

    IReadOnlyList<string> FileExtensions { get; }

    ILexer CreateLexer();

    LanguageCompileOptions GetCompileOptions();
}

public interface ILexer
{
    IReadOnlyList<LexToken> Tokenize(string text);
}

public readonly record struct LexToken(int Start, int Length, string Classification);

public sealed record LanguageCompileOptions(
    string RoslynLanguage,
    IReadOnlyList<string> DefaultNamespaces);
