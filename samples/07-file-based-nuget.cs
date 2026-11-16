#!/usr/bin/env dotnet
#:package Newtonsoft.Json@13.0.3
#:sdk Microsoft.NET.Sdk

// .NET 10 File-Based App 完整示例：一个 .cs 文件同时声明 NuGet 依赖和代码，不需要 .csproj。
// 本宿主（lprun / 桌面应用）会把 #:package 翻译成查询头部的 NuGet 引用再还原编译；
// 装了 .NET 10 SDK 也可以直接执行：dotnet run 07-file-based-nuget.cs
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

var order = new
{
    id = 1024,
    customer = "Ada",
    items = new[]
    {
        new { sku = "KB-01", qty = 2, price = 199.0m },
        new { sku = "MS-02", qty = 1, price = 89.5m },
    },
};

var json = JsonConvert.SerializeObject(order, Newtonsoft.Json.Formatting.Indented);
Console.WriteLine(json);

var total = JObject.Parse(json)["items"]!.Sum(item => (decimal)item["qty"]! * (decimal)item["price"]!);
Console.WriteLine($"订单合计：{total:C}");
