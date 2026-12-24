---
name: awaui-desktop-client
description: The Avalonia desktop client is being replaced by src/Astra.Desktop.AwA (AwAUI + AwA.Arc); decisions and framework traps
type: project
updated: 2026-12-24
source: session
evidence: src/Astra.Desktop.AwA, tests/Astra.Desktop.AwA.UiTests, AGENTS.md linked update 39
---
The user asked for the Avalonia client to be moved to AwAUI with every feature kept. The port lives beside the old client until it has
proved itself: on 2026-12-24 the user chose to ship it in preview releases while stable ones keep `src/Astra.Desktop`. Same assembly name, so packaging, updates and `~/.astra` files do not change at the switch.

Traps that cost time:
- `UIRoot`, `State<T>` and friends come from `AwAUI.UI`, which also has a `Query<T>` / `QueryClient` / `Navigator`: import single types (`GlobalUsings.cs`).
- Two delegates of the same method and target compare equal, so a child given one does not rebuild with its parent: read queries in the parent.
- Siblings that appear and disappear need a `Key`, else the next one inherits the instance (and an Arc button morphs its label).
- A tooltip wraps its target in an inline box: full-width or truncating targets need a flex parent.
- `GetScrollContainer()` answers with the nearest clipping ancestor, `overflow-hidden` cards included.
- `(decimal)someDouble` is exact on .NET 11 (0.6 becomes 0.59999…): convert through the text.
- `UiThread.After` runs on real time, not on the test clock.
- macOS ends the process without unwinding (`terminate:`): clean-up hangs on `MacAppHooks`, not on a `finally`.
- All text is selectable by default: `Styles/app.css` turns that off at the root, so text the user may copy needs `Ui.Selectable` or `select-text`.
- Child views mount before their parent's `Attached` runs: `ShellView` draws nothing until its services exist.
- macOS stops the frame clock of a fully covered window: its content (and the accessibility tree) stays old until it shows again. Before calling
  a real-window check a failure, look whether the window was covered; `nohup … &` from zsh also starts the app at low priority.

**Why:** requested by the user on 2026-12-23; the framework is young and most of the above is not in its documentation.
**How to apply:** a page change goes into both clients until `src/Astra.Desktop` is removed.
