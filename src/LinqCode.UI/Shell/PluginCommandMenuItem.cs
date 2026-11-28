using System.Windows.Input;

namespace LinqCode.UI.Shell;

/// <summary>插件命令在菜单中的一行；Display 已按当前语言解析。</summary>
public sealed record PluginCommandMenuItem(string Display, ICommand Command);
