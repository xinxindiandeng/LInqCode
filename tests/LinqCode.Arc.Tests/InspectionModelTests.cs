using LinqCode.Abstractions.Inspection;
using LinqCode.Arc.Services.Output;
using Xunit;

namespace LinqCode.Arc.Tests;

/// <summary>
/// 检查页：方法列表、三栏行、按 IL 偏移同步选中。
/// </summary>
/// <remarks>
/// 「点 IL 跳到对应 C# 行，再跳到对应原生指令」是这一页的核心体验，
/// 而这套偏移匹配全在模型里。界面只绑三个 SelectedIndex，所以这里可以对它下断言。
/// </remarks>
public sealed class InspectionModelTests
{
    [Fact]
    public async Task LoadPutsUserTypeMethodsFirst()
    {
        var model = new InspectionModel(new FakeInspectionService { Inspection = FakeInspectionService.TwoTypes() });

        await model.LoadAsync("query.dll");

        // 第一个是编译器生成的闭包方法的话，用户一进这页看到的就是一堆无意义的 IL。
        Assert.Equal("LpGenerated.QueryRunner", model.Methods[0].DeclaringTypeName);
        Assert.Equal("LpGenerated.QueryRunner.Run ()", model.Methods[0].DisplayName);
        Assert.Equal(2, model.Methods.Count);
        Assert.True(model.HasContent);
        Assert.False(model.IsEmpty);
        Assert.Equal("共 2 个方法", model.StatusText);
    }

    [Fact]
    public async Task LoadListsEveryMethodWithHeadersAndStartsUnselected()
    {
        var model = new InspectionModel(new FakeInspectionService { Inspection = FakeInspectionService.TwoTypes() });

        await model.LoadAsync("query.dll");

        // 与 WPF 版一致：三栏都从「没有选中行」开始，点哪一行再由模型同步另外两栏。
        Assert.Equal(-1, model.SelectedCSharpIndex);
        Assert.Equal(-1, model.SelectedIlIndex);
        Assert.Equal(-1, model.SelectedNativeIndex);

        // 所有方法连续排列，每个方法前一条标题行；不是只显示下拉里选中的那一个。
        Assert.True(model.CSharpLines[0].IsHeader);
        Assert.Equal("LpGenerated.QueryRunner.Run ()", model.CSharpLines[0].Text);
        Assert.True(model.IlLines[0].IsHeader);
        Assert.True(model.NativeLines[0].IsHeader);
        Assert.Equal(4, model.CSharpLines.Count(line => line.IsCode));
        Assert.Equal(6, model.IlLines.Count(line => line.IsCode));

        // 伪代码行的行首是它对应的 IL 偏移，一眼能对上右栏。
        Assert.Equal("IL_0000", model.CSharpLines[1].Gutter);
        Assert.Equal("nop", model.IlLines[1].Mnemonic);
    }

    [Fact]
    public async Task AllMethodsAreListedSoMainEntryIsVisible()
    {
        var main = FakeInspectionService.Method("LpGenerated.Program", "Main", 500);
        var helper = FakeInspectionService.Method("LpGenerated.Helper", "Run", 600);
        var model = new InspectionModel(new FakeInspectionService
        {
            Inspection = new QueryInspection("query.dll",
            [
                new InspectedType("LpGenerated.Program", "Program", false, [main]),
                new InspectedType("LpGenerated.Helper", "Helper", false, [helper]),
            ]),
            Native = new NativeInspectionResult([]),
        });

        await model.LoadAsync("query.dll");

        // 以前只渲染下拉里选中的方法，入口 Main 经常被另一个方法挡掉。
        Assert.Contains(model.IlLines, line => line.IsHeader && line.Text.Contains("Main", StringComparison.Ordinal));
        Assert.Contains(model.CSharpLines, line => line.IsHeader && line.Text.Contains("Main", StringComparison.Ordinal));
        Assert.Contains(model.NativeLines, line => line.IsHeader && line.Text.Contains("Main", StringComparison.Ordinal));
    }

    [Fact]
    public async Task SelectingIlLineMovesCSharpToTheNearestStatement()
    {
        var model = new InspectionModel(new FakeInspectionService { Inspection = FakeInspectionService.TwoTypes() });
        await model.LoadAsync("query.dll");

        model.SelectIl(2); // IL_0005，正好有一条伪代码

        Assert.Equal(2, model.SelectedIlIndex);
        Assert.Equal(2, model.SelectedCSharpIndex);

        // 回到 IL_0000：伪代码跟到第 1 行（第 0 行是方法标题）。
        model.SelectIl(1);
        Assert.Equal(1, model.SelectedCSharpIndex);

        // 点方法标题：三栏都落到同一条标题上，不拿偏移乱猜。
        model.SelectIl(0);
        Assert.Equal(0, model.SelectedCSharpIndex);
        Assert.Equal(0, model.SelectedNativeIndex);
        Assert.True(model.NativeLines[0].IsHeader);
    }

    [Fact]
    public async Task SyncStaysInsideTheSelectedMethod()
    {
        var model = new InspectionModel(new FakeInspectionService { Inspection = FakeInspectionService.TwoTypes() });
        await model.LoadAsync("query.dll");

        // 第二个方法里的 IL_0005：C# 要落到同一个方法的 5 号行，不能串回第一个方法的同名偏移。
        model.SelectIl(6);

        Assert.Equal(6, model.SelectedIlIndex);
        Assert.Equal(5, model.SelectedCSharpIndex);
        Assert.Equal(1, model.CSharpLines[5].MethodIndex);
    }

    [Fact]
    public async Task SelectingCSharpLineMovesIlByNearestOffset()
    {
        var model = new InspectionModel(new FakeInspectionService { Inspection = FakeInspectionService.TwoTypes() });
        await model.LoadAsync("query.dll");

        model.SelectCSharp(2); // return x; 挂在 IL_0005

        Assert.Equal(2, model.SelectedIlIndex);
    }

    [Fact]
    public async Task SelectingNativeRowMapsBackByOrdinal()
    {
        // 同一段 IL 常对应多条原生指令，偏移提示值会重复；与 WPF 一样按方法内序号比例映射。
        var method = FakeInspectionService.Method("LpGenerated.QueryRunner", "Run", 200);
        var native = new NativeInspectionResult(
            [
                new NativeMethodDisassembly(
                    200,
                    "QueryRunner.Run ()",
                    [
                        new NativeInstruction("0001", "mov rax, rcx", 3),
                        new NativeInstruction("0002", "ret", 7),
                    ]),
            ]);
        var model = new InspectionModel(new FakeInspectionService
        {
            Inspection = new QueryInspection("query.dll", [new InspectedType("LpGenerated.QueryRunner", "QueryRunner", false, [method])]),
            Native = native,
        });

        await model.LoadAsync("query.dll");
        Assert.Equal(2, model.NativeLines.Count(line => line.IsCode));

        // 原生第 2 条（序号 1 / 共 2 条）映射到 IL 第 3 条（序号 2 / 共 3 条），
        // C# 再按 IL_0009 取「不大于它的最后一个伪代码行」→ IL_0005。
        model.SelectNative(2);

        Assert.Equal(3, model.SelectedIlIndex);
        Assert.Equal(2, model.SelectedCSharpIndex);
    }

    [Fact]
    public async Task SamePathIsNotDecompiledTwice()
    {
        var service = new FakeInspectionService { Inspection = FakeInspectionService.TwoTypes() };
        var model = new InspectionModel(service);

        await model.LoadAsync("query.dll");
        await model.LoadAsync("query.dll");

        // 切页签会反复调 LoadAsync：每次都反编译的话，来回点几下就卡住了。
        Assert.Equal(1, service.InspectCalls);
    }

    [Fact]
    public async Task MissingAssemblyExplainsInsteadOfShowingBlankPanes()
    {
        var model = new InspectionModel(new FakeInspectionService());

        await model.LoadAsync(null);

        Assert.True(model.IsEmpty);
        // 空态文案与 WPF 版同键（Results.Inspection.Empty）。
        Assert.Contains("运行查询后", model.EmptyHint, StringComparison.Ordinal);
        Assert.Empty(model.CSharpLines);
    }

    [Fact]
    public async Task BrokenInspectionOnlyReportsTheReason()
    {
        var model = new InspectionModel(new FakeInspectionService
        {
            Inspection = new QueryInspection("query.dll", []),
        });

        await model.LoadAsync("query.dll");

        Assert.True(model.IsEmpty);
        Assert.Contains("没有可显示的方法", model.EmptyHint, StringComparison.Ordinal);
    }

    [Fact]
    public async Task NativeNotesSurfaceWhenTheHostIsMissing()
    {
        var model = new InspectionModel(new FakeInspectionService
        {
            Inspection = FakeInspectionService.TwoTypes(),
            Native = new NativeInspectionResult([], ["找不到检查宿主：LinqCode.Host.exe"]),
        });

        await model.LoadAsync("query.dll");

        // 新前端还没随宿主发布：这条链路本来就是「有就用，没有也能看 IL」，只提示不抛。
        Assert.Contains("找不到检查宿主", model.NativeNotes, StringComparison.Ordinal);
        Assert.DoesNotContain(model.NativeLines, line => line.IsCode);
    }

    [Fact]
    public async Task NegativeSelectionFromAReboundListIsIgnored()
    {
        var model = new InspectionModel(new FakeInspectionService { Inspection = FakeInspectionService.TwoTypes() });
        await model.LoadAsync("query.dll");

        model.SelectIl(2);

        // 行集合整表替换时，ListBox 会把 SelectedIndex 回写成 -1；照收就会把刚设好的选中项清掉。
        model.SelectIl(-1);

        Assert.Equal(2, model.SelectedIlIndex);
    }

    [Fact]
    public async Task IlCommentsAreSplitFromOperands()
    {
        var method = new InspectedMethod(
            200,
            "LpGenerated.QueryRunner",
            "Run",
            "LpGenerated.QueryRunner.Run ()",
            [new IlLine(1, "IL_0001", "ldc.i4.1", "1  // 1")],
            [new CSharpLine("return 1;", 1)]);
        var model = new InspectionModel(new FakeInspectionService
        {
            Inspection = new QueryInspection("query.dll", [new InspectedType("LpGenerated.QueryRunner", "QueryRunner", false, [method])]),
            Native = new NativeInspectionResult([]),
        });

        await model.LoadAsync("query.dll");

        // 常量操作数尾部的十进制注释单独成列，才能用弱化颜色显示而不挤在操作数里。
        Assert.True(model.IlLines[0].IsHeader);
        Assert.Equal("1", model.IlLines[1].Text);
        Assert.Equal("  // 1", model.IlLines[1].Comment);
        Assert.Equal("IL · 1 行", model.IlCountText);
    }

    [Fact]
    public async Task NativeRowsSplitMnemonicAndUseMethodRelativeAddresses()
    {
        var method = FakeInspectionService.Method("LpGenerated.QueryRunner", "Run", 200);
        var native = new NativeInspectionResult(
            [
                new NativeMethodDisassembly(
                    200,
                    "QueryRunner.Run ()",
                    [
                        new NativeInstruction("00007FF7A0000000", "mov\trax, rcx", 0),
                        new NativeInstruction("00007FF7A0000003", "ret", 9),
                    ]),
            ]);
        var model = new InspectionModel(new FakeInspectionService
        {
            Inspection = new QueryInspection("query.dll", [new InspectedType("LpGenerated.QueryRunner", "QueryRunner", false, [method])]),
            Native = native,
        });

        await model.LoadAsync("query.dll");

        // 绝对地址每次 JIT 都不同，栏里显示方法内相对偏移才对得上 IL。
        Assert.True(model.NativeLines[0].IsHeader);
        Assert.Equal("L0000", model.NativeLines[1].Gutter);
        Assert.Equal("L0003", model.NativeLines[2].Gutter);
        Assert.Equal("mov", model.NativeLines[1].Mnemonic);
        Assert.Equal("rax, rcx", model.NativeLines[1].Text);
        Assert.Equal("ret", model.NativeLines[2].Mnemonic);
        Assert.Equal(string.Empty, model.NativeLines[2].Text);
        Assert.Equal("原生反汇编 · 2 条", model.NativeCountText);
    }

    [Fact]
    public async Task NativeFailureShowsItsOwnHintInsideThePane()
    {
        var method = FakeInspectionService.Method("LpGenerated.QueryRunner", "Run", 200);
        var native = new NativeInspectionResult(
            [new NativeMethodDisassembly(200, "QueryRunner.Run ()", [], "JIT 超时，无法读取本机代码。")]);
        var model = new InspectionModel(new FakeInspectionService
        {
            Inspection = new QueryInspection("query.dll", [new InspectedType("LpGenerated.QueryRunner", "QueryRunner", false, [method])]),
            Native = native,
        });

        await model.LoadAsync("query.dll");

        // 原生栏单独失败时，IL/C# 仍然可用；提示写在原生栏自己的空状态里。
        Assert.True(model.IsNativeEmpty);
        Assert.Contains("JIT 超时", model.NativeEmptyHint, StringComparison.Ordinal);
        Assert.NotEmpty(model.IlLines);
    }
}
