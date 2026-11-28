namespace LinqCode.Abstractions.Modules;

/// <summary>
/// v1 冻结的贡献点标识。宿主按点取用，新增一类贡献只改这里和各宿主的分发，
/// 不需要再给 UI 加一条“从 IPluginManager 取”的旁路。
/// </summary>
public static class ContributionPoints
{
    /// <summary>命令贡献；值为 <c>LinqCode.Abstractions.Plugins.PluginCommandDescriptor</c>。</summary>
    public const string Command = "command";

    /// <summary>数据上下文驱动；值为 <c>PluginDriverRegistration</c> 或宿主自定义驱动描述。</summary>
    public const string Driver = "driver";

    /// <summary>结果渲染器；值为宿主侧的渲染器实例。</summary>
    public const string Renderer = "renderer";

    /// <summary>语言提供者；值为宿主侧的语言提供者实例。</summary>
    public const string Language = "language";
}
