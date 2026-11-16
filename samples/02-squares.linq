<Query Kind="Expression">
  <Name>平方表</Name>
</Query>

from n in Enumerable.Range(1, 12)
select new { n, Square = n * n, Cube = n * n * n }
