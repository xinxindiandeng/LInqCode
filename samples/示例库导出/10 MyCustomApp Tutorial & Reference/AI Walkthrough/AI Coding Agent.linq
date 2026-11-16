<Query Kind="Program">
  <Namespace>System.Net</Namespace>
  <AutoDumpHeading>true</AutoDumpHeading>
</Query>

/* LINQPad's coding agent works from directly within the editor.

To activate, just press Ctrl+I / Command-I.

With all providers except Claude Code, LINQPad manually orchestrates to
maximize token efficiency. (See note at bottom for Claude Code.)

With this tool, you can:
	- ask questions about the current script
	- write new scripts
	- edit/refactor existing code with red/green diffing
	- demo C# and .NET features
	- demo LINQPad features such as Dump(), Chart() and Excel interop
	- get started with any popular NuGet package

LINQPad checks the model's output against the compiler, giving the model a 
chance to fix any compilation errors before posting.

For instance, press Ctrl+I now and ask it this:

	Modernize this code

The model will replace the obsolete types, use newer C# features and solve the
problem of the hard-coded password. */

void Main()
{
	GetResponse ("hardCodedPassword").Dump();
}

string GetResponse (string password)
{
	using (var client = new WebClient())
	{
		client.Headers.Add ("Auth", password);
		return client.DownloadString ("http://example.com/");
	}
}

// TIP: To focus the model's attention on a particular piece of code, 
//      select that code in the editor before submitting.
//
// TIP: The Undo/Redo buffer works with diffs.
//
// TIP: After it's done, click 'Continue conversation' if you need to follow up.
//      LINQPad will create a conversation that includes all the relevant context.

// CLAUDE CODE
//
// If you choose 'Claude Code' as the provider, the AI coding agent behaves as
// though you typed the question into the Claude Code panel, except that:
// (1) Claude is given the caret position and selection markers
// (2) Claude can post a copy of its response as a speech bubble in the editor
// You can click 'Continue conversation' to resume your Claude session as normal.