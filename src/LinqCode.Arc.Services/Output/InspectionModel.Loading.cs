using LinqCode.Arc.Localization;

namespace LinqCode.Arc.Services.Output;

// 两条加载链：LoadAsync（反编译出方法列表）与 LoadNativeAsync（进程间拿原生反汇编）。
// 两者都按「产物路径」防陈旧回写；原生失败只写 NativeNotes，绝不抛。
public sealed partial class InspectionModel
{
    /// <summary>
    /// 载入一个编译产物。已经载过同一条路径就直接返回——切来切去不该反复反编译。
    /// </summary>
    public async Task LoadAsync(string? assemblyPath, CancellationToken cancellationToken = default)
    {
        if (string.Equals(_loadedPath, assemblyPath, StringComparison.OrdinalIgnoreCase) && _inspection is not null)
        {
            return;
        }

        _loadedPath = assemblyPath;
        _methods = [];
        _csharpLines = [];
        _ilLines = [];
        _nativeLines = [];
        RaisePropertyChanged(nameof(Methods));
        NotifyRowsChanged();
        ResetSelection();
        _inspection = null;
        _native = null;
        RaisePropertyChanged(nameof(HasNativeInspection));
        NativeNotes = string.Empty;
        NativeEmptyHint = string.Empty;
        RaisePropertyChanged(nameof(IsEmpty));
        RaisePropertyChanged(nameof(HasContent));

        if (string.IsNullOrWhiteSpace(assemblyPath))
        {
            // 空态文案与 WPF 版同一资源键（Results.Inspection.Empty）。
            EmptyHint = Loc("Results.Inspection.Empty", "运行查询后，可在此查看 IL 与原生代码。");
            StatusText = string.Empty;
            return;
        }

        if (_service is null)
        {
            EmptyHint = Loc("Results.Inspection.NoService", "检查服务未接入：IL 与伪代码需要 Roslyn / Cecil 反编译。");
            StatusText = string.Empty;
            return;
        }

        IsLoading = true;
        StatusText = Loc("Results.Inspection.Decompiling", "正在反编译…");
        try
        {
            var path = assemblyPath;
            var inspection = await Task.Run(() => _service.Inspect(path), cancellationToken).ConfigureAwait(true);
            if (!string.Equals(_loadedPath, path, StringComparison.OrdinalIgnoreCase))
            {
                // 期间又跑了一次，产物已经换了：这次结果作废，别把旧程序集的 IL 显示出来。
                return;
            }

            _inspection = inspection;
            // 编译器生成的类型（闭包类、<Module>）排在后面，入口方法就能落在上面，
            // 与 WPF 一样「进页签先看到 Main」。
            var userTypes = inspection.Types
                .Where(type => !type.IsCompilerGenerated)
                .Select(type => type.FullName)
                .ToHashSet(StringComparer.Ordinal);
            var ordered = inspection.AllMethods
                .OrderBy(method => userTypes.Contains(method.DeclaringTypeName) ? 0 : 1)
                .ToArray();
            _methods = ordered;
            RaisePropertyChanged(nameof(Methods));
            RaisePropertyChanged(nameof(IsEmpty));
            RaisePropertyChanged(nameof(HasContent));
            StatusText = Methods.Count == 0
                ? Loc("Results.Inspection.NoMethods", "产物里没有可显示的方法。")
                : ArcLocalizationHub.Current?.Format("Results.Inspection.MethodCount", Methods.Count)
                    ?? $"共 {Methods.Count} 个方法";
            EmptyHint = Methods.Count == 0
                ? Loc("Results.Inspection.NoMethods", "产物里没有可显示的方法。")
                : string.Empty;

            if (ShowNative && Methods.Count > 0)
            {
                await LoadNativeAsync(cancellationToken).ConfigureAwait(true);
            }

            RebuildRows();
        }
        catch (OperationCanceledException)
        {
            StatusText = Loc("Results.Cancelled", "查询已取消。");
        }
#pragma warning disable CA1031 // 反编译第三方产物可能抛任意异常：这里只做提示。
        catch (Exception ex)
#pragma warning restore CA1031
        {
            EmptyHint = ArcLocalizationHub.Current?.Format("Results.Inspection.Failed", ex.Message)
                ?? $"反编译失败：{ex.Message}";
            StatusText = string.Empty;
        }
        finally
        {
            IsLoading = false;
        }
    }

    /// <summary>加载原生反汇编；失败只写 <see cref="NativeNotes"/>。</summary>
    public async Task LoadNativeAsync(CancellationToken cancellationToken = default)
    {
        if (_service is null || _inspection is null || string.IsNullOrWhiteSpace(_loadedPath))
        {
            return;
        }

        var tokens = _inspection.AllMethods.Select(method => method.MetadataToken).ToArray();
        if (tokens.Length == 0)
        {
            return;
        }

        IsLoadingNative = true;
        try
        {
            var path = _loadedPath;
            var native = await _service.InspectNativeAsync(path, tokens, cancellationToken).ConfigureAwait(true);
            _native = native;
            RaisePropertyChanged(nameof(HasNativeInspection));
            // Notes 可空（旧宿主不带说明），所以先取出再判空，别直接点 Count。
            NativeNotes = native.Notes is { Count: > 0 } notes ? string.Join(" ", notes) : string.Empty;
            RebuildRows();
        }
        catch (OperationCanceledException)
        {
            NativeNotes = Loc("Results.Inspection.NativeCancelled", "原生反汇编已取消。");
        }
#pragma warning disable CA1031 // 外部进程的失败形态不可枚举（超时、退出码、协议错）。
        catch (Exception ex)
#pragma warning restore CA1031
        {
            NativeNotes = ArcLocalizationHub.Current?.Format("Results.Inspection.NativeFailed", ex.Message)
            ?? $"原生反汇编失败：{ex.Message}";
        }
        finally
        {
            IsLoadingNative = false;
        }
    }
}
