<Query Kind="Statements" />

string[] seq1 = { "A", "b", "C" };
string[] seq2 = { "a", "B", "c" };

seq1.UnionBy (seq2, x => x.ToUpperInvariant()).Dump();

// We can achieve the same result in this simple case with Union and an equality comparer:
seq1.Union (seq2, StringComparer.InvariantCultureIgnoreCase).Dump();
