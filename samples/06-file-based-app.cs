#!/usr/bin/env dotnet
#:sdk Microsoft.NET.Sdk
// #:property PublishAot=false

// .NET 10 File-Based App：一个 .cs 文件就是完整程序，不需要 .csproj。
// 本宿主打开/运行它时，文件头部的 #: 指令会被翻译成查询头部。
using System.Text;

var rows = new[] { ("Alice", 92), ("Bob", 78), ("Cara", 85) };
foreach (var (name, score) in rows)
{
    Console.WriteLine($"{name,-6}{score,4}");
}

var summary = new StringBuilder("total: ")
    .Append(rows.Sum(row => row.Item2))
    .ToString();
summary.Dump();
