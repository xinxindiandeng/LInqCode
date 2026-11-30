namespace LinqCode.Arc.Services.Output;

/// <summary>
/// 反汇编列表里的一行：地址/偏移、助记符、操作数或伪代码；方法标题与提示也占一行。
/// </summary>
/// <param name="Gutter">行首的地址或 IL 偏移（<c>IL_0003</c>、<c>00007FF...</c>），为空表示没有。</param>
/// <param name="Mnemonic">助记符（<c>ldarg.0</c>、<c>call</c>）；C# 伪代码行留空。</param>
/// <param name="Text">余下内容：操作数、伪代码、方法标题或提示。</param>
/// <param name="IlOffset">对应的 IL 偏移；用来在三栏之间同步选中，没有关联时为 null。</param>
/// <param name="Comment">IL 常量末尾的十进制注释；单独放一列用弱化颜色显示。</param>
/// <param name="IsHeader">方法标题行：整行显示方法签名，不参与偏移同步。</param>
/// <param name="IsComment">提示行（原生生成中/失败/无代码）：用弱化斜体显示。</param>
/// <param name="MethodIndex">属于第几个方法；同名 IL 偏移在不同方法里不会串选中。</param>
public sealed record DeclarationLine(
    string Gutter,
    string Mnemonic,
    string Text,
    int? IlOffset,
    string Comment = "",
    bool IsHeader = false,
    bool IsComment = false,
    int MethodIndex = -1)
{
    /// <summary>真正的指令/伪代码行；标题与提示不是。</summary>
    public bool IsCode => !IsHeader && !IsComment;

    /// <summary>界面用：标题与提示走整行纯文本，不显示偏移/助记符列。</summary>
    public bool IsPlain => !IsCode;
}
