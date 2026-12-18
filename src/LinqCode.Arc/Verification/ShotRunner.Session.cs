using System.IO;
using Avalonia.Controls;
using Avalonia.Headless;
using LinqCode.Abstractions.Connections;
using LinqCode.Abstractions.Database;
using LinqCode.Arc.Services.Ai;
using LinqCode.Arc.Services.Connections;
using LinqCode.Arc.Services.Documents;
using LinqCode.Arc.Services.Explorer;
using LinqCode.Arc.Services.Instructions;
using LinqCode.Arc.Services.Results;
using LinqCode.Arc.Shell;

namespace LinqCode.Arc.Verification;

internal static partial class ShotRunner
{
    /// <summary>
    /// 一轮验收的共享状态与全部步骤。
    /// </summary>
    /// <remarks>
    /// 这些字段拆之前是 <see cref="Run"/> 的局部变量。改成字段只为了把那个 1038 行的方法切成
    /// 可读的步骤；步骤内部仍是原来的语句、断言与日志，先后顺序由 <see cref="Run"/> 保证。
    /// 全部在界面线程上串行调用，没有并发访问，因此不加锁。
    /// </remarks>
    private sealed partial class ShotSession
    {
        private readonly string _directory;
        private readonly Action<string> _note;

        /// <summary>窗口启动前组合根的回写要在本线程直接执行，靠它做闸门。</summary>
        private bool _uiReady;

        private ArcDocumentHost _documents = null!;
        private ArcExplorerService _explorer = null!;
        private ArcConnectionService _connections = null!;
        private ArcSchemaService _schema = null!;
        private ArcAiAssistantService _ai = null!;
        private ArcInstructionService _instructions = null!;
        private ShellViewModel _shell = null!;
        private ITableDataService _tableData = null!;
        private string _shotDatabasePath = string.Empty;
        private ArcConnection _shotConnection = null!;
        private string _shotConnectionString = string.Empty;
        private MainWindow _window = null!;

        private ArcDocument _first = null!;
        private ArcDocument _second = null!;
        private ArcDocument _gridOnly = null!;
        private ArcDocument _expression = null!;
        private ArcDocument _chart = null!;
        private ArcDocument _pie = null!;
        private ArcDocument _kinds = null!;
        private ArcDocument _radarFunnel = null!;
        private ArcDocument _dualAxis = null!;
        private ArcDocument _scroller = null!;
        private ArcDocument _nested = null!;
        private ArcDocument _controls = null!;

        public ShotSession(string directory, Action<string> note)
        {
            _directory = directory;
            _note = note;
        }

        /// <summary>窗口是否已经起来（<c>SetupWithoutStarting</c> 之后置 true）。</summary>
        public bool UiReady => _uiReady;
    }
}
