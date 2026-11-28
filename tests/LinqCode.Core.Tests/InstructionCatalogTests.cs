using LinqCode.Core.Instructions;
using Xunit;

namespace LinqCode.Core.Tests;

public sealed class InstructionCatalogTests
{
    [Fact]
    public void DefaultCatalogContainsBothSetsWithCompleteEntries()
    {
        var entries = InstructionCatalog.Default.Entries;

        Assert.Contains(entries, entry => entry.Set == InstructionSet.Il && entry.Mnemonic == "callvirt");
        Assert.Contains(entries, entry => entry.Set == InstructionSet.X64 && entry.Mnemonic == "MOV");
        Assert.Equal("IL", InstructionCatalog.Default.Find("callvirt")!.SetLabel);
        Assert.Equal("x64", InstructionCatalog.Default.Find("MOV")!.SetLabel);
        Assert.All(entries, entry =>
        {
            Assert.False(string.IsNullOrWhiteSpace(entry.Summary));
            Assert.False(string.IsNullOrWhiteSpace(entry.Syntax));
            Assert.False(string.IsNullOrWhiteSpace(entry.Example));
            Assert.False(string.IsNullOrWhiteSpace(entry.Pseudocode));
        });
    }

    [Fact]
    public void SearchRanksExactMnemonicFirst()
    {
        var results = InstructionCatalog.Default.Search("call", InstructionSet.Il);

        Assert.Equal("call", results[0].Mnemonic);
        Assert.Contains(results, entry => entry.Mnemonic == "callvirt");
    }

    [Fact]
    public void SearchRespectsSetFilter()
    {
        var results = InstructionCatalog.Default.Search("mov", InstructionSet.X64);

        Assert.NotEmpty(results);
        Assert.All(results, entry => Assert.Equal(InstructionSet.X64, entry.Set));
    }

    [Fact]
    public void ChineseKeywordSearchesDescriptions()
    {
        var results = InstructionCatalog.Default.Search("跳转", InstructionSet.Il);

        Assert.Contains(results, entry => entry.Mnemonic is "br" or "beq" or "bne.un" or "switch");
    }

    [Fact]
    public void AliasMatchesInstruction()
    {
        Assert.Equal("ldc.i4.N", InstructionCatalog.Default.Search("ldc.i4.3", InstructionSet.Il)[0].Mnemonic);
        Assert.Equal("JE", InstructionCatalog.Default.Search("jz", InstructionSet.X64)[0].Mnemonic);
    }

    [Fact]
    public void FindUsesAliases()
    {
        var entry = InstructionCatalog.Default.Find("cqo", InstructionSet.X64);

        Assert.NotNull(entry);
        Assert.Equal("CDQ", entry.Mnemonic);
    }

    [Fact]
    public void EveryExampleHasLineByLineExplanation()
    {
        foreach (var entry in InstructionCatalog.Default.Entries)
        {
            Assert.NotEmpty(InstructionCatalog.Default.ExplainExample(entry));
        }
    }

    [Fact]
    public void WalkthroughPrefersInlineCommentAndUnderstandsPrefixes()
    {
        var adc = InstructionCatalog.Default.Find("ADC", InstructionSet.X64)!;
        var adcLines = InstructionCatalog.Default.ExplainExample(adc);
        Assert.Equal(["add rax, rcx", "adc rdx, r8"], adcLines.Select(line => line.Code));
        Assert.Equal("高 64 位带进位相加", adcLines[1].Explanation);

        var movs = InstructionCatalog.Default.Find("MOVS", InstructionSet.X64)!;
        var movsLines = InstructionCatalog.Default.ExplainExample(movs);
        Assert.Equal("movsb", movsLines[^1].Code);
        Assert.Equal(movs.Summary, movsLines[^1].Explanation);
    }

    [Fact]
    public void DuplicateMnemonicIsRejected()
    {
        var entry = new InstructionEntry(
            InstructionSet.Il, "add", "算术", "summary", "description", "add", "add", "x + y");

        var error = Assert.Throws<InvalidOperationException>(() => InstructionCatalog.Create([entry, entry]));
        Assert.Contains("add", error.Message, StringComparison.Ordinal);
    }
}
