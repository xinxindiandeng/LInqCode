using LinqCode.Abstractions.Debugging;
using LinqCode.Debugger.Dap;

namespace LinqCode.Debugger;

public sealed class DapDebugSessionFactory : IDebugSessionFactory
{
    private readonly Func<DebugLaunchOptions, IDebugAdapterTransport>? _transportFactory;

    public DapDebugSessionFactory(Func<DebugLaunchOptions, IDebugAdapterTransport>? transportFactory = null) =>
        _transportFactory = transportFactory;

    public IDebugSession Create() => new DapDebugSession(_transportFactory);
}
