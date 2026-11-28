# UnoWebGPU

A sample [Uno Platform](https://platform.uno) calculator app with an animated aurora background drawn by a **WGSL shader through WebGPU**. It runs from one codebase on WebAssembly, desktop (Windows/macOS/Linux), Android and iOS.

## What's inside

- **Calculator.** A Material-styled calculator built with MVVM. The logic is an immutable `Calculator` record, so every key press returns a new state.
- **WebGPU shader background.** `ShaderBackdrop` derives from `WebGpuCanvasElement` and renders every frame with a WGSL vertex and fragment shader. Three warped color blobs drift like an aurora, with a soft vignette and light grain to avoid banding.
- **Light and dark themes.** The theme toggle updates the app's Material theme and also passes a `dark` uniform to the shader, so the aurora changes palette to match.
- **WebGPU first, Skia fallback.** Each platform head asks for the WebGPU graphics backend and falls back to Skia where WebGPU can't start, such as browsers without WebGPU support. In that case the background draws nothing and the plain page background shows through.

## How the shader works

The vertex shader draws one oversized triangle that covers the whole render target, so no vertex buffer is needed. The fragment shader reads a small uniform buffer each frame:

```wgsl
struct Uniforms {
    time: f32,
    dark: f32,
    resolution: vec2f,
};
```

`RenderOverride` writes the uniforms, records one render pass, submits it and calls `Invalidate()` to request the next frame. The WebGPU calls go through [Silk.NET.WebGPU](https://github.com/dotnet/Silk.NET), which is why the project enables `AllowUnsafeBlocks`.

The code is in [`SimpleCalculator/SimpleCalculator/ShaderBackdrop.cs`](SimpleCalculator/SimpleCalculator/ShaderBackdrop.cs).

## Project layout

```
SimpleCalculator/
├── SimpleCalculator.sln
├── global.json                     # Uno.Sdk version
└── SimpleCalculator/
    ├── ShaderBackdrop.cs           # WebGPU canvas + WGSL shader
    ├── Calculator.cs               # Immutable calculator logic
    ├── MainViewModel.cs            # MVVM view model, theme handling
    ├── MainPage.xaml               # UI: backdrop + display + keypad
    └── Platforms/                  # Per-platform heads (graphics backend setup)
```

## Getting started

Prerequisites: the [.NET 10 SDK](https://dotnet.microsoft.com/download) and the Uno Platform tooling. Run [`uno-check`](https://platform.uno/docs/articles/external/uno.check/doc/using-uno-check.html) to set up your environment.

```bash
cd SimpleCalculator

# Desktop
dotnet run -f net10.0-desktop --project SimpleCalculator

# WebAssembly (use a WebGPU-capable browser, such as a recent Chrome or Edge)
dotnet run -f net10.0-browserwasm --project SimpleCalculator
```

You can also open `SimpleCalculator/SimpleCalculator.sln` in Visual Studio, VS Code or Rider and choose a target framework.

## Built with

- [Uno Platform](https://platform.uno) (Uno.Sdk 7.0) with the `WebGpu`, `Skia`, `Material`, `Toolkit`, `Mvvm` and `ThemeService` features
- [Silk.NET.WebGPU](https://github.com/dotnet/Silk.NET)
- [WGSL](https://www.w3.org/TR/WGSL/), the WebGPU Shading Language
