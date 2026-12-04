# EML Viewer

A small, fast desktop viewer for `.eml` email files, built with .NET 10 MAUI for **macOS** (Mac Catalyst) and **Windows**.

Open a saved message and read it as HTML, plain text or raw source. Untrusted HTML is sanitized, every link shows its
real target, and attachments can be saved with one click.

![.NET 10](https://img.shields.io/badge/.NET-10-512BD4)
![Platforms](https://img.shields.io/badge/platforms-macOS%20%7C%20Windows-lightgrey)

## Features

- **Open files your way.** Use the Open button, <kbd>⌘O</kbd> / <kbd>Ctrl+O</kbd>, or drag and drop a file onto the
  window. On macOS you can also drag a message straight out of Mail. The Open dialog starts in the folder you last
  opened a file from.
- **Recent files.** The app keeps the last 20 messages that opened successfully. Invalid files are never added.
  Right-click a row to copy its path or remove it.
- **Three views.** Switch with <kbd>⌘1</kbd>–<kbd>⌘3</kbd> / <kbd>Ctrl+1</kbd>–<kbd>Ctrl+3</kbd>:
  - **HTML**: the sanitized message body.
  - **Text**: the plain-text part. For HTML-only messages the HTML is converted, and every link target stays
    visible (`Click here <https://…>`).
  - **Source**: the raw message, with all headers and MIME parts.
- **Links you can trust.** Links are highlighted in the HTML and Text views, and clicking one opens it in your default
  browser. Hover over a link to see a **Copy / Open** chip with its real target. The **Links panel**
  (<kbd>⌘L</kbd> / <kbd>Ctrl+L</kbd>) lists every link in the current view, with Copy, Open and Copy all.
- **Attachments.** Attachments appear as chips under the headers, each with Save…. Attached messages
  (`message/rfc822`) and the contents of Outlook `winmail.dat` files are included.
- **Light and dark mode** follow the system setting.

## Getting started

### Requirements

- [.NET 10 SDK](https://dotnet.microsoft.com/download) with the MAUI workload:
  ```bash
  dotnet workload install maui
  ```
- **macOS:** Xcode.
- **Windows:** Windows 10 version 1809 (build 17763) or later.

The app project builds only the target for the OS you're on, so a Mac doesn't need the Windows workload and Windows
doesn't need the Mac one.

### Build and run

```bash
git clone git@github.com:ericspencerlp/MacOsEmlViewer.git
cd MacOsEmlViewer

# macOS
dotnet build src/MyEmlViewer -t:Run -f net10.0-maccatalyst

# Windows (unpackaged, so it runs straight from the build output)
dotnet build src/MyEmlViewer -t:Run -f net10.0-windows10.0.19041.0
```

You can also open `MyEmlViewer.slnx` in Rider or Visual Studio.

### Publish a standalone Mac app

```bash
dotnet publish src/MyEmlViewer -f net10.0-maccatalyst -c Release -p:CreatePackage=false -o ./publish
```

The project copies the built `MyEmlViewer.app` into the publish folder. You can then move it to `/Applications`.

### Run the tests

The Core library has no UI dependencies, and its NUnit tests run on any OS:

```bash
dotnet test tests/MyEmlViewer.Core.Tests
```

### Sample messages

`samples/` holds messages for manual testing:

| File | What it covers |
| --- | --- |
| `digest-html-and-text.eml` | HTML and text parts, an inline image and a PDF attachment |
| `plain-text-only.eml` | A plain-text-only message |
| `html-only-receipt.eml` | An HTML-only message (Text view converts it) |
| `forward-with-attachments.eml` | Attachments, including an attached message |
| `not-an-email.eml` | A non-email file that the app should reject |

## Project layout

```
src/MyEmlViewer.Core/         net10.0 class library: no UI, fully unit-tested
  EmlDocument.cs              parsing (MimeKitLite), attachments, inline cid: parts, validity check
  Rendering/                  HtmlBodyProcessor (sanitize + linkify), HtmlToPlainText, UrlFinder,
                              ViewRenderer + PageTemplate (the page the WebView shows)
  Navigation/                 NavigationPolicy: what each WebView navigation is allowed to do
  History/                    AppStateStore: recent files, last folder, preferred view (JSON)
src/MyEmlViewer/              the MAUI app
  MainPage.xaml(.cs)          the single window; ViewModels/MainViewModel.cs holds the state
  Services/                   IFileDialogService, AppPaths
  Platforms/Windows/          COM file dialogs, drop reading, WebView2 setup, Ctrl shortcuts
  Platforms/MacCatalyst/      UIDocumentPicker dialogs, drop reading, WKWebView setup
tests/MyEmlViewer.Core.Tests/ NUnit tests for the Core library
samples/                      sample .eml files
```

## Design notes

### Dependencies

The only package is **[MimeKitLite](https://github.com/jstedfast/MimeKit)** (MIT). It is MimeKit without the
S/MIME and PGP stack and its BouncyCastle dependency. MIME parsing is where writing it ourselves would cost the most:
transfer encodings, charsets, RFC 2047/2231 headers and TNEF. MimeKitLite also provides the HTML tokenizer the
sanitizer uses.

There's no MVVM toolkit or CommunityToolkit. The app needs only one small `INotifyPropertyChanged` base and MAUI's own
`Command`.

### Showing untrusted HTML safely

Nothing in a message can navigate on its own: every navigation in the body WebView either opens the system browser
or is blocked. There are two layers of protection:

1. `HtmlBodyProcessor` removes scripts, frames, plug-ins, forms, `<meta>`/`<base>`, `on*` handlers, `javascript:`
   URLs and `target`/`ping` attributes. It also rewrites `//host` and `\\host` references to `https://`.
2. The page carries a Content-Security-Policy that allows only our own nonce'd script, which runs the hover chip.

Remote images and styles still load, as in a normal mail client.

### How links reach the app

Clicking a link starts a WebView navigation. `MainPage` cancels it and hands the URL to `Launcher`. The hover chip
asks the app to copy or open a link by navigating to `emlviewer://copy?u=…`, which the app also cancels and handles.
This works the same way with WebView2 and WKWebView, and needs no JavaScript bridge.

### Windows specifics

- MAUI shows `HtmlWebViewSource` through WebView2's `NavigateToString`, which is limited to 2 MB. Embedded inline
  images easily push a page past that limit. So each page is written to a per-process cache folder and served from
  `http://emlviewer.example/`, a WebView2 virtual host mapped to that folder.
- WinRT's `FileOpenPicker` can't start in an arbitrary folder, so the Open and Save dialogs call the shell's
  `IFileOpenDialog`/`IFileSaveDialog` (`SetFolder`) through COM interop. That needs built-in COM, so don't turn on
  trimming or NativeAOT without revisiting it.
- WebView2 handles a file dropped straight onto the message body and tries to navigate to it. The navigation policy
  turns that into "open this .eml".

### macOS specifics

- **App Sandbox is off** (`Platforms/MacCatalyst/Entitlements.plist`). A sandboxed app can reopen a file in a later
  session only through a security-scoped bookmark, so the Recent list and the remembered folder wouldn't work as
  plain paths. The sandbox is required only for the Mac App Store.
- Because the app isn't sandboxed, its state lives in `~/Library/Application Support/com.myemlviewer.app/`. The
  `Info.plist` usage strings explain the macOS prompt that appears the first time a Recent file is reopened from
  Documents, Downloads or Desktop.
- WKWebView's own drop handling is removed, so files dropped on the body reach the window's drop handler. Messages
  dragged out of Mail have no file on disk, so they are copied into the app's folder. That way they can appear under
  Recent.
