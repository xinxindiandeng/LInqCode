using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Data;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using LinqCode.Abstractions.Connections;
using LinqCode.Abstractions.Database;
using LinqCode.Localization;

namespace LinqCode.UI.Dialogs;

public partial class DatabaseManagerDialog : Window
{
    // 表项模型：表名 + 类型 + 是否已加载，支持属性通知。
    /// <summary>左侧表项：表名 + 「N 列 · N 行」摘要；行数查完前先占位。</summary>
    private sealed class TableEntry : INotifyPropertyChanged
    {
        private readonly ILocalizer _localizer;
        private string _detail;

        public TableEntry(TableSchemaInfo schema, ILocalizer localizer)
        {
            Schema = schema;
            _localizer = localizer;
            _detail = localizer.Format("Schema.TableSummary", schema.Columns.Count, "…");
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        public TableSchemaInfo Schema { get; }

        public string Name => Schema.Name;

        public bool IsEditable => Schema.IsEditable;

        public string Detail
        {
            get => _detail;
            private set
            {
                _detail = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Detail)));
            }
        }

        /// <summary>回填行数；只影响摘要，不动表结构。</summary>
        public void SetRowCount(int total) =>
            Detail = _localizer.Format("Schema.TableSummary", Schema.Columns.Count, total);
    }
}
