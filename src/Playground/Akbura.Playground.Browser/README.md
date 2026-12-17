# Browser Playground

The browser Playground uses Monaco for editing and the existing C# Akbura
language services for analysis, completion, and compilation. Avalonia renders
only the live preview. The desktop Playground and the reusable AvaloniaEdit
integration are separate hosts.

## Execution model

```mermaid
flowchart TD
    Editor["HTML UI and Monaco"] -->|"Versioned requests"| Worker["Module worker"]
    Worker -->|"JSExport"| Services[".NET WASM: Akbura.Workspaces and PreviewCompiler"]
    Services -->|"Diagnostics, completions, emitted assembly"| Editor
    Editor -->|"JSExport: ShowPreview"| Preview["Main-thread .NET WASM: Avalonia preview"]
    Preview -->|"JSImport: ready notification"| Editor
```

The worker creates its own runtime with `dotnet.create()` and obtains
`WorkspaceBridge.Dispatch` through `getAssemblyExports`. It does not run `Main`,
start Avalonia, or access the DOM. The page starts the preview runtime and runs
`Main`, which attaches an Avalonia view to `#preview`.

Both runtimes load the same published framework assets, but have separate managed
heaps and static state. Sharing a download does not share an `AkburaWorkspace`.
The worker owns all compiler references, source snapshots, and language services.
The page receives plain data and the emitted preview assembly. This keeps
compiler work off the thread that handles Monaco input and layout.

The page starts the preview runtime after the worker returns its initialization
response. This avoids overlapping boot downloads for the same framework assets;
Monaco becomes usable independently of preview startup.

`WasmEnableThreads` is disabled: this design uses a JavaScript module worker,
without shared WASM memory, `SharedArrayBuffer`, or a cross-origin isolation
service worker. The page removes only the previous Playground isolation worker
when upgrading an existing deployment.

Browser compiler instances also disable Roslyn's `ConcurrentBuild`. Its parallel
compiler paths synchronously wait for .NET tasks, which a single-threaded WASM
runtime cannot support. The module worker still isolates this compilation from
the editor; desktop compiler instances retain their existing concurrency setting.

## Build and run

Use the SDK selected by the repository's `global.json`, the `wasm-tools`
workload, and Node.js 22 or newer:

```sh
dotnet workload install wasm-tools
dotnet run --project src/Playground/Akbura.Playground.Browser/Akbura.Playground.Browser.csproj
```

The browser project's MSBuild targets restore the pinned npm lockfile and build
the frontend before collecting static assets. The generated `wwwroot/editor/`
directory and `node_modules/` are ignored by Git. Monaco and its worker are
bundled locally as ESM; the running Playground does not request a CDN loader.

For a frontend-only rebuild:

```sh
npm ci --prefix src/Playground/Akbura.Playground.Browser
npm run build --prefix src/Playground/Akbura.Playground.Browser
```

Publish and validate a static deployment:

```sh
dotnet publish src/Playground/Akbura.Playground.Browser/Akbura.Playground.Browser.csproj \
  --configuration Release --output artifacts/playground
node eng/Prepare-PlaygroundSite.mjs artifacts/playground/wwwroot
```

URLs are relative to the Playground directory. The bundle supports hosting at
the domain root or a repository path such as `/Akbura/Playground/`. The deployment
validator requires both editor workers and rejects AvaloniaEdit assemblies in
the browser output.

## Language-service boundary

`WorkspaceBridge.Dispatch` accepts a JSON string and returns `Task<string>`.
`[JSExport]` exposes that method to JavaScript; `[JSImport]` provides the opposite
direction for the preview-ready callback. The bridge does not marshal Roslyn
objects or ASTs.

The worker protocol supports these methods:

| Method | Purpose |
| --- | --- |
| `initialize` | Return examples, source files, model versions, and project versions. |
| `change` | Apply validated incremental UTF-16 edits or resynchronize a document. |
| `complete` | Return native Akbura/AKCSS and projected C# completion edits. |
| `resolveCompletion` | Lazily retrieve completion documentation. |
| `hover` | Retrieve native or projected C# quick information. |
| `analyze` | Return diagnostics and semantic classifications. |
| `diagnostics`, `classify` | Request those analysis results separately. |
| `compile` | Compile all files in an example and return its preview assembly. |
| `dispose` | Release the managed session. |

The main thread keeps one Monaco model per file, including its undo history.
Switching files preserves model contents and editor view state. Each example is
a separate workspace project; its AKCSS modules and components are synchronized
together before analysis.

### Synchronization and stale results

Offsets and lengths are UTF-16 code units in both JavaScript strings and Roslyn
`SourceText`. A change batch addresses one acknowledged base version. The bridge
validates the whole batch before replacing the immutable text snapshot.

While the worker is busy, the client coalesces edits against the last acknowledged
text instead of queuing every old keystroke. A version mismatch requests a full
snapshot. A repeated full snapshot at the same version succeeds only when its
contents match, so a lost response can be retried without changing history.

If the language worker stops or a request times out, choose **Restart workspace**.
The page starts a fresh worker and keeps the Monaco models, selections, undo
history, and preview runtime. You can keep editing while disconnected. Each
example synchronizes its latest text before its next request, including edits
to sibling stylesheets. If the server now supplies different example files,
copy the current edits before reloading. Reloading the page discards local edits.

Every document service response carries a URI, model version, and project
version. The client checks them, the current local edit epoch, and model lifetime
before applying a result. A change to a sibling `.akcss` file therefore also
invalidates pending component diagnostics and completion results. Compilation
uses the example's project version, including all its source files.

The request queue serializes managed dispatch, prioritizes document synchronization
and completion, and replaces obsolete queued background work. Monaco cancellation
removes pending work and prevents late results from reaching the editor. A
synchronous C# operation already executing in the worker cannot process a
`postMessage` cancellation until it returns; cancellation is not preemption.

### Completion edits

Completion uses Workspaces' replacement ranges, insertion text, additional
namespace imports, and caret positions. Strings are escaped before conversion
to Monaco snippets. Documentation remains lazy.

Monaco does not allow `resolveCompletionItem` to change the primary insertion
range or text. Projected C# completion therefore requests canonical changes while
the existing Roslyn projection session is alive. The opt-in
`IncludeCanonicalChanges` flag leaves existing workspace consumers on their
previous lazy behavior. No C# parser or semantic completion engine is duplicated
in JavaScript; the local tokenizer supplies immediate lexical highlighting while
semantic results arrive from C#.

## Compiler references and preview

MSBuild embeds the resolved reference assemblies as real PE images under
`PlaygroundReferences.*`. The worker reads this prepared metadata once. It does
not discover assembly locations, run MSBuild in the browser, or reinterpret
WebCIL `.wasm` files as ordinary DLLs.

`PreviewCompiler` remains the shared compiler used by the desktop host. A
successful browser compilation sends the emitted managed assembly and component
type name to `PreviewBridge.ShowPreview`. That bridge constructs and attaches
the control on the UI thread. Compilation errors keep the last successful
preview visible. Repeated runs reuse the current successful assembly for each
example and construct a fresh control. An edit to any file in the example
invalidates that assembly. New browser compilations use unique assembly names
so a restarted worker cannot collide with assemblies already loaded by the page.

The application uses the .NET WASM runtime with managed assemblies; it does not
AOT-compile every edit into a new WASM module. `PublishTrimmed` and
`RunAOTCompilation` remain disabled to support runtime compilation, reflection,
and loading generated preview assemblies.

Two runtimes consume more memory than a single runtime. In addition, browser Mono
retains loaded preview assemblies until the page is reloaded, as in the previous
Playground. Input responsiveness, completion latency, initial load, and retained
memory should be measured separately; replacing the editor is not a claim of
lower total memory use.

Roslyn's current persistent-storage configuration calls `Process.GetCurrentProcess`,
which is unsupported in browser WASM and can log `PlatformNotSupportedException`
during completion. This host does not provide a persistent Roslyn disk cache.
The browser smoke checks actual completion results and canonical namespace imports
so a successful runtime startup alone is not treated as sufficient validation.

## Verification

```sh
npm test --prefix src/Playground/Akbura.Playground.Browser
node --test eng/PlaygroundDeployment.test.mjs
dotnet test src/Playground/Akbura.Playground.Browser.UnitTests/Akbura.Playground.Browser.UnitTests.csproj
npx --prefix src/Playground/Akbura.Playground.Browser playwright install chromium
node eng/PlaygroundBrowserSmoke.mjs artifacts/playground/wwwroot
```

The automated checks cover protocol synchronization, stale responses, queue
ordering, cancellation, completion edit mapping, and deployment assets. The
Playwright smoke runs the actual published WASM bundle, checks native and embedded
C# completion in the worker, compiles the Counter and control-theme examples,
and exercises Monaco input and preview updates at both the domain root and a
repository subpath. It also accepts a C# import in Monaco, checks the caret and undo,
recovers from a compilation error, and simulates a worker failure followed by a
real worker restart with unsaved edits. The test requires an installed Chromium.
Set `PLAYWRIGHT_CHROMIUM_EXECUTABLE` to use an existing executable.

## References

- [Microsoft: .NET on Web Workers](https://learn.microsoft.com/aspnet/core/client-side/dotnet-on-webworkers?view=aspnetcore-10.0)
- [Microsoft: JavaScript import/export interop](https://learn.microsoft.com/aspnet/core/client-side/dotnet-interop/?view=aspnetcore-10.0)
- [Monaco integration and public API](https://github.com/microsoft/monaco-editor/blob/main/README.md)
