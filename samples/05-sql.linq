<Query Kind="Sql">
  <Name>SQL 查询</Name>
</Query>

-- 在工具栏选择一个连接后运行；lprun 用 -cx=连接名 指定。
select 1 as Id, 'Ada' as Name, 36 as Age
union all select 2, 'Grace', 85
union all select 3, 'Alan', 41
order by Age desc;

select
    (select count(*) from (select 1 as Id union all select 2 union all select 3) t) as Total,
    '示例' as Source;
