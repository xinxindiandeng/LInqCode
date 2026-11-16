/* In .NET 10, you can run a .cs file directly from the command-line with `dotnet run <file.cs>`
without needing a .csproj file.

A .cs file that you run directly from the command-line is called a *File-based App*.

File-based Apps can optionally include special directives to import projects and NuGet packages.

LINQPad 9 lets you open and run any .cs file - including File-based Apps - and supports the
special new directives for importing projects and NuGet packages. This makes it easy to develop
and debug File-based Apps in LINQPad.

To reference a project, use the `#:project` directive. Both absolute and relative paths are supported:
#:project ../../MyProject.csproj

To reference a NuGet package, use the #:package directive. Floating versions (wildcards) are supported.
The following references the latest version of Humanizer.Core:  */
#:package Humanizer.Core@*

using Humanizer;

Console.WriteLine ("Hello from " + AppDomain.CurrentDomain.FriendlyName);
Console.WriteLine (1234567.ToWords());
Console.WriteLine ();

// You can use LINQPad methods (such as Dump and Util.*) only when running the script inside LINQPad.
// To prevent errors when running the script externally, wrap such calls in #if LINQPAD

// This code will execute only when running from LINQPad.
#if LINQPAD
	"LINQPad supports File-based Apps".Dump();
	// Materialize the current sample script to a file, so we can run it with 'dotnet run':
	File.WriteAllText ("script.cs", Util.CurrentScript.Text);
	Util.Cmd ($"dotnet run \"{Path.GetFullPath ("script.cs")}\"");
	// (This will work only under .NET 10 or later.)
#endif
