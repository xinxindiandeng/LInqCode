<Query Kind="Statements" />

var customers =
	new XElement ("customers",
		new XElement ("customer", new XAttribute ("id", 1),
			new XElement ("name", "Sue"),
			new XElement ("buys", 3) 
		)
	);
	
customers.Dump();