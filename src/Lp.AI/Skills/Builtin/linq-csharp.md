# LINQ / C# 查询技能

用于 LINQPad 中的 C# Program、Statement(s) 和 Expression 脚本。

## 工作方式

1. 先读取当前脚本和选区，保留现有 `Dump()` 风格。
2. 不确定 API 时先查编译错误，不要编造不存在的重载。
3. 修改脚本使用 `write_script` 或选区替换，等待用户接受提案。
4. 解释结果时引用实际输出，不要虚构行数或异常。

## 常见优化

- 延迟执行与重复枚举：必要时 `ToList()` 一次。
- `IQueryable` 到 `IEnumerable` 的边界：尽量把过滤放在服务端。
- N+1：使用 `Include`、投影或批量查询。
- 可空性：区分 `null`、空集合和空字符串。
- 异步：I/O 使用 `await`，不要阻塞线程。