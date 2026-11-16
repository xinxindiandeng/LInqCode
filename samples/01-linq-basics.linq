<Query Kind="Statements">
  <Name>LINQ 基础</Name>
</Query>

var people = new[]
{
    new { Name = "Ada", Age = 36, City = "London" },
    new { Name = "Grace", Age = 85, City = "New York" },
    new { Name = "Alan", Age = 41, City = "London" },
    new { Name = "Linus", Age = 55, City = "Portland" },
};

people
    .Where(p => p.Age >= 40)
    .OrderByDescending(p => p.Age)
    .Select((p, index) => new { Rank = index + 1, p.Name, p.Age, p.City })
    .Dump("40 岁以上");

people
    .GroupBy(p => p.City)
    .Select(g => new { City = g.Key, Count = g.Count(), AverageAge = g.Average(p => p.Age) })
    .Dump("按城市汇总");
