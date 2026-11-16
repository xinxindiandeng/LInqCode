using Lp.Abstractions.Debugging;
using Lp.Debugger.Dap;

namespace Lp.Debugger;

public sealed class DapDebugSessionFactory : IDebugSessionFactory
{
    private readonly Func<DebugLaunchOptions, IDebugAdapterTransport>? _transportFactory;

    public DapDebugSessionFactory(Func<DebugLaunchOptions, IDebugAdapterTransport>? transportFactory = null) =>
        _transportFactory = transportFactory;

    public IDebugSession Create() => new DapDebugSession(_transportFactory);
}
