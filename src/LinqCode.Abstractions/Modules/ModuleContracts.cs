using Microsoft.Extensions.DependencyInjection;

namespace LinqCode.Abstractions.Modules;

public enum ModuleKind
{
    Builtin,
    Plugin,
    Process,
}

public enum ModuleUnloadPolicy
{
    Never,
    Manual,
    Idle,
}

public enum ModuleState
{
    Discovered,
    Validated,
    Registered,
    Activating,
    Active,
    Quiescing,
    Unloading,
    Unloaded,
    Faulted,
    Disabled,
}

public enum ActivationKind
{
    Startup,
    Command,
    Panel,
    Connection,
    Language,
    OnDemand,
}

public static class ModuleErrorCodes
{
    public const string InvalidDescriptor = "MOD001";
    public const string MissingDependency = "MOD002";
    public const string DependencyCycle = "MOD003";
    public const string Disabled = "MOD004";
    public const string Leased = "MOD005";
    public const string ActivationFailed = "MOD006";
    public const string ActiveDependents = "MOD007";
    public const string NotFound = "MOD008";
    public const string ContractMismatch = "MOD009";
    public const string LoaderMissing = "MOD010";
    public const string UnloadFailed = "MOD011";
}

public sealed class ModuleException : Exception
{
    public ModuleException(string code, string message)
        : base(message)
    {
        Code = code;
    }

    public ModuleException(string code, string message, Exception innerException)
        : base(message, innerException)
    {
        Code = code;
    }

    public string Code { get; }
}

/// <summary>清单里的激活事件；Key 与 plugin.json 中的 token 一致。</summary>
public sealed record ActivationEvent(ActivationKind Kind, string? Target = null)
{
    public string Key => Kind switch
    {
        ActivationKind.Startup => "onStartup",
        ActivationKind.OnDemand => "onDemand",
        ActivationKind.Command => WithTarget("onCommand"),
        ActivationKind.Panel => WithTarget("onPanel"),
        ActivationKind.Connection => WithTarget("onConnection"),
        ActivationKind.Language => WithTarget("onLanguage"),
        _ => throw new ArgumentOutOfRangeException(nameof(Kind)),
    };

    public static ActivationEvent Startup { get; } = new(ActivationKind.Startup);

    public static ActivationEvent OnDemand { get; } = new(ActivationKind.OnDemand);

    public static bool TryParse(string value, out ActivationEvent? result)
    {
        result = null;
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        if (string.Equals(value, "onStartup", StringComparison.OrdinalIgnoreCase))
        {
            result = Startup;
            return true;
        }

        if (string.Equals(value, "onDemand", StringComparison.OrdinalIgnoreCase))
        {
            result = OnDemand;
            return true;
        }

        var separator = value.IndexOf(':');
        if (separator <= 0 || separator == value.Length - 1)
        {
            return false;
        }

        var target = value[(separator + 1)..];
        var kind = value[..separator].ToLowerInvariant() switch
        {
            "oncommand" => ActivationKind.Command,
            "onpanel" => ActivationKind.Panel,
            "onconnection" => ActivationKind.Connection,
            "onlanguage" => ActivationKind.Language,
            _ => (ActivationKind?)null,
        };

        if (kind is null)
        {
            return false;
        }

        result = new ActivationEvent(kind.Value, target);
        return true;
    }

    private string WithTarget(string prefix) => Target is null
        ? throw new InvalidOperationException($"{prefix} 需要目标 ID")
        : $"{prefix}:{Target}";
}

public sealed record ModuleContribution(string Point, string Id, string? DisplayName = null);

public sealed record ModuleDependency(string Id, string? VersionRange = null, bool Optional = false);

public sealed record ModuleDescriptor(
    string Id,
    string Name,
    string Version,
    string ApiVersion,
    ModuleKind Kind,
    ModuleUnloadPolicy UnloadPolicy,
    IReadOnlyList<ActivationEvent> Activation,
    IReadOnlyList<ModuleContribution> Contributions,
    IReadOnlyList<ModuleDependency> Dependencies,
    IReadOnlyList<string>? Tags = null,
    string? SourcePath = null);

public sealed record RegisteredContribution(
    string ModuleId,
    ModuleContribution Contribution,
    object? Value = null);

public sealed class ModuleStateChangedEventArgs : EventArgs
{
    public ModuleStateChangedEventArgs(string moduleId, ModuleState oldState, ModuleState newState)
    {
        ModuleId = moduleId;
        OldState = oldState;
        NewState = newState;
    }

    public string ModuleId { get; }

    public ModuleState OldState { get; }

    public ModuleState NewState { get; }
}

public interface IModuleLogger
{
    void Info(string message);

    void Warn(string message, Exception? exception = null);

    void LogError(string message, Exception? exception = null);
}

public interface IContributionRegistry
{
    void Register(string moduleId, ModuleContribution contribution, object? value = null);

    /// <summary>
    /// 原子替换某模块的全部贡献。逐条 Register/Detach 会在两次调用之间露出空窗，
    /// 正在刷新菜单的消费者可能读到“一个都没有”。
    /// </summary>
    void Replace(string moduleId, IReadOnlyList<RegisteredContribution> contributions);

    IReadOnlyList<RegisteredContribution> ForPoint(string point);

    IReadOnlyList<RegisteredContribution> Snapshot();

    void Detach(string moduleId);
}

public interface IModuleContext
{
    ModuleDescriptor Descriptor { get; }

    IServiceProvider Services { get; }

    IContributionRegistry Contributions { get; }

    IModuleLogger Logger { get; }
}

public interface IModule
{
    ModuleDescriptor Descriptor { get; }

    void ConfigureServices(IServiceCollection services)
    {
    }

    ValueTask InitializeAsync(IModuleContext context, CancellationToken cancellationToken);

    ValueTask ShutdownAsync(CancellationToken cancellationToken);
}

public interface IModuleLoader
{
    ModuleKind Kind { get; }

    ValueTask<IModule> LoadAsync(ModuleDescriptor descriptor, CancellationToken cancellationToken);

    void Detach(string moduleId);
}

public interface IModuleHealth
{
    void RecordSuccess(string moduleId);

    bool RecordFailure(string moduleId, string errorCode);

    void Reset(string moduleId);
}

public interface IModuleLease : IAsyncDisposable
{
    string ModuleId { get; }

    string OwnerId { get; }
}

public interface IModuleRegistry
{
    IReadOnlyList<ModuleDescriptor> All { get; }

    ModuleDescriptor? Find(string moduleId);

    void Register(ModuleDescriptor descriptor);
}

public interface IModuleRuntime
{
    IReadOnlyList<ModuleDescriptor> Modules { get; }

    IReadOnlyList<RegisteredContribution> Contributions { get; }

    ModuleState GetState(string moduleId);

    bool TryGetActiveModule(string moduleId, out IModule? instance);
}

public interface IModuleManager : IModuleRuntime
{
    event EventHandler<ModuleStateChangedEventArgs>? StateChanged;

    ValueTask ActivateAsync(string moduleId, ActivationEvent activation, CancellationToken cancellationToken);

    ValueTask ActivateEventAsync(ActivationEvent activation, CancellationToken cancellationToken);

    ValueTask ActivateStartupAsync(CancellationToken cancellationToken);

    ValueTask<IModuleLease> AcquireAsync(string moduleId, string ownerId, CancellationToken cancellationToken);

    ValueTask DeactivateAsync(string moduleId, CancellationToken cancellationToken);

    ValueTask SetEnabledAsync(string moduleId, bool enabled, CancellationToken cancellationToken);
}

/// <summary>内置模块注册：ConfigureServices 在容器构建前执行，Create 在首次激活时执行。</summary>
public sealed record ModuleRegistration(
    ModuleDescriptor Descriptor,
    Func<IServiceProvider, IModule> Create,
    Action<IServiceCollection>? ConfigureServices = null);
