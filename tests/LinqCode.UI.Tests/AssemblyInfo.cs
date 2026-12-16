using Xunit;

// WPF 的 Application.LoadComponent 共享 Pack URI 缓存，多测试类并行构造 XAML 控件时偶发
// PackagePart.IsStreamClosed 竞态（全量跑时 UI 用例 315 例中单点失败，单独复跑 315 例全过）。
[assembly: CollectionBehavior(DisableTestParallelization = true)]
