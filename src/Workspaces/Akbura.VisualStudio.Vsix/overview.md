# Akbura Visual Studio Extension

Language support for `.akbura` and `.akcss` files in Visual Studio.

Expression bindings (`${x.bind ...}`) use shared Workspaces and Roslyn-projected
C# completion, hover, navigation, classification and diagnostics. The built-in
prefix has a separate completion item and retains safe `${...}` commit boundaries.
Syntactic highlighting and prefix completion work before project loading; C#
semantic features need a loaded project. Shared references/rename semantics are
also available through LSP; a native Visual Studio Rename UI adapter is not yet
implemented. Native snapshot translation, pairing and Undo must be verified in
an experimental Visual Studio instance in addition to component-level tests.

## Features

- syntax highlighting and classification;
- completion and completion commit behavior;
- diagnostics and suggested actions;
- native **Akbura Component** item template for Add New Item and Quick Add;
- interactive Avalonia preview with editors for simple parameters and state;
- quick info and navigation;
- outlining and smart indentation;
- syntax-aware automatic pairing and markup editing.

## Requirements

- Visual Studio 2026 version 18.9 or later (Roslyn 5.9 or later);
- Community, Professional, or Enterprise edition;
- 64-bit Visual Studio.

Visual Studio 2022 is not supported: it supplies Roslyn 4.14, while Akbura
requires host Roslyn 5.9. The manifest targets the stable VSSDK API 17.14 for
Marketplace compatibility; its separate CoreEditor prerequisite still requires
Visual Studio 2026 18.9 or later.

The extension keeps its stable VSIX identity so installed copies receive future
updates from the same Marketplace listing.

## Preview a component

Install the .NET 10 SDK and open an `.akbura` component included in
`AdditionalFiles` in a loaded C# project. The preview appears inside the
editor. For a linked file, verify the project path or select the owner under
**More → Project context**. GlobalUsings, style files and Peek are excluded.

**Preview builds and runs project code with your permissions.** Only allow
projects you trust. **Run once** starts a single session. **Enable for this
project** also allows automatic startup for visible components in this solution.
Choose **Code only** to keep editing without running the project. Under **More**,
turn off automatic startup or choose **Revoke project permission** to stop
previews for the project and require consent again.

The first build uses the saved Debug project. Keep typing during startup.
The preview tracks unsaved changes to the selected component and keeps the
last working view when an edit fails. Open **Details** to inspect the error.
Correct the buffer to resume. If the initial build fails, fix the saved
project and choose **Retry**. Save edits to other files and choose
**Restart** to pick them up. At smaller widths, look under **More** for
commands that no longer fit the toolbar. **Stop** prevents automatic restart
for the current view. Return from the component to the editor with **F6**.

- **Layout** chooses Auto, Right or Bottom. Drag the divider or focus it
  and use the arrow keys. Double-click or press Home to reset the split.
  Restore a hidden panel with **Preview** or `View.ToggleAkburaPreview`.
- Choose **Fill**, a device size or **Custom** (64–8192 DIP on each axis).
  Press Enter to apply a custom size or Esc to cancel. **Fit** scales a fixed
  viewport to the available canvas. Hover over the zoom value to see the
  measured percentage. The plus and minus buttons step from that scale.
  Manual zoom ranges from 25% to 400%.
- **Theme** changes the component alone. **Project** restores its theme.
  **More → Canvas dots** toggles the background grid. High Contrast disables
  the grid. The inspector follows the IDE appearance independently.
- Select **Parameters** or **State** to open the corresponding group.
  Confirm text and numbers with Enter or the check mark. Esc discards the
  draft and shows the latest value. Switches and lists apply immediately.
  Reset a single row or use the header action for the selected group.
  Display changes preserve the instance. Successful source edits replace it.
- **Queued** means another preview is building the same project. Cancel the
  request to leave the queue. If both slots are in use, stop a preview first.
  On an edit error, **Last successful preview** marks the retained frame.
  Use **Details** or **Copy** for the full diagnostic.
- **Use current view as default** affects new documents. **Reset view settings**
  clears the current override. View preferences and project permissions are
  stored separately under `%LOCALAPPDATA%\Akbura\Preview\v1`.

Use **View → Other Windows → Akbura Preview** and **Pin file** to keep a
component visible while editing another file. **Show preview here** transfers
ownership by starting a new session. Two previews can run at once. Builds of
the same project are queued. Hidden tabs can stay warm for up to 30 seconds
while their native parent window exists and a slot is available.

## What's new in 12.0.4.21

- Added inline Live Preview for Akbura components in Visual Studio.
- Added viewport sizing, zoom, theme controls, and editors for component parameters and state.
- Kept the last successful render visible while correcting a source error.

## What's new in 12.0.4.20

- Added AKCSS editing support for control themes, control templates, mixins, template bindings, and native Avalonia selectors.
- Added context-aware completion, signature help for mixin calls, and navigation to themes and named template parts.

## What's new in 12.0.4.19

- Open Akbura documents now refresh semantic diagnostics automatically when their project or a referenced project changes, including during project initialization and dependency restoration.
- Preserved unsaved Akbura, AKCSS, and resource text when synchronizing project context.
- Prevented obsolete background analysis from replacing current editor diagnostics and Error List entries.

## What's new in 12.0.4.18

- Corrected the Marketplace API target while preserving the Visual Studio 2026 host requirement.

## What's new in 12.0.4.17

- Reduced compiler and shared workspace allocations through pooling, symbol and metadata caches, and streaming symbol names.
- Updated Roslyn to 5.9.0 and preserved event-hook completion for incomplete lambdas.
- Requires Visual Studio 2026 version 18.9 or later.

## What's new in 12.0.4.6

- Added completion for state hooks and improved declaration-name completion.
- Preserved valid completion candidates while semantic snapshots update.
- Fixed markup type discovery and sibling project-reference resolution.
- Added support for non-generic collection parameter sources.
- Fixed automatic closing of braces when an opening brace is typed on a new line.

## What's new in 12.0.4.5

- Stabilized `${Binding ...}` completion while semantic snapshots lag behind typing.
- Prevented `$if` and `$foreach` suggestions from appearing inside binding extensions.
- Rejects stale completion commits after the editor snapshot changes.

## What's new in 12.0.4.3

- Added editor support for reactive $foreach markup.
- Added $foreach syntax classification and highlighting.
- Improved language services for foreach variables, @index, navigation, rename, completion, and formatting.
- Included the latest workspace and parser fixes.
## What's new in 12.0.4.2

- Fixed incremental parsing while typing utilities such as `w-30`, so completed values no longer retain a stale `Identifier expected` diagnostic.
- Added regression coverage for utility prefixes, numeric continuations, replacements, and deletions.

## What's new in 12.0.4.1

- Added the native **Akbura Component** item template for Add New Item and Quick Add.

## What's new in 12.0.4

- Aligned the extension version with Akbura and Avalonia.
- Added Akbura artwork to the Marketplace listing and Extension Manager.
