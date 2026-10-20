# Startup diagnostics / диагностика запуска

This revision changes only startup diagnostics and SDK roll-forward. No API routes or UI/domain logic was changed.

1. Extract the archive into a separate folder or replace the existing client files.
2. Launch `Run.cmd` by double-click. The console now remains visible after the process exits, including on build/restore failure.
3. If a .NET 10 SDK isn't available, the console reports the installed versions. `global.json` now permits SDK 10.0.100 and later stable 10.0 feature bands.
4. If managed application startup throws, the full exception (`exception.ToString()`) is appended to `%LOCALAPPDATA%\RobloxTrends\logs\desktop-startup.log` and the error dialog shows the file path.
5. If no error dialog appears, capture the entire visible console output. `Build.cmd` likewise no longer disappears automatically.

Note: .NET Framework/.NET Desktop Runtime errors that occur before managed `Main` starts cannot be recorded by `Program.cs`; they remain in the console (or Windows event logs if started directly as an exe).
