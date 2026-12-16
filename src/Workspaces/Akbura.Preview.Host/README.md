# Akbura component preview

An editor owns a session for one C# project and one open Akbura buffer. Start
only with explicit one-time consent or a local grant for the loaded project
and solution. Building a project runs its MSBuild
targets, generators and application code with the user's permissions.

## Editor integration

The .NET Standard client in `Akbura.Preview.Client` starts the .NET 10 host and
coalesces editor changes. Call `Start` with absolute paths, the current text, a
parent HWND and its client size in physical pixels. Use `Update` with an immutable
snapshot, forward resize and focus events and dispose the client on close.
Pass optional immutable `PreviewOptions` to `Start` and send subsequent
changes with `Configure`. Await `Completion` before reusing a process slot
or starting a replacement for a different parent HWND.
`StatusChanged` runs on a worker thread. Marshal updates to the editor UI.

Other clients can launch `dotnet Akbura.Preview.Host.dll` and exchange one UTF-8
JSON object per line over stdin and stdout. Stderr carries application logs.
Each process accepts one `open` followed by any number of edits and window events.
Closing stdin cancels the session. An example exchange with an illustrative HWND
and project path follows.

```jsonl
{"kind":"open","revision":1,"displayRevision":1,"project":"C:/Demo/Demo.csproj","document":"C:/Demo/Hello.akbura","windowHandle":12345,"width":640,"height":480,"text":"using Avalonia.Controls;\n<TextBlock Text=\"Hello\"/>"}
{"kind":"update","revision":2,"text":"using Avalonia.Controls;\n<TextBlock Text=\"Updated\"/>"}
{"kind":"resize","width":800,"height":600}
{"kind":"configure","displayRevision":2,"options":{"viewport":"fixed","width":390,"height":844,"zoomMode":"fit","zoomPercent":100,"theme":"project","shellTheme":"dark","canvasDots":true}}
{"kind":"configure","displayRevision":3,"options":{"viewport":"fill","width":0,"height":0,"zoomMode":"manual","zoomPercent":100,"theme":"project","shellTheme":"system","canvasDots":false}}
{"kind":"focus"}
```

Send increasing revisions and the complete buffer text for source edits only.
Ignore stale replies. A `focusEditor` notification requests keyboard focus
back in the originating editor when the user presses F6 inside the preview.
`loading` reports startup progress. A successful `ready` includes the revision,
component name in `text` and child `windowHandle`. A recoverable `error` includes
the revision and diagnostic text. `exited` reports a startup or session failure.
The interactive transport embeds an Avalonia child HWND on Windows. For a single
PNG frame without an HWND, the [MCP preview tool](../Akbura.Mcp/README.md#akbura_preview_component)
uses a separate `Akbura.Preview.Snapshot` worker with Avalonia Headless and Skia.
It reuses the preview compiler and application initialization against a prepared
project without running the interactive host's build step.

## Display settings

An `open` with no options uses Fill, manual 100% and the project theme.
Each `configure` replaces the full display snapshot. The last example resets
all settings. An invalid configuration leaves the previous valid view intact.
While the build is running the host retains the latest valid options, size
and focus request independently of source revisions. Display changes produce
no source acknowledgement and preserve the component and inspector values.

| Field | Accepted values |
| --- | --- |
| `viewport` | `fill` with zero or omitted dimensions, or `fixed` with both dimensions |
| `width`, `height` inside options | 64–8192 logical DIP per fixed dimension |
| `zoomMode`, `zoomPercent` | `manual` at 25–400 percent or `fit` for a fixed viewport |
| `theme` | `project`, `light` or `dark` on the component scope |
| `shellTheme` | `system` (default), `light`, `dark` or `highContrast` on the canvas and inspector |
| `canvasDots` | `true` or `false` (default). High contrast always hides dots |

Supply a positive `displayRevision` on `open` and increase it for each new
configuration to receive measurements. Omitting the field disables measurements
for that snapshot. The host reports the actual arranged scale as a ratio,
including changes caused by resizing the inspector. For example, a 1280 × 720
viewport fitted inside a 640 × 480 canvas yields the following notification.

```json
{"kind":"displayMetrics","displayRevision":4,"effectiveZoom":0.5}
```

Measurements may arrive before or after `ready`. Use them only for the current
process and display revision. They have no effect on source status or errors.
The client exposes the current snapshot ID through `PreviewClient.DisplayRevision`.
For Fit, calculate the next manual step from the last matching scale. Keep
manual percentages available while waiting for a measurement.

Top-level dimensions in `open` and `resize` remain physical HWND pixels.
Only the canvas scales. The inspector and scroll bars keep their native size.
Ship the matching client and host together. Keep permissions, layout,
debounce and ownership decisions in the editor adapter.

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
the Parameters and State tabs belong to that instance. Enter or the checkmark
applies a text edit. Esc restores the latest model value. Reset acts on
one row or the selected group. Replacing the component resets its values.
The host detaches old controls and requests assembly unloading.
Avalonia can retain registered property IDs until the process ends.
