using System.Text.Json;
using LinqCode.Abstractions.Connections;
using LinqCode.Abstractions.Execution;
using LinqCode.Abstractions.NuGet;
using LinqCode.Abstractions.Results;
using LinqCode.Cli.ArgParsing;
using LinqCode.Cli.Output;
using LinqCode.Core.Queries;
using LinqCode.Drivers.EFCore;
using LinqCode.Runtime.Compilation;
using LinqCode.Runtime.Connections;
using LinqCode.Runtime.Execution;
using LinqCode.Runtime.NuGet;

namespace LinqCode.Cli.Runner;

/// <summary>lprun 主流程：读脚本 → 应用覆盖项 → 编译 → 执行 → 输出。</summary>
public sealed partial class LprunApp : IDisposable
{
    private static readonly JsonSerializerOptions ConnectionJsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    private readonly IQueryCompiler _compiler;
    private readonly IQuerySessionFactory _sessionFactory;
    private readonly IPackageRestorer? _packageRestorer;
    private readonly string _connectionsPath;
    private readonly bool _ownsPackageRestorer;
    private readonly ISecretStore? _secrets;

    public LprunApp(
        IQueryCompiler compiler,
        IQuerySessionFactory sessionFactory,
        IPackageRestorer? packageRestorer = null,
        string? connectionsPath = null,
        bool ownsPackageRestorer = false,
        ISecretStore? secrets = null)
    {
        ArgumentNullException.ThrowIfNull(compiler);
        ArgumentNullException.ThrowIfNull(sessionFactory);
        _compiler = compiler;
        _sessionFactory = sessionFactory;
        _packageRestorer = packageRestorer;
        _connectionsPath = connectionsPath ?? DefaultConnectionsPath;
        _ownsPackageRestorer = ownsPackageRestorer;
        _secrets = secrets;
    }

    public static string DefaultConnectionsPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LinqCode", "connections.json");

    public static LprunApp CreateDefault()
    {
        var restorer = NuGetRestorer.FromConfig(new NuGetCache(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LinqCode", "nuget")));
        return new LprunApp(
            new RoslynQueryCompiler(),
            new QuerySessionFactory(
                connectionFactory: EfCoreDrivers.CreateConnectionFactory(),
                // JSON/CSV 是纯数据消费方：Dump(toGrid) 必须带结构化网格，不能只给一份 HTML 横表。
                formatOptions: FormatOptions.Default with { EmitGridPayload = true }),
            restorer,
            ownsPackageRestorer: true);
    }

    public void Dispose()
    {
        if (_ownsPackageRestorer)
        {
            (_packageRestorer as IDisposable)?.Dispose();
        }
    }

    private const long MaxConnectionsFileBytes = 8L * 1024 * 1024;
}
