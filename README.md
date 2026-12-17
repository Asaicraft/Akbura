# Akbura

[![NuGet](https://img.shields.io/nuget/vpre/Akbura?logo=nuget&label=NuGet)](https://www.nuget.org/packages/Akbura)
[![Discord](https://img.shields.io/discord/1442893504085757984?color=8a2be2&label=discord)](https://discord.gg/zMj4MmJ9U5)
[![Telegram](https://raw.githubusercontent.com/Patrolavia/telegram-badge/master/chat.svg)](https://t.me/akburaui)
[![Documentation](https://img.shields.io/badge/documentation-Akbura-0ea5e9)](https://asaicraft.github.io/Akbura/)
[![Gallery](https://img.shields.io/badge/gallery-Akbura-22c55e)](https://asaicraft.github.io/Akbura/Gallery/)
[![Playground](https://img.shields.io/badge/playground-Akbura-7c3aed)](https://asaicraft.github.io/Akbura/Playground/)

Akbura is an experimental declarative UI language and compiler for .NET and Avalonia, with reactive state and typed styling through AKCSS.

The `Akbura` package includes BlackSilence, the production incremental compiler.

> [!WARNING]
> Akbura is under active development. Syntax and APIs may change.

## Getting started

Use .NET SDK 10.0.400 or later (Roslyn 5.9 or later).

Install the current Akbura templates from NuGet:

```bash
dotnet new install Akbura.Templates::12.0.4-beta.7.3
```

Create and run an Avalonia desktop application:

```bash
dotnet new akbura.app -n MyApp
cd MyApp
dotnet run
```

The template includes Akbura, AKCSS, Debug diagnostics, and optional dependency
injection. Use `--di Microsoft.Extensions.DependencyInjection` or
`--di Splat.Locator` when creating the project to select a DI provider.

To add Akbura to an existing Avalonia project instead, install the package and
create a component with the item template:

```bash
dotnet add package Akbura --version 12.0.4-beta.7.3
dotnet new akbura.component -n Counter --namespace MyApp.Components -o Components
```

For a component with a C# code-behind partial class, use
`dotnet new akbura.partial-component` instead.

Install the editor extension for the IDE you use:

- **VS Code:** install [Akbura Vs Code Extension](https://marketplace.visualstudio.com/items?itemName=asaicraft.akbura-language-server), or run `code --install-extension asaicraft.akbura-language-server`.
- **Visual Studio:** install [Akbura Visual Studio Extension](https://marketplace.visualstudio.com/items?itemName=asaicraft.akbura-visual-studio-extension) from the Marketplace or search for its name under **Extensions → Manage Extensions**.

The extensions provide language support for `.akbura` and `.akcss` files. The
NuGet package remains responsible for compiling those files as part of the
project build. See [Editor completion](https://asaicraft.github.io/Akbura/akbura/editor-completion)
for `x.DataType`, binding-path, resource-key, and library resource export support.

For a local MCP client, see [Akbura MCP setup and tool contracts](src/Workspaces/Akbura.Mcp/README.md).
For trusted projects, enable [component previews](src/Workspaces/Akbura.Mcp/README.md#akbura_preview_component)
with `--enable-preview` to inspect saved components as PNGs at different viewport sizes and themes.

## Live Preview in Visual Studio

Open an `.akbura` component and choose **Run once** for a project you trust. The preview updates as you edit. Use **Parameters** and **State** to try different values and interact with the rendered component. [Live Preview guide](https://asaicraft.github.io/Akbura/akbura/live-preview)

### Responsive sidebar state

![Purity UI Dashboard sidebar beside the Visual Studio editor, with layout state and width controls visible](https://raw.githubusercontent.com/Asaicraft/Akbura/master/src/AkburaDocs/wwwroot/img/live-preview/visual-studio-state.jpg)

https://github.com/user-attachments/assets/0ff5bd89-c0f4-4ec4-8569-392887ddb595

### Credit card parameters

![Purity UI Dashboard credit card beside the Visual Studio editor, with sample card parameters visible](https://raw.githubusercontent.com/Asaicraft/Akbura/master/src/AkburaDocs/wwwroot/img/live-preview/visual-studio-parameters.jpg)

https://github.com/user-attachments/assets/96c92dd2-abf2-4f2d-a563-67959bad7654

## First component

```csharp
using Avalonia.Controls;

namespace MyApp.Components;

inject ILogger<Counter> Logger;

state int count = 0;

useEffect(() =>
{
    Logger.LogInformation("Button width is {Width}", button.Width);
}, [count]);

<Button Click={() => count++} x.Name="button" w-10 h-4 p-3>
    Count is {count}
</Button>
```

For installation, language syntax, state, commands, hooks, and AKCSS, see the **[Akbura documentation](https://asaicraft.github.io/Akbura/)**.

## Native AOT

Akbura `12.0.4-beta.7.3` adds Native AOT support. See the [Native AOT guide](https://asaicraft.github.io/Akbura/akbura/native-aot).

Rebuild component libraries and the application with the same Akbura package
so they use matching runtime and source generator versions. Enable
`<PublishAot>true</PublishAot>` in the executable project and publish in Release.
On Windows x64, run

```sh
dotnet publish MyApp.csproj -c Release -r win-x64
```

Use typed bindings such as `x.bind` or provide `x.DataType` for compiled binding paths.
Keep diagnostics and Hot Reload in development builds. Supply resources with
the target property type. In trimmed builds, resource hooks can convert a
`Color` to a brush and use the supplied fallback for incompatible resources.
Custom converters discovered by reflection require an untrimmed build.
Review trim warnings from your application and its dependencies.

To verify a checkout with the .NET 10 SDK and the platform's native toolchain,
run `pwsh ./eng/Verify-AkburaNativeAot.ps1`. This publishes and runs a headless
Avalonia application that exercises events, reactive bindings, AKCSS, resources
and child collections. To test a local package, pass
`-PackageVersion <version> -PackageSource <feed-directory>`. Use
`-RuntimeFrameworkVersion <version>` to test a specific .NET patch.

## Links

- [Akbura on NuGet](https://www.nuget.org/packages/Akbura)
- [Akbura Templates on NuGet](https://www.nuget.org/packages/Akbura.Templates)
- [Akbura Vs Code Extension](https://marketplace.visualstudio.com/items?itemName=asaicraft.akbura-language-server)
- [Akbura Visual Studio Extension](https://marketplace.visualstudio.com/items?itemName=asaicraft.akbura-visual-studio-extension)
- [Akbura documentation](https://asaicraft.github.io/Akbura/)
- [Discord](https://discord.gg/zMj4MmJ9U5)
- [Telegram](https://t.me/akburaui)
- [License](https://github.com/Asaicraft/Akbura/blob/master/LICENSE.txt)


## SAST Tools

[PVS-Studio](https://pvs-studio.com/pvs-studio/?utm_source=website&utm_medium=github&utm_campaign=open_source) - static code analyzer for Enterprise (C, C++, C#, Go, and Java) and Web (JS and TS) development.
