# Akbura component preview

An editor owns a session for one C# project and one open Akbura buffer. Start the
session only on an explicit user action. Building a project runs its MSBuild
targets, generators and application code with the user's permissions.

## Editor integration

The .NET Standard client in `Akbura.Preview.Client` starts the .NET 10 host and
coalesces editor changes. Call `Start` with absolute paths, the current text, a
parent HWND and its client size in physical pixels. Use `Update` with an immutable
snapshot, forward resize and focus events and dispose the client on close.
`StatusChanged` runs on a worker thread. Marshal updates to the editor UI.

Other clients can launch `dotnet Akbura.Preview.Host.dll` and exchange one UTF-8
JSON object per line over stdin and stdout. Stderr carries application logs.
Each process accepts one `open` followed by any number of edits and window events.
Closing stdin cancels the session. An example exchange with an illustrative HWND
and project path follows.

```jsonl
{"kind":"open","revision":1,"project":"C:/Demo/Demo.csproj","document":"C:/Demo/Hello.akbura","windowHandle":12345,"width":640,"height":480,"text":"using Avalonia.Controls;\n<TextBlock Text=\"Hello\"/>"}
{"kind":"update","revision":2,"text":"using Avalonia.Controls;\n<TextBlock Text=\"Updated\"/>"}
{"kind":"resize","width":800,"height":600}
{"kind":"focus"}
```

Send increasing revisions and the complete buffer text. Ignore stale replies.
`loading` reports startup progress. A successful `ready` includes the revision,
component name in `text` and child `windowHandle`. A recoverable `error` includes
the revision and diagnostic text. `exited` reports a startup or session failure.
The transport currently embeds an Avalonia child HWND on Windows. Editors with
no native parent window will need another rendering transport.

## Project lifetime

The host builds the saved project in Debug once. It uses the project's
`BuildAvaloniaApp` factory when available, then looks for an application type
or supplies a default application for libraries. The project's entry point
is never invoked. A saved project that cannot build must be fixed before Start.

`Akbura.Preview.Compiler` keeps the MSBuild workspace and incremental generator
driver alive. A typical edit compiles only the selected component against the
built project. Edits requiring other declarations can fall back to an in-memory
project compilation. No source files are written. Save changes to other files
and restart the session to pick them up.

The host replaces the component after successful compilation. Edits made in
the parameters and state panel belong to that instance. Replacing it resets
those values. The host detaches old controls and requests assembly unloading.
Avalonia can retain registered property IDs until the process ends.
