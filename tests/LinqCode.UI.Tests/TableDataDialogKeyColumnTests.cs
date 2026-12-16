using LinqCode.UI.Dialogs;
using Xunit;

namespace LinqCode.UI.Tests;

/// <summary>表数据编辑的隐藏行标识列不能和表里的真实列重名。</summary>
public sealed class TableDataDialogKeyColumnTests
{
    [Theory]
    [InlineData(new[] { "id", "name" }, "__key")]
    [InlineData(new[] { "id", "__key" }, "__key1")]
    [InlineData(new[] { "__key", "__key1" }, "__key2")]
    [InlineData(new[] { "__KEY" }, "__key1")]
    public void HiddenKeyColumnNeverCollidesWithRealColumns(string[] columns, string expected)
    {
        Assert.Equal(expected, TableDataDialog.ResolveKeyColumn(columns));
    }
}
