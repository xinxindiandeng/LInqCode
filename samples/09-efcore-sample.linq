<Query Kind="Statements">
  <Name>EF Core 示例（SQL 面板）</Name>
</Query>

// 把 Database.Open() 的连接交给 EF Core；运行后切到结果的 SQL 页签，
// 就能看到 EF 实际发出去的语句（宿主会记录连接上执行的每条命令）。
using Microsoft.EntityFrameworkCore;

using var connection = Database.Open();
var options = new DbContextOptionsBuilder<SampleContext>()
    .UseSqlite(connection)
    .Options;

using var db = new SampleContext(options);
var people = db.People.OrderBy(person => person.Id).ToList();
people.Dump();

db.Orders.Where(order => order.Amount > 20).ToQueryString().Dump("EF 生成的 SQL");

sealed class SampleContext(DbContextOptions<SampleContext> options) : DbContext(options)
{
    public DbSet<Person> People => Set<Person>();

    public DbSet<Order> Orders => Set<Order>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Person>().ToTable("People");
        modelBuilder.Entity<Order>().ToTable("Orders");
    }
}

sealed class Person
{
    public long Id { get; set; }

    public string Name { get; set; } = string.Empty;

    public long Age { get; set; }
}

sealed class Order
{
    public long Id { get; set; }

    public long PersonId { get; set; }

    public double Amount { get; set; }

    public string OrderedAt { get; set; } = string.Empty;
}