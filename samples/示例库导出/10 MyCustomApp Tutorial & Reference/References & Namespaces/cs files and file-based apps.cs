/* LINQPad lets you work with plain .cs files - including File-based Apps (introduced in .NET 10).

To create a new .cs file in LINQPad, go to File > New... and choose C# file.

With file-based apps (and .cs files in general), references are added via special directives.

To reference a project file, use the #:project directive. Both absolute and relative paths are supported:
#:project ../../MyProject.csproj

To reference a NuGet package, use the #:package directive.
The version number comes after the @ sign. Floating versions (wildcards) are permitted:   */
#:package System.Reactive@*

// Import namespaces with standard 'using' directives:

using System.Reactive;
using System.Reactive.Linq;

// You can now use the package as normal:

var observable = Observable.Interval (TimeSpan.FromSeconds (0.5)).Take (10);

// You can use LINQPad methods (such as Dump), but only when running the script inside LINQPad.
// To leverage LINQPad features while still supporting 'dotnet run', do the following:

#if LINQPAD
	observable.Dump();
#else
	observable.Subscribe (i => Console.WriteLine (i));
	Console.ReadLine();
#endif
