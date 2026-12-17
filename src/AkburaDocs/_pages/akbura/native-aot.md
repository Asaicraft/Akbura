---
title: Native AOT
summary: Publish an Akbura application with .NET Native AOT.
---

Native AOT support starts with Akbura `12.0.4-beta.7.3`. Update the app and all
component libraries to the same Akbura version and rebuild them together.

## Publish a Windows x64 app

Enable Native AOT in the executable project's `.csproj` file.

```xml
<PropertyGroup>
    <PublishAot>true</PublishAot>
</PropertyGroup>
```

With the .NET 10 SDK and the Visual Studio **Desktop development with C++**
workload installed, publish the app and run it from the publish folder.

```bash
dotnet publish MyApp.csproj -c Release -r win-x64
```

The native toolchain depends on the target platform. See the
[.NET Native AOT prerequisites](https://learn.microsoft.com/en-us/dotnet/core/deploying/native-aot/#prerequisites).

## Bindings and resources

- Use `x.bind` or a compiled binding with `x.DataType` so the compiler can see
  the members the binding references.
- Supply resources in the target property type. In trimmed builds, resource
  hooks support converting `Color` to a brush and use the supplied fallback
  when a resource is incompatible.
- Custom converters discovered by reflection require an untrimmed build.
  Review trim and AOT warnings from your application and its dependencies.
- Use Debug builds for Hot Reload and the developer diagnostics window.

The release was verified on Windows x64 with generated Akbura components,
reactive bindings, AKCSS rules, resources, and events.
