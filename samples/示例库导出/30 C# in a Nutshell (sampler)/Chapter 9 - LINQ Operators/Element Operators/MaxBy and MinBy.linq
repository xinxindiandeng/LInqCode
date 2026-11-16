<Query Kind="Statements" />

string[] names = { "Tom", "Dick", "Harry", "Mary", "Jay" };

names.MaxBy (n => n.Length).Dump();
names.MinBy (n => n.Length).Dump();

// If the sequence is empty, it returns null:
names.Take(0).MaxBy (n => n.Length).Dump();
