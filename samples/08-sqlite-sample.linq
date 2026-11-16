<Query Kind="Statements">
  <Name>SQLite 示例库（C#）</Name>
</Query>

// 应用首次启动会创建示例库（People / Orders 两张表），并登记连接“示例数据库”。
// 在工具栏选中该连接后运行；lprun 用 -cx=示例数据库 指定。
using var db = Database.Open();

using var people = db.CreateCommand();
people.CommandText = "select Id, Name, Age from People order by Id";
using var reader = people.ExecuteReader();
var rows = new List<object>();
while (reader.Read())
{
    rows.Add(new
    {
        Id = reader.GetInt64(0),
        Name = reader.GetString(1),
        Age = reader.GetInt64(2),
    });
}

rows.Dump("People");

using var orders = db.CreateCommand();
orders.CommandText = """
    select p.Name, count(o.Id) as Orders, coalesce(sum(o.Amount), 0) as Total
    from People p
    left join Orders o on o.PersonId = p.Id
    group by p.Id
    order by p.Id
    """;
using var orderReader = orders.ExecuteReader();
var stats = new List<object>();
while (orderReader.Read())
{
    stats.Add(new
    {
        Name = orderReader.GetString(0),
        Orders = orderReader.GetInt64(1),
        Total = orderReader.GetDouble(2),
    });
}

stats.Dump("订单统计");