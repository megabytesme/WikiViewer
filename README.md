| <h1>WikiViewer</h1> | <img src="WikiViewer.Uwp/Assets/Square44x44Logo.targetsize-256.png" width="60" height="60" alt="WikiViewer icon"> |
| --- | --- |

**WikiViewer** is an unofficial, third-party UWP client for browsing any MediaWiki-powered site on Windows, from Wikipedia to Fandom and custom wikis.

Made by [MegaBytesMe](https://github.com/megabytesme).

<img width="2366" height="1383" alt="Desktop - Home Page" src="https://github.com/user-attachments/assets/6f8ea6f7-e705-4044-a132-2cbfa1eb2495" />

## Download

<a href="https://apps.microsoft.com/detail/9NXGG8M4XF48"><img src="https://get.microsoft.com/images/en-us%20dark.svg" width="200"/></a>

## Features

* **Universal Wiki Support:** Add any MediaWiki site by URL with automatic path (`/w/`, `/wiki/`) and connection detection.
* **Three Viewer Modes:** Switch between **WikiText** (native XAML controls), **WebView** (custom app-themed HTML), and **WebView - Classic** (unstyled HTML with minimal bar spacing). Your choice persists across sessions.
* **Windows Themes:** Choose **Automatic**, **Windows 10** (standard UWP, black dark mode), **Windows 10 (Fluent)** (square UWP with Acrylic), or **Windows 11 (Sun Valley)** (WinUI styling, Mica, expanders, and animated Settings icon). Capabilities are probed at runtime rather than by OS version numbers.
* **Offline Caching & Media:** Cache articles, stylesheets, images, audio, and video locally with background revision checks and print reflow support.
* **Accounts, Editing & Favourites:** Sign in to edit pages with live WikiText or Web preview, manage favourites, and sync with your wiki watchlist.
* **Live Tiles:** Configurable cycling tiles for configured wikis, signed-in usernames, saved favourites, and random articles.
* **Cloudflare & WikiFlareResolver:** Detects Cloudflare/403 protection during setup and reading, offering interactive WebView2 verification on Desktop or optional [WikiFlareResolver](https://github.com/megabytesme/WikiFlareResolver) proxy support with Windows Credential Locker storage.
* **MCP Companion:** On Desktop, `WikiViewer.Mcp` exposes configured wikis, favourites, and cached articles over stdio to compatible MCP clients.

## Settings & Usage

Basic settings are surfaced up front (**Manage Wikis**, **Appearance**, **Reading**, **Storage**, **Live Tiles**, and **About**), while power-user options live under **Advanced** (collapsed in expanders on Windows 11):

* **Custom CSS Theme:** Edit or reset the CSS used in **WebView** mode, and optionally show a live CSS refresh button on article pages.
* **Connection & Proxy:** Configure [WikiFlareResolver](https://github.com/megabytesme/WikiFlareResolver) (URL, username, password, HTTPS verification, or JSON import), default connection method, and download concurrency.
* **MCP Companion:** Copy the MCP server configuration for local desktop clients.

## Build Guide

### Prerequisites

* Windows 10/11 with Visual Studio 2022 or newer (**Universal Windows Platform development** workload, C++ build tools, and Windows SDK `10.0.26100.0`)
* [WikitextParser](https://github.com/megabytesme/WikitextParser/tree/netstandard1.4) (`0.2.0` package on the `netstandard1.4` branch)

### Building & Testing

1. Pack the parser fork into a local NuGet feed if not already cached:

```powershell
dotnet pack C:\path\to\WikitextParser\WikitextParser\WikitextParser.csproj -c Release -o C:\path\to\parser-feed
```

2. Open `WikiViewer.sln` in Visual Studio (set `WikiViewer.Package` as startup for Desktop with WebView2/MCP, or `WikiViewer.Uwp` for pure UWP / Windows 10 Mobile), or build from MSBuild:

```powershell
MSBuild "WikiViewer.Package\WikiViewer.Package.wapproj" /restore /m /p:Configuration=Release /p:Platform=x64 /p:RestoreAdditionalProjectSources=C:\path\to\parser-feed
```

3. Run the portable core unit tests:

```powershell
dotnet test WikiViewer.Tests/WikiViewer.Tests.csproj -c Release
```

## Architectural Overview

* **`WikiViewer.Core`:** .NET Standard 2.0 library for article/wikitext parsing, native layout models, caching, favourites, accounts, and connection detection.
* **`WikiViewer.Uwp`:** Pure UWP app (WinUI 2.7.3, `Windows.Universal` from build `15063`) with native XAML rendering, Live Tiles, printing, and classic WebView fallback.
* **`WikiViewer.Package`:** Desktop packaging project bundling `WikiViewer.Uwp` with the external Win32 `WikiViewer.WebView2Host` and `WikiViewer.Mcp` bridges.
* **`tools/WikiViewer.WebView2Host`:** Win32 C++ WebView2 host for Desktop rendering and interactive Cloudflare verification.
* **`tools/WikiViewer.Mcp`:** Win32 C++ MCP stdio server for local desktop integration.
* **`WikiViewer.Tests`:** Unit tests for `WikiViewer.Core`.

## Disclaimer

This is an unofficial, third-party client for browsing MediaWiki sites created by [MegaBytesMe](https://github.com/megabytesme) and is not affiliated with, endorsed, or sponsored by the operators of any wiki. All article data, content, and trademarks belong to their respective owners.

## Contributing

1. Fork the repository and create a feature branch.
2. Commit your changes and open a Pull Request.

## License

Licensed under CC BY-NC-SA 4.0 — see [LICENSE.md](LICENSE.md) for details.
