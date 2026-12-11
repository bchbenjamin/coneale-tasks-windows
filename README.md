# Coneale Tasks for Windows

Native C# / WinUI 3 desktop client for the self-hosted Coneale Tasks workspace. Uses Windows App SDK 2.7.2 (stable, released December 8, 2026), .NET 10, Fluent controls, Mica where available, system theme and native entrance transitions. No WebView.

The initial implementation has a desktop sidebar, task board, contextual details pane, search, labels, create/edit/delete/complete, AI completion review, original evidence and source mute, manual message sync, automatic task refresh, and synchronization and task-memory settings. It uses HTTPS with a separate Windows device grant; credentials are encrypted to the current Windows user using Windows data protection.

## Pair
In the web workspace, Settings → Connected assistants → Android & Windows devices, select Windows, create a device key and enter the displayed workspace URL and key. A backend supporting Windows grants is required. The app does not store an AI provider key.

## Build
Visual Studio with Windows application development tools and .NET 10, or the Windows CI workflow. Run `msbuild Coneale.Tasks.csproj /restore /p:Configuration=Release /p:Platform=x64 /p:RuntimeIdentifier=win-x64`. CI builds x64 and ARM64. Artifacts are unsigned unpackaged development builds until installer/signing and Windows runtime acceptance are completed.

## Remaining acceptance
Actual Windows visual and accessibility testing, notification/reminder delivery, recurrence editing, complete settings parity, signed installer and release acceptance are not yet complete. Existing task reminder/subtask fields are preserved on edits, but not edited by this initial desktop UI.

[Server](https://github.com/bchbenjamin/coneale-tasks) · [Documentation](https://tasks.coneale.bchbenjamin.in/docs/)
