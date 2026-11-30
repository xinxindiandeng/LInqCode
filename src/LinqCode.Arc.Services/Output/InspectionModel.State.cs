namespace LinqCode.Arc.Services.Output;

// 对外状态：加载中/原生加载中、三栏开关、状态文本与空态提示，以及三个选中项。
// 选中项走属性 setter（界面双向绑定），真正的联动逻辑在 .Selection 片。
public sealed partial class InspectionModel
{
    public bool IsLoading
    {
        get => _isLoading;
        private set => SetProperty(ref _isLoading, value);
    }

    /// <summary>原生反汇编单独进行：勾上开关时才补一次，不阻塞 IL/C#。</summary>
    public bool IsLoadingNative
    {
        get => _isLoadingNative;
        private set => SetProperty(ref _isLoadingNative, value);
    }

    /// <summary>这次产物是否已经取过原生反汇编（失败也算，避免一开开关就反复起宿主）。</summary>
    public bool HasNativeInspection => _native is not null;

    /// <summary>没有可显示的内容（无产物 / 无方法 / 未接服务）。</summary>
    public bool IsEmpty => Methods.Count == 0;

    public bool HasContent => Methods.Count > 0;

    public bool ShowCSharp
    {
        get => _showCSharp;
        set => SetProperty(ref _showCSharp, value);
    }

    public bool ShowNative
    {
        get => _showNative;
        set => SetProperty(ref _showNative, value);
    }

    /// <summary>状态行：加载中 / 方法数 / 失败原因。</summary>
    public string StatusText
    {
        get => _statusText;
        private set => SetProperty(ref _statusText, value);
    }

    /// <summary>原生反汇编的说明（多半是「找不到检查宿主」）。</summary>
    public string NativeNotes
    {
        get => _nativeNotes;
        private set => SetProperty(ref _nativeNotes, value);
    }

    /// <summary>原生栏整体为空时的原因；冒烟脚本会把它写进日志。</summary>
    public string NativeEmptyHint
    {
        get => _nativeEmptyHint;
        private set => SetProperty(ref _nativeEmptyHint, value);
    }

    public string EmptyHint
    {
        get => _emptyHint;
        private set => SetProperty(ref _emptyHint, value);
    }

    public int SelectedCSharpIndex
    {
        get => _selectedCSharpIndex;
        set => SelectCSharp(value);
    }

    public int SelectedIlIndex
    {
        get => _selectedIlIndex;
        set => SelectIl(value);
    }

    public int SelectedNativeIndex
    {
        get => _selectedNativeIndex;
        set => SelectNative(value);
    }
}
