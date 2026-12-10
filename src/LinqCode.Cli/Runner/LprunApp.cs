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
using Microsoft.Extensions.Logging;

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

    /// <param name="loggerFactory">
    /// 日志工厂；<see langword="null"/> 时各部件静默（测试与嵌入式宿主）。
    /// 传进来的理由只有一个：还原器的「跳过完整性校验」告警必须落到 cli.log，
    /// 否则发布版里这条信息不会出现在任何地方。
    /// </param>
    public static LprunApp CreateDefault(ILoggerFactory? loggerFactory = null)
    {
        var restorer = NuGetRestorer.FromConfig(
            new NuGetCache(Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LinqCode", "nuget")),
            logger: loggerFactory?.CreateLogger<NuGetRestorer>());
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
