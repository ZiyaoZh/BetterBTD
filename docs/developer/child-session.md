# Desktop Clone

BetterBTD's desktop clone runs the primary application and BTD6 in a Windows Child Session. It is a session-isolation feature, not a background-input implementation.

## Runtime chain

The primary instance enables Child Sessions with `WTSEnableChildSessions`, then connects an embedded `MsRdpClient10` control to `localhost` with `ConnectToChildSession=true`. The RDP control is hosted by WPF through `WindowsFormsHost` and uses a 1920x1080 desktop with SmartSizing enabled by default.

After RDP login, the primary instance creates a temporary Task Scheduler task. `RunEx` with `TASK_RUN_USE_SESSION_ID` starts the second BetterBTD instance in the Child Session with:

```text
--instance child-session --root-session-id <primary-session-id> --child-session-pipe <pipe-name>
```

The child instance connects to the named pipe, launches BTD6 through the existing `GameLaunchService`, and starts the existing WGC capture service. Child-session input is forced to standard `SendInput` at runtime. Hardware input is disabled for the child role.

## Credentials, diagnostics, and window controls

- **Auto-login credentials (`ChildSessionCredentialStore`)**: Users on PIN / Windows Hello accounts can save their Windows account username and password into Windows Credential Manager (`BetterBTD/ChildSession`). Passwords are never written to BetterBTD config files. When RDP rejects a saved credential (`0x807`, `0xA07`, or logon failure `0xC000006D`), BetterBTD clears the stale credential automatically and notifies the user.
- **On-demand environment diagnostics & repair (`ChildSessionEnvironmentCheck` / `ChildSessionEnvironmentFixer`)**: Starting the clone does not block on preflight checks. Users can open the 10-item diagnostics window from the Start page, the clone window menu, or when a connection failure occurs. Checks cover `WTSEnableChildSessions`, `TermService` startup type and running state, `fDenyTSConnections` (local vs. Group Policy), Windows Hello reference value, third-party RDP patch hijacking (`ServiceDll` vs. native `termsrv.dll`), `ServiceDll` registry type, `TermService` key deviations, RDP patch scheduled task / `Run` persistence, and `sfc /verifyfile` on `termsrv.dll`. Supported fixes write backups under `%LocalAppData%\BetterBTD\Diagnostics\ChildSessionBackups` before modifying registry keys or tasks.
- **Watch mode**: Toggling Watch Mode calls `EnableWindow(..., false)` on the embedded RDP input window so local mouse/keyboard input cannot interrupt automation while observing the clone. The blocked state is re-applied after RDP login completion.
- **Window state persistence (`ChildSessionConfigStore`)**: Host-only clone UI preferences (normal/small window positions, topmost, SmartSizing vs. 1:1, 16:9 aspect-ratio lock via `WM_SIZING`, system shortcuts routing, audio mute, and watch mode) are stored in `%LocalAppData%\BetterBTD\child-session.json` by the primary instance only, keeping shared `appsettings.json` read-only while a child instance is active. Toggling audio mute or system shortcut routing while connected triggers an automatic RDP reconnect so `AudioRedirectionMode` / `KeyboardHookMode` take effect immediately.

## Ownership and lifecycle

Only one BetterBTD instance may control the game. Once a child instance is ready, the primary instance blocks script execution, automatic tasks, Robot control, Test API control, and input simulation. The primary also becomes read-only for shared configuration, script assets, bindings, and detection rules. Child instances may read these files but do not persist changes.

Diagnostics are stored below a role and Windows session directory, for example `Logs/<group>/Primary-Session-1/<date>` or `Logs/<group>/Child-Session-2/<date>`.

Closing the clone window hides it and leaves the RDP connection and Child Session alive. `Log Off Clone` disconnects the RDP control and calls `WTSLogoffSession`. A later primary startup can detect an existing Child Session and reconnect to it.

The named pipe is intentionally small: `ready` announces child readiness and `exit` announces child shutdown. It is not a general cross-process control protocol.

## Requirements and limitations

- Windows 10/11 Pro or another edition that supports Windows Child Sessions and the required RDP ActiveX control.
- A local interactive user session and the standard Windows Terminal Services/RDP components.
- BTD6 must run in a normal 1920x1080-compatible window. Minimized Child Session BTD6 is unsupported.
- Steam and Epic installations must be validated separately because their launch and account-state behavior differs.
- Hiding the clone window is supported; minimizing BTD6 inside the Child Session is not a supported capture state.
- Disconnect/reconnect, auto-login credential injection, watch-mode input blocking, and environment repairs depend on Windows session state and must be tested on a real Windows 10/11 Pro machine.

## Verification status

Unit coverage covers argument parsing, role state, primary control blocking, child read-only behavior, `ChildSessionConfigStore` persistence, `ChildSessionEnvironmentCheck` rule evaluation, backup filename safety, and RDP disconnect/credential error classification. The repository build does not prove the Windows integration. Before release, validate on real Windows 10/11 Pro: credential auto-login & rejection cleanup, watch-mode input blocking, audio/shortcut reconnect, 16:9 resize & small/normal window position restore, diagnostics repair with Administrator privileges, and Steam/Epic BTD6 runtime.
