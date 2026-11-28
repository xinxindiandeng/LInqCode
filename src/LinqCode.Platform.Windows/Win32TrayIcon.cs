using System.Runtime.InteropServices;

namespace LinqCode.Platform.Windows;

/// <summary>
/// 最小可用的系统托盘图标：Shell_NotifyIcon + 一个隐藏的 Win32 消息窗口。
/// </summary>
/// <remarks>
/// 不用 WinForms 的 NotifyIcon：开启 UseWindowsForms 会和 app.manifest 里的
/// PerMonitorV2 DPI 配置冲突（WFO0003 直接报错），还会把 System.Windows.Forms
/// 的类型注入隐式 using，与 WPF 的 Clipboard/MessageBox/Application 产生二义性。
/// 左键单击触发 <see cref="RestoreRequested"/>；右键弹出构造时给定的菜单，
/// 选中项通过 <see cref="MenuItemSelected"/> 回传下标。事件在创建该对象的
/// 线程上触发（WPF 主线程），回调里可以直接操作窗口。
/// </remarks>
public sealed class Win32TrayIcon : IDisposable
{
    /// <summary>左键点击托盘：调用方用来恢复主窗口。</summary>
    public event Action? RestoreRequested;

    /// <summary>右键菜单选中项的下标（从 0 开始）。</summary>
    public event Action<int>? MenuItemSelected;

    // 自定义回调消息取 WM_APP 区间，避免与系统消息撞车。
    private const int WmAppTrayCallback = 0x0310 + 0x8000; // WM_APP + 0x310
    private const int WmCommand = 0x0111;
    private const int NifMessage = 0x01;
    private const int NifIcon = 0x02;
    private const int NifTip = 0x04;
    private const int NimAdd = 0x00;
    private const int NimModify = 0x01;
    private const int NimDelete = 0x02;
    private const uint TpmReturnCmd = 0x0100;
    private const uint TpmRightButton = 0x0002;
    private const int WmLButtonUp = 0x0202;
    private const int WmRButtonUp = 0x0205;

    private readonly string _tip;
    private readonly string[] _menuItems;
    private readonly IntPtr _hIcon;
    private readonly uint _taskbarCreatedMessage;
    private readonly WndProcDelegate _wndProc; // 字段保活：回调委托被 GC 后窗口会失灵
    private readonly uint _trayId = 1;
    private IntPtr _window;
    private bool _added;
    private bool _disposed;

    public Win32TrayIcon(string tip, string[] menuItems, IntPtr icon)
    {
        _tip = tip;
        _menuItems = menuItems;
        _hIcon = icon;
        _wndProc = WndProc;
        _taskbarCreatedMessage = RegisterWindowMessage("TaskbarCreated");
        _window = CreateHiddenWindow();
        _added = AddIcon();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_added && _window != IntPtr.Zero)
        {
            var data = CreateData(0);
            _ = Shell_NotifyIcon(NimDelete, ref data);
        }

        if (_window != IntPtr.Zero)
        {
            _ = DestroyWindow(_window);
            _window = IntPtr.Zero;
        }

        if (_hIcon != IntPtr.Zero)
        {
            _ = DestroyIcon(_hIcon);
        }
    }

    private IntPtr CreateHiddenWindow()
    {
        // 窗口类必须每实例一个唯一类名：固定类名重复 RegisterClass 会失败，第二个实例的
        // CreateWindowEx 复用第一个实例注册的类，其 WndProc 是**第一个实例**的委托——
        // 第二个托盘图标的点击/菜单事件会错误地路由到第一个实例的事件处理器。
        var className = $"LpTrayIconWindow-{Guid.NewGuid():N}";
        _ = RegisterClass(new WndClass
        {
            WndProc = _wndProc,
            Instance = GetModuleHandle(null),
            ClassName = className,
        });

        return CreateWindowEx(
            0,
            className,
            string.Empty,
            0, // 不显示：仅用来接收托盘回调与菜单命令
            0, 0, 0, 0,
            IntPtr.Zero,
            IntPtr.Zero,
            GetModuleHandle(null),
            IntPtr.Zero);
    }

    private NotifyIconData CreateData(int flags) => new()
    {
        CbSize = Marshal.SizeOf<NotifyIconData>(),
        HWnd = _window,
        UId = _trayId,
        UFlags = (uint)flags,
        UCallbackMessage = WmAppTrayCallback,
        HIcon = _hIcon,
        SzTip = _tip,
    };

    private bool AddIcon()
    {
        var data = CreateData(NifMessage | NifIcon | NifTip);
        return Shell_NotifyIcon(NimAdd, ref data);
    }

    private IntPtr WndProc(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam)
    {
        if (_disposed)
        {
            return DefWindowProc(hWnd, msg, wParam, lParam);
        }

        if ((uint)msg == _taskbarCreatedMessage)
        {
            // explorer 重启后托盘被清空：TaskbarCreated 广播来了就重建图标。
            _added = AddIcon();
            return IntPtr.Zero;
        }

        if (msg == WmAppTrayCallback)
        {
            var mouse = lParam.ToInt32() & 0xFFFF;
            switch (mouse)
            {
                case WmLButtonUp:
                    RestoreRequested?.Invoke();
                    break;
                case WmRButtonUp:
                    ShowContextMenu();
                    break;
            }

            return IntPtr.Zero;
        }

        if (msg == WmCommand)
        {
            MenuItemSelected?.Invoke(wParam.ToInt32());
            return IntPtr.Zero;
        }

        return DefWindowProc(hWnd, msg, wParam, lParam);
    }

    /// <summary>从可执行文件提取图标句柄（返回实际提取数量），托盘用它拿到 app.ico。</summary>
    public static int ExtractIcons(string? path, int index, out IntPtr[] largeIcons, out IntPtr[] smallIcons, int count)
    {
        largeIcons = new IntPtr[count];
        smallIcons = new IntPtr[count];
        return (int)ExtractIconExImpl(path, index, largeIcons, smallIcons, (uint)count);
    }

    /// <summary>光标处弹出右键菜单；TPM_RETURNCMD 让 TrackPopupMenu 直接返回选中项下标。</summary>
    private void ShowContextMenu()
    {
        if (_menuItems.Length == 0 || _window == IntPtr.Zero)
        {
            return;
        }

        _ = SetForegroundWindow(_window); // 托盘菜单的固定套路：先激活宿主窗口，点击菜单外区域才能收起

        var menu = CreatePopupMenu();
        try
        {
            for (var index = 0; index < _menuItems.Length; index++)
            {
                _ = AppendMenu(menu, 0, new UIntPtr((uint)(index + 1)), _menuItems[index]);
            }

            _ = GetCursorPos(out var point);
            var selected = TrackPopupMenu(
                menu, TpmReturnCmd | TpmRightButton, point.X, point.Y, 0, _window, IntPtr.Zero);
            if (selected > 0)
            {
                MenuItemSelected?.Invoke(selected - 1);
            }
        }
        finally
        {
            _ = DestroyMenu(menu);
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private sealed class WndClass
    {
        // 注意：Win32 的 WNDCLASS 没有 cbSize 字段（那是 WNDCLASSEX），
        // 多塞一个会把后续所有指针错位，RegisterClass 直接报 ERROR_INVALID_PARAMETER。
        public uint Style;
        public WndProcDelegate? WndProc;
        public int ClsExtra;
        public int WndExtra;
        public IntPtr Instance;
        public IntPtr Icon;
        public IntPtr Cursor;
        public IntPtr Background;
        public string? MenuName;
        public required string ClassName;
        public IntPtr SmallIcon;
        public IntPtr BigIcon;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NotifyIconData
    {
        public int CbSize;
        public IntPtr HWnd;
        public uint UId;
        public uint UFlags;
        public uint UCallbackMessage;
        public IntPtr HIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string SzTip;
        // 只用到 V2 之前的字段；cbSize 按本结构体大小传入即可（官方兼容机制）。
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Point
    {
        public int X;
        public int Y;
    }

    private delegate IntPtr WndProcDelegate(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern ushort RegisterClass(WndClass lpWndClass);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateWindowEx(
        uint exStyle, string className, string windowName, uint style,
        int x, int y, int width, int height,
        IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);

    [DllImport("user32.dll")]
    private static extern IntPtr DefWindowProc(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool DestroyWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint RegisterWindowMessage(string message);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern bool Shell_NotifyIcon(int message, ref NotifyIconData data);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "ExtractIconEx")]
    private static extern uint ExtractIconExImpl(string? lpszFile, int nIconIndex, IntPtr[] phiconLarge, IntPtr[] phiconSmall, uint nIcons);

    [DllImport("user32.dll")]
    private static extern IntPtr CreatePopupMenu();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool AppendMenu(IntPtr menu, uint flags, UIntPtr id, string? text);

    [DllImport("user32.dll")]
    private static extern bool DestroyMenu(IntPtr menu);

    [DllImport("user32.dll")]
    private static extern int TrackPopupMenu(IntPtr menu, uint flags, int x, int y, int reserved, IntPtr hWnd, IntPtr rect);

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out Point point);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string? name);

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr icon);
}
