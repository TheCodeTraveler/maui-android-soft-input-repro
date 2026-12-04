# [Android] MAUI soft-input helpers dispose the shared `InputMethodManager`, and `SearchBar.ShowSoftInputAsync` asks a hidden view

`HideSoftInputAsync`, `ShowSoftInputAsync` and `Focus()` (shown on `Entry`; per source also `Editor` and `SearchBar`) dispose the `InputMethodManager` that `GetSystemService` returns. That object is shared, so app code holding it gets a dead peer. Separately, `SearchBar.ShowSoftInputAsync` targets the `SearchView`'s hidden `search_badge` and returns `false`, so a focused `SearchBar`'s dismissed keyboard can't be brought back by it.

The `InputMethodManager` disposal affects .NET MAUI 11.0.10 and every .NET 11 servicing branch (`net11.0`, `inflight/11.0.1xx-sr3`, `candidate/11.0.1xx-sr2`, `release/11.0.1xx-sr2`, `inflight/current`). It is already fixed on `main` (.NET 12): dotnet/maui#40060 (commit `eeda7f80ed7f4c59efac43c1da5cae87c66b7afc`) removed the `using var` and added `InputMethodManagerTests.Android.cs`. The `SearchBar` lookup affects 11.0.10 and `main` (`ViewExtensions.cs` line 854 at `567c5164433396bf6cf5e349f0b724eca6ca3646`). Related: dotnet/maui#40521 (for #40510) fixed the same pattern for `WindowManager`; its discussion says the `InputMethodManager` helpers were left alone because they were not seen failing.

## Reproduce locally

Needs an x86_64 google_apis emulator (API 36 and 28 tested in CI), booted and visible to `adb`.

```bash
dotnet build SoftInputRepro.csproj -c Release -f net11.0-android
bash ci/run-app.sh 36 && python3 ci/assert-results.py --api 36 --dir artifacts/api-36
```

`run-app.sh` installs the APK, launches it, waits for `DONE` and writes `repro.txt`, `sdk.txt`, `versions.txt`, `logcat.txt`, `ime-trace.txt`, `ime-dumpsys.txt` and `crash.txt` to `artifacts/api-36`. `assert-results.py` checks them.

## Observed vs expected

| | Observed | Expected |
| --- | --- | --- |
| Held `InputMethodManager` after `entry.HideSoftInputAsync`, `entry.ShowSoftInputAsync` or `entry.Focus()` | `Handle` is zero, `IsActive` throws | still alive |
| `searchBar.ShowSoftInputAsync` (focused, keyboard dismissed) | returns `false`, keyboard stays hidden | `true`, keyboard shows |
| First `TextView` in the `SearchView` | `search_badge`, `Gone` | the query `EditText` (`search_src_text`) |

## Versions

- .NET SDK 11.0.100 or a later patch (`global.json`, `latestPatch`), `net11.0-android`, Release, `SupportedOSPlatformVersion` 24
- Microsoft.Maui.Controls 11.0.10 (asserted by `assert-results.py`)
- Each run records `dotnet --version`, `dotnet workload list`, the resolved Controls version and the emulator's `ro.build.fingerprint` in `artifacts/api-N/versions.txt`, shown in the job summary
- Runner image ubuntu-24.04 20261129.29.1; workload 11.0.100.1; Microsoft.Android.Sdk.Linux 37.2.31; Microsoft.Maui.Sdk 11.0.0; Microsoft JDK 21.0.12
- Emulator 37.3.10.0; API 28 and API 36 google_apis x86_64

## Legs

One app, run on one emulator per API level (36, 28). At startup it logs `RESULT key=value` lines and a `DONE` marker; `ci/assert-results.py` checks them and writes `results.json` and a job-summary table (expected vs observed per row). A leg fails if the app did not reach `DONE` or any row is missing.

| Kind | What it does | Expected |
| --- | --- | --- |
| bug | `HideSoftInputAsync`, `ShowSoftInputAsync` and `Focus()` on an `Entry` while holding the shared `InputMethodManager` | peer disposed (`Handle` zero, `IsActive` throws) |
| bug | `SearchBar` focused, keyboard shown, `HideSoftInputAsync`, then `ShowSoftInputAsync` | `false`, keyboard stays hidden, first `TextView` is the `Gone` `search_badge` |
| control | the same `InputMethodManager` call made directly, without MAUI's helper | peer alive |
| control | the same hide/show sequence on an `Entry` (its platform view is a `TextView`, so the lookup works) | `true`, keyboard shows. This also proves the emulator's keyboard can show, so "keyboard hidden" in the bug rows is not vacuous |
| fix | in the same `SearchBar` state, find the `EditText` and call `InputMethodManager.ShowSoftInput` on it | `true`, keyboard shows |

The fix for the disposal cannot be applied from user code: the `using var` is inside MAUI's internal helper. The control row shows the correct behavior (no disposal). The `SearchBar` fix row shows the recommended lookup working in the state where MAUI's call fails.

The workflow is green only when every bug row shows the bug and every control and fix row is clean, on both API levels.

CI: https://github.com/TheCodeTraveler/maui-android-soft-input-repro/actions/runs/47262869326 (run before the last fix; the next run replaces it)

Upstream issue: (to be filed)

## Root cause

MAUI imported these helpers from the Community Toolkit (dotnet/maui#16572). In `ViewExtensions.cs` (11.0.10):

- `HideSoftInput` (line 823) and `ShowSoftInput(TextView)` (line 836) use `using var inputMethodManager = (InputMethodManager?)...GetSystemService(...)`. The returned object is the same Java object and .NET peer for every caller, so `Dispose` invalidates it for all of them. Reached by `HideSoftInputAsync`, `ShowSoftInputAsync`, `PostShowSoftInput` (every `Entry`/`Editor`/`SearchBar` `Focus()`), `HideSoftInputOnTapped` and Shell.
- `ShowSoftInput(View)` (line 847) uses `viewGroup.GetFirstChildOfType<TextView>()` for a `ViewGroup`. In `SearchView` the first `TextView` is the `Gone` `search_badge`, so `InputMethodManager.ShowSoftInput` rejects it and the call returns `false`.

## Recommended fix

1. Backport dotnet/maui#40060's `ViewExtensions.cs` change to the .NET 11 branches. It drops `using var` on the `InputMethodManager` in `HideSoftInput` and `ShowSoftInput(TextView)` and gets it with `GetSystemService(...)?.JavaCast<InputMethodManager>()`. Its test, `src/Core/tests/DeviceTests/Platform/InputMethodManagerTests.Android.cs`, comes with it. Add a short comment that the peer is shared (as dotnet/maui#40521 did for `WindowManager`).
2. In `ViewExtensions.cs` on `main` and the .NET 11 branches, use `GetFirstChildOfType<EditText>()` in the `ViewGroup` branch of `ShowSoftInput(View)`, the lookup `MauiSearchView` and `SearchViewExtensions` already use.

Not covered here: `PostShowSoftInput` also shows the keyboard without checking `IsAttachedToWindow`/`IsFocused`. That effect was only seen on Android 9 and is not part of this repro.
