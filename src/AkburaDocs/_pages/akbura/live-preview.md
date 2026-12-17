---
title: Live Preview in Visual Studio
summary: Render Akbura components and try parameter and state values while editing.
---

Install [Akbura Visual Studio Extension](https://marketplace.visualstudio.com/items?itemName=asaicraft.akbura-visual-studio-extension)
12.0.4.21 or later, Visual Studio 2026 18.9 or later, and the .NET 10 SDK.
Open an `.akbura` component included in a loaded project's `AdditionalFiles`.
Preview runs project code with your permissions. For a project you trust, choose
**Run once** or **Enable for this project** in the editor.

![Purity UI Dashboard credit card in Visual Studio Live Preview with the Parameters tab open](https://raw.githubusercontent.com/Asaicraft/Akbura/master/src/AkburaDocs/wwwroot/img/live-preview/visual-studio-parameters.jpg)

The first build uses saved project files. As you edit the active component,
Preview recompiles its unsaved text. If an edit fails to compile, the last
successful view stays visible and **Details** shows the error. Save changes to
other files and choose **Restart** to load them.

- Use **Layout** to put the preview to the right or below the editor. Drag
  the divider to resize it.
- Choose a viewport, adjust the zoom, or switch the preview theme in the toolbar.
- Open **Parameters** or **State** to change simple values. Confirm a text or
  number edit with Enter. Use the reset action to restore its default.
- Use **View → Other Windows → Akbura Preview** and **Pin file** to keep a
  preview visible while switching files.

![Purity UI Dashboard sidebar in Visual Studio Live Preview with the State tab open](https://raw.githubusercontent.com/Asaicraft/Akbura/master/src/AkburaDocs/wwwroot/img/live-preview/visual-studio-state.jpg)
