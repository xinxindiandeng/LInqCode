using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Input;
using LinqCode.Abstractions.Connections;
using LinqCode.Abstractions.Debugging;
using LinqCode.Abstractions.Execution;
using LinqCode.Abstractions.Inspection;
using LinqCode.Abstractions.NuGet;
using LinqCode.Abstractions.Plugins;
using LinqCode.Abstractions.Results;
using LinqCode.Abstractions.Schema;
using LinqCode.Abstractions.Semantic;
using LinqCode.Abstractions.Updates;
using LinqCode.Core.Layout;
using LinqCode.Core.Queries;
using LinqCode.Core.Results;
using LinqCode.Core.Settings;
using LinqCode.Core.Tools;
using LinqCode.Diagnostics.ErrorReporting;
using LinqCode.Localization;
using LinqCode.Platform.Abstractions;
using LinqCode.UI.Commands;
using LinqCode.UI.Debugging;
using LinqCode.UI.Dialogs;
using LinqCode.UI.Editor;
using LinqCode.UI.Mvvm;
using LinqCode.UI.Schema;
using LinqCode.UI.Themes;

namespace LinqCode.UI.Shell;

public partial class MainViewModel
{
    public string EditorStatusText =>
        $"{_localizer.Format("Editor.Status.LineColumn", _caretLine, _caretColumn)}   UTF-8   {SelectedTab?.Language ?? "C#"}";

    public bool WordWrap
    {
        get => _wordWrap;
        set
        {
            if (SetProperty(ref _wordWrap, value))
            {
                PersistAppearance();
            }
        }
    }

    /// <summary>结果转数据网格：对象按成员名铺成一行横表。</summary>
    public bool ResultsToGrid
    {
        get => _resultsToGrid;
        set
        {
            if (SetProperty(ref _resultsToGrid, value))
            {
                ResultDisplayOptions.ToGrid = value;
                PersistAppearance();
            }
        }
    }

    /// <summary>自动生成表头：Dump 没写标题时用调用表达式的文本当标题。</summary>
    public bool AutoGenerateHeadings
    {
        get => _autoGenerateHeadings;
        set
        {
            if (SetProperty(ref _autoGenerateHeadings, value))
            {
                ResultDisplayOptions.GenerateHeadings = value;
                PersistAppearance();
            }
        }
    }

    /// <summary>编辑器是否显示行号；设置弹窗里一改，所有标签页跟着变。</summary>
    public bool ShowLineNumbers
    {
        get => _showLineNumbers;
        set
        {
            if (SetProperty(ref _showLineNumbers, value))
            {
                PersistAppearance();
            }
        }
    }

    /// <summary>底部状态栏是否显示；隐藏时根布局第三行高度归零。</summary>
    public bool ShowStatusBar
    {
        get => _showStatusBar;
        set
        {
            if (SetProperty(ref _showStatusBar, value))
            {
                PersistAppearance();
            }
        }
    }

    /// <summary>光标所在行的淡色底。</summary>
    public bool HighlightCurrentLine
    {
        get => _highlightCurrentLine;
        set
        {
            if (SetProperty(ref _highlightCurrentLine, value))
            {
                PersistAppearance();
            }
        }
    }

    /// <summary>把空格与制表符显示成可见符号。</summary>
    public bool ShowWhitespace
    {
        get => _showWhitespace;
        set
        {
            if (SetProperty(ref _showWhitespace, value))
            {
                PersistAppearance();
            }
        }
    }

    /// <summary>在每级缩进处画竖线。</summary>
    public bool IndentGuides
    {
        get => _indentGuides;
        set
        {
            if (SetProperty(ref _indentGuides, value))
            {
                PersistAppearance();
            }
        }
    }

    /// <summary>输入开括号时自动补闭括号。</summary>
    public bool AutoCloseBrackets
    {
        get => _autoCloseBrackets;
        set
        {
            if (SetProperty(ref _autoCloseBrackets, value))
            {
                PersistAppearance();
            }
        }
    }

    /// <summary>制表符宽度（一级缩进的空格数）；设置弹窗里改，所有标签页跟着重排缩进。</summary>
    /// <remarks>
    /// 上下限留在视图模型里而不是只靠设置弹窗：settings.json 可以手改，
    /// 一个 0 或 500 的缩进宽度会让编辑器排版直接崩掉，这里兜住。
    /// </remarks>
    public int TabSize
    {
        get => _tabSize;
        set
        {
            if (SetProperty(ref _tabSize, Math.Clamp(value, 1, 8)))
            {
                PersistAppearance();
            }
        }
    }

    /// <summary>按 Tab 是否插入空格；关闭后插入真正的制表符，宽度由 <see cref="TabSize"/> 决定。</summary>
    public bool UseSpaces
    {
        get => _useSpaces;
        set
        {
            if (SetProperty(ref _useSpaces, value))
            {
                PersistAppearance();
            }
        }
    }

    /// <summary>热重载：代码改动停顿 0.9 秒后自动重跑已经运行过的查询。</summary>
    public bool HotReload
    {
        get => _hotReload;
        set
        {
            if (SetProperty(ref _hotReload, value))
            {
                PersistAppearance();
            }
        }
    }

    /// <summary>编辑器字号；随视图菜单增减，同一会话内所有标签页共享。</summary>
    public double EditorFontSize
    {
        get => _editorFontSize;
        set
        {
            if (SetProperty(ref _editorFontSize, Math.Clamp(value, 9, 30)))
            {
                PersistAppearance();
            }
        }
    }

}
