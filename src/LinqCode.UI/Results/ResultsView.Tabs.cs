using System.Collections;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using LinqCode.Abstractions.Results;
using LinqCode.Core.Results;
using LinqCode.UI.Debugging;
using LinqCode.UI.Shell;
using LinqCode.UI.Themes;
using Microsoft.Web.WebView2.Core;
using System.Text.Json;

namespace LinqCode.UI.Results;

// 各页签内容的惰性创建：没点过的页签保持空宿主。
public partial class ResultsView
{
    /// <summary>只创建当前页签的控件；没点过的页签保持空宿主。</summary>
    private void EnsureTabContent(string tag)
    {
        switch (tag)
        {
            case "expression":
                if (_expressionView is null)
                {
                    _expressionView = new SyntaxTextView { Text = _expressionText };
                    ExpressionContent.Content = _expressionView;
                }

                break;
            case "sql":
                if (_sqlView is null)
                {
                    _sqlView = new SqlTextView { Text = _sqlText };
                    SqlContent.Content = _sqlView;
                }

                break;
            case "inspection":
                if (_inspectionPanel is null)
                {
                    _inspectionPanel = new InspectionPanel();
                    _inspectionPanel.SetBinding(
                        InspectionPanel.InspectionProperty,
                        new Binding(nameof(QueryTabViewModel.Inspection)));
                    _inspectionPanel.SetBinding(
                        InspectionPanel.NativeInspectionProperty,
                        new Binding(nameof(QueryTabViewModel.NativeInspection)));
                    Inspection.Content = _inspectionPanel;
                }

                break;
            case "syntax":
                if (_syntaxTable is null)
                {
                    _syntaxTable = new SyntaxTreeTableView();
                    _syntaxTable.SetBinding(
                        SyntaxTreeTableView.SnapshotProperty,
                        new Binding(nameof(QueryTabViewModel.SyntaxTree)));
                    _syntaxTable.SpanSelected += OnSyntaxSpanSelected;
                    SyntaxTable.Content = _syntaxTable;
                }

                break;
            case "debug":
                if (_debugPanel is null)
                {
                    _debugPanel = new DebugPanel();
                    _debugPanel.SetBinding(DebugPanel.DebuggerProperty, new Binding("DataContext.Debugger")
                    {
                        RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor, typeof(Window), 1),
                    });
                    DebugHost.Content = _debugPanel;
                }

                break;
            case "ai":
                if (_aiPanel is null)
                {
                    _aiPanel = new AiChatPanel { Services = AiServices };
                    _aiPanel.OpenAssistantRequested += OnOpenAssistantRequested;
                    AiHost.Content = _aiPanel;
                }
                else
                {
                    _aiPanel.Services = AiServices;
                }

                break;
        }
    }
}
