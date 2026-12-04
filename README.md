# [Android] MAUI soft-input helpers dispose the shared `InputMethodManager`, and `SearchBar.ShowSoftInputAsync` asks a hidden view

`HideSoftInputAsync`, `ShowSoftInputAsync` and every `Entry`/`Editor`/`SearchBar` `Focus()` dispose the `InputMethodManager` that `GetSystemService` returns. That object is shared, so app code holding it gets a dead peer. Separately, `SearchBar.ShowSoftInputAsync` targets the `SearchView`'s hidden `search_badge` and returns `false`, so a focused `SearchBar`'s dismissed keyboard never comes back.

Affects .NET MAUI 11.0.10 and `main` (`src/Core/src/Platform/Android/ViewExtensions.cs` is identical on the lines below). Related: dotnet/maui#40510 and dotnet/maui#40521 fixed the same pattern for `WindowManager` and left the `InputMethodManager` helpers alone because they "haven't seen them fail".

## Reproduce locally

```bash
dotnet publish SoftInputRepro.csproj -c Release -f net11.0-android
adb install -r bin/Release/net11.0-android/android-x64/com.example.softinputrepro-Signed.apk
adb shell settings put secure show_ime_with_hard_keyboard 1
adb logcat -c
adb shell monkey -p com.example.softinputrepro -c android.intent.category.LAUNCHER 1
adb logcat -s SoftInputRepro:I
```

Needs an x86_64 google_apis emulator (API 36 and 28 tested in CI). Wait for `DONE`; `ci/assert-results.py --api <n> --dir <folder with repro.txt and sdk.txt>` checks the lines.

## Observed vs expected

| | Observed | Expected |
| --- | --- | --- |
| Held `InputMethodManager` after `entry.HideSoftInputAsync`, `entry.ShowSoftInputAsync` or `entry.Focus()` | `Handle` is zero, `IsActive` throws | still alive |
| `searchBar.ShowSoftInputAsync` (focused, keyboard dismissed) | returns `false`, keyboard stays hidden | `true`, keyboard shows |
| First `TextView` in the `SearchView` | `search_badge`, `Gone` | the query `EditText` (`search_src_text`) |

## Versions

- .NET SDK 11.0.100 (`global.json`), `net11.0-android`, Release, `SupportedOSPlatformVersion` 24
- Microsoft.Maui.Controls 11.0.10
- Emulators: Android API 36 and 28, google_apis, x86_64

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

CI: (run link added after the first run)

Upstream issue: (to be filed)

## Root cause

MAUI imported these helpers from the Community Toolkit (dotnet/maui#16572). In `ViewExtensions.cs` (11.0.10):

- `HideSoftInput` (line 823) and `ShowSoftInput(TextView)` (line 836) use `using var inputMethodManager = (InputMethodManager?)...GetSystemService(...)`. The returned object is the same Java object and .NET peer for every caller, so `Dispose` invalidates it for all of them. Reached by `HideSoftInputAsync`, `ShowSoftInputAsync`, `PostShowSoftInput` (every `Entry`/`Editor`/`SearchBar` `Focus()`), `HideSoftInputOnTapped` and Shell.
- `ShowSoftInput(View)` (line 847) uses `viewGroup.GetFirstChildOfType<TextView>()` for a `ViewGroup`. In `SearchView` the first `TextView` is the `Gone` `search_badge`, so `InputMethodManager.ShowSoftInput` rejects it and the call returns `false`.

## Recommended fix

In `ViewExtensions.cs`:

1. Drop `using` on the `InputMethodManager` in `HideSoftInput` and `ShowSoftInput(TextView)`, with a short comment that the peer is shared (as dotnet/maui#40521 did for `WindowManager`).
2. Use `GetFirstChildOfType<EditText>()` in the `ViewGroup` branch, the lookup `MauiSearchView` and `SearchViewExtensions` already use.

Not covered here: `PostShowSoftInput` also shows the keyboard without checking `IsAttachedToWindow`/`IsFocused`. That effect was only seen on Android 9 and is not part of this repro.
