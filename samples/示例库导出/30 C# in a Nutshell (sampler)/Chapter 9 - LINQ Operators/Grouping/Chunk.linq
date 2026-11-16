<Query Kind="Statements" />

var numbers = new[] { 1, 2, 3, 4, 5, 6, 7, 8 };

numbers.Chunk(3).Dump();

foreach (int[] chunk in numbers.Chunk (3))
	Console.WriteLine (string.Join (", ", chunk));