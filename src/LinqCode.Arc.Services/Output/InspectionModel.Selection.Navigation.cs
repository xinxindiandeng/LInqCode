namespace LinqCode.Arc.Services.Output;

// 联动的底层操作：按偏移找行、按方法序号比例映射、整表重建后恢复选中。
// 这些方法都只依赖 _csharpLines/_ilLines/_nativeLines 与三个选中下标，可以单独测。
public sealed partial class InspectionModel
{
    private IReadOnlyList<DeclarationLine> RowsOf(Pane pane) => pane switch
    {
        Pane.CSharp => CSharpLines,
        Pane.Il => IlLines,
        _ => NativeLines,
    };

    private int IndexOf(Pane pane) => pane switch
    {
        Pane.CSharp => _selectedCSharpIndex,
        Pane.Il => _selectedIlIndex,
        _ => _selectedNativeIndex,
    };

    private static IEnumerable<Pane> OtherPanes(Pane source)
    {
        if (source != Pane.CSharp)
        {
            yield return Pane.CSharp;
        }

        if (source != Pane.Il)
        {
            yield return Pane.Il;
        }

        if (source != Pane.Native)
        {
            yield return Pane.Native;
        }
    }

    private void SetPaneIndex(Pane pane, int index)
    {
        switch (pane)
        {
            case Pane.CSharp when _selectedCSharpIndex != index:
                _selectedCSharpIndex = index;
                RaisePropertyChanged(nameof(SelectedCSharpIndex));
                break;

            case Pane.Il when _selectedIlIndex != index:
                _selectedIlIndex = index;
                RaisePropertyChanged(nameof(SelectedIlIndex));
                break;

            case Pane.Native when _selectedNativeIndex != index:
                _selectedNativeIndex = index;
                RaisePropertyChanged(nameof(SelectedNativeIndex));
                break;

            default:
                break;
        }
    }

    private void SelectHeader(Pane pane, int methodIndex)
    {
        var rows = RowsOf(pane);
        for (var index = 0; index < rows.Count; index++)
        {
            if (rows[index].IsHeader && rows[index].MethodIndex == methodIndex)
            {
                SetPaneIndex(pane, index);
                return;
            }
        }
    }

    /// <summary>按偏移找行：先精确命中，再取同一方法里「最后一个不超过它的偏移」。</summary>
    private int FindCodeIndex(IReadOnlyList<DeclarationLine> rows, int methodIndex, int offset)
    {
        var exact = -1;
        var nearest = -1;
        var first = -1;
        for (var index = 0; index < rows.Count; index++)
        {
            var candidate = rows[index];
            if (!candidate.IsCode || candidate.MethodIndex != methodIndex)
            {
                continue;
            }

            if (first < 0)
            {
                first = index;
            }

            if (candidate.IlOffset == offset)
            {
                exact = index;
                break;
            }

            if (candidate.IlOffset is { } value && value <= offset)
            {
                nearest = index;
            }
        }

        return exact >= 0 ? exact : nearest >= 0 ? nearest : first;
    }

    private void SelectOffset(Pane pane, int methodIndex, int offset)
    {
        var index = FindCodeIndex(RowsOf(pane), methodIndex, offset);
        if (index >= 0)
        {
            SetPaneIndex(pane, index);
        }
    }

    /// <summary>IL 行 → 原生行：按方法内序号比例映射（WPF `SelectNativeApprox` 同款算法）。</summary>
    private void SelectNativeApprox(int methodIndex, int offset)
    {
        var ilIndices = CodeIndices(Pane.Il, methodIndex);
        var nativeIndices = CodeIndices(Pane.Native, methodIndex);
        if (ilIndices.Count == 0 || nativeIndices.Count == 0)
        {
            return;
        }

        var ilRows = RowsOf(Pane.Il);
        var ilOrdinal = 0;
        for (var ordinal = 0; ordinal < ilIndices.Count; ordinal++)
        {
            var candidate = ilRows[ilIndices[ordinal]].IlOffset;
            if (candidate == offset)
            {
                ilOrdinal = ordinal;
                break;
            }

            if (candidate is { } value && value < offset)
            {
                ilOrdinal = ordinal;
            }
        }

        SetPaneIndex(Pane.Native, nativeIndices[MapOrdinal(ilOrdinal, ilIndices.Count, nativeIndices.Count)]);
    }

    private List<int> CodeIndices(Pane pane, int methodIndex)
    {
        var rows = RowsOf(pane);
        var indices = new List<int>();
        for (var index = 0; index < rows.Count; index++)
        {
            if (rows[index].IsCode && rows[index].MethodIndex == methodIndex)
            {
                indices.Add(index);
            }
        }

        return indices;
    }

    private static int MapOrdinal(int ordinal, int fromCount, int toCount)
    {
        if (fromCount <= 1 || toCount <= 1)
        {
            return 0;
        }

        var scaled = (int)Math.Round(ordinal * (toCount - 1.0) / (fromCount - 1));
        return Math.Clamp(scaled, 0, toCount - 1);
    }

    private void ResetSelection()
    {
        _syncing = true;
        try
        {
            _selectedMethodIndex = -1;
            _selectedIlOffset = null;
            _selectedCSharpIndex = -1;
            _selectedIlIndex = -1;
            _selectedNativeIndex = -1;
            RaisePropertyChanged(nameof(SelectedCSharpIndex));
            RaisePropertyChanged(nameof(SelectedIlIndex));
            RaisePropertyChanged(nameof(SelectedNativeIndex));
        }
        finally
        {
            _syncing = false;
        }
    }

    /// <summary>原生汇编异步到达会整表重建：选中项按「方法 + 偏移」补回去。</summary>
    private void RestoreSelection()
    {
        if (_selectedMethodIndex < 0)
        {
            return;
        }

        _syncing = true;
        try
        {
            SelectHeader(Pane.CSharp, _selectedMethodIndex);
            SelectHeader(Pane.Il, _selectedMethodIndex);
            SelectHeader(Pane.Native, _selectedMethodIndex);

            if (_selectedIlOffset is { } offset)
            {
                SelectOffset(Pane.Il, _selectedMethodIndex, offset);
                SelectOffset(Pane.CSharp, _selectedMethodIndex, offset);
            }
        }
        finally
        {
            _syncing = false;
        }
    }
}
