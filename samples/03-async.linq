<Query Kind="Statements">
  <Name>异步与异常</Name>
</Query>

Console.WriteLine("开始加载…");
await Task.Delay(150);

var data = await Task.FromResult(new[] { 3, 1, 4, 1, 5, 9, 2, 6 });
data.OrderBy(x => x).Dump("排序结果");

try
{
    throw new InvalidOperationException("示例异常会被结果面板捕获并高亮");
}
catch (Exception ex)
{
    ex.Dump("捕获的异常");
}
