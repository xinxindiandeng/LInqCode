<Query Kind="Statements">
  <Name>数据库查询（C#）</Name>
</Query>

// 先在工具栏选择一个连接；lprun 用 -cx=连接名 指定。
using var db = Database.Open();

using var cmd = db.CreateCommand();
cmd.CommandText = """
    select 1 as Id, 'Ada' as Name, 36 as Age
    union all select 2, 'Grace', 85
    union all select 3, 'Alan', 41
    """;

using var reader = cmd.ExecuteReader();
var people = new List<object>();
while (reader.Read())
{
    people.Add(new
    {
        Id = reader.GetInt64(0),
        Name = reader.GetString(1),
        Age = reader.GetInt64(2),
    });
}

people.Dump("来自数据库");

using var count = db.CreateCommand();
count.CommandText = "select count(*) from (select 1 as Id union all select 2 union all select 3) t";
count.ExecuteScalar().Dump("统计");
