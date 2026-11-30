namespace LinqCode.Arc.Services.Output;

// 三栏联动入口：点任一栏 → SyncFrom 把「方法序号 + IL 偏移」同步到另外两栏。
// _syncing 是防回环闸门：一次点击会改三个选中项，不加闸会互相触发。
public sealed partial class InspectionModel
{
    /// <summary>点 IL 行：C# 与原生栏跟到同一位置。</summary>
    public void SelectIl(int index)
    {
        // 列表被整体替换时，控件会把 SelectedIndex 回写成 -1（重置）。那不是用户操作，
        // 若照收会把刚设好的选中项清掉。所以负数直接忽略。
        if (_syncing || index < 0 || index >= IlLines.Count)
        {
            return;
        }

        if (SetProperty(ref _selectedIlIndex, index, nameof(SelectedIlIndex)))
        {
            SyncFrom(Pane.Il);
        }
    }

    /// <summary>点 C# 行：IL 与原生栏跟到同一位置。</summary>
    public void SelectCSharp(int index)
    {
        if (_syncing || index < 0 || index >= CSharpLines.Count)
        {
            return;
        }

        if (SetProperty(ref _selectedCSharpIndex, index, nameof(SelectedCSharpIndex)))
        {
            SyncFrom(Pane.CSharp);
        }
    }

    /// <summary>点原生指令：回到它标注的 IL 偏移。</summary>
    public void SelectNative(int index)
    {
        if (_syncing || index < 0 || index >= NativeLines.Count)
        {
            return;
        }

        if (SetProperty(ref _selectedNativeIndex, index, nameof(SelectedNativeIndex)))
        {
            SyncFrom(Pane.Native);
        }
    }

    private enum Pane
    {
        CSharp,
        Il,
        Native,
    }

    private void SyncFrom(Pane source)
    {
        var row = RowsOf(source)[IndexOf(source)];
        _selectedMethodIndex = row.MethodIndex;
        _selectedIlOffset = row.IsCode ? row.IlOffset : null;

        _syncing = true;
        try
        {
            if (row.IsPlain)
            {
                // 标题/提示没有偏移：三栏一起落到同一个方法的标题上，别拿上一行的偏移去猜。
                foreach (var pane in OtherPanes(source))
                {
                    SelectHeader(pane, row.MethodIndex);
                }

                return;
            }

            if (source == Pane.Native)
            {
                SyncFromNative(row);
                return;
            }

            if (row.IlOffset is not { } offset)
            {
                return;
            }

            if (source == Pane.CSharp)
            {
                SelectOffset(Pane.Il, row.MethodIndex, offset);
            }
            else
            {
                SelectOffset(Pane.CSharp, row.MethodIndex, offset);
            }

            SelectNativeApprox(row.MethodIndex, offset);
        }
        finally
        {
            _syncing = false;
        }
    }

    /// <summary>原生行按方法内序号比例映射回 IL（WPF `SyncFromNative` 同款算法）。</summary>
    /// <remarks>
    /// 不用指令上的偏移提示：同一段 IL 往往对应一串原生指令，提示值会重复；
    /// 按「最后一条提示 ≤ 目标偏移」去挑，就会跳到方法末尾那条，看起来像选错了行。
    /// </remarks>
    private void SyncFromNative(DeclarationLine row)
    {
        var ilRows = RowsOf(Pane.Il);
        var ilIndices = CodeIndices(Pane.Il, row.MethodIndex);
        var nativeIndices = CodeIndices(Pane.Native, row.MethodIndex);
        if (ilIndices.Count == 0 || nativeIndices.Count == 0)
        {
            return;
        }

        var nativeOrdinal = nativeIndices.IndexOf(_selectedNativeIndex);
        var target = ilIndices[MapOrdinal(
            nativeOrdinal < 0 ? 0 : nativeOrdinal, nativeIndices.Count, ilIndices.Count)];

        SetPaneIndex(Pane.Il, target);
        _selectedIlOffset = ilRows[target].IlOffset;
        if (_selectedIlOffset is { } ilOffset)
        {
            SelectOffset(Pane.CSharp, row.MethodIndex, ilOffset);
        }
    }
}
