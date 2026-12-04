"""Asserts one API level's results: bug rows must show the bug, control and fix rows must be clean. Writes results.json and summary.md."""
import argparse
import json
import re
import sys
from pathlib import Path

parser = argparse.ArgumentParser()
parser.add_argument("--api", required=True)
parser.add_argument("--dir", required=True)
args = parser.parse_args()

folder = Path(args.dir)


def read(name):
    path = folder / name
    return path.read_text(errors="replace") if path.exists() else ""


folder.mkdir(parents=True, exist_ok=True)
repro = read("repro.txt")
values = {key: value.strip() for key, value in re.findall(r"RESULT ([\w.\-]+)=(.*)", repro)}
checks = []


def check(kind, name, key, expected):
    observed = values.get(key)
    checks.append({"kind": kind, "check": name, "key": key, "expected": expected, "observed": observed if observed is not None else "(missing)", "passed": observed == expected})


adb_sdk = read("sdk.txt").strip()
checks.append({"kind": "run", "check": "app ran to the end", "key": "completed", "expected": "True and DONE marker",
               "observed": f"completed={values.get('completed')}, DONE={' DONE' in repro}", "passed": values.get("completed") == "True" and " DONE" in repro})
checks.append({"kind": "run", "check": "emulator API level", "key": "sdk", "expected": args.api,
               "observed": f"adb={adb_sdk}, app={values.get('sdk')}", "passed": adb_sdk == args.api and values.get("sdk") == args.api})

versions = read("versions.txt")
controls = re.search(r"^maui-controls: (\S+)", versions, re.M)
controls_version = controls.group(1) if controls else None
checks.append({"kind": "run", "check": "Microsoft.Maui.Controls version", "key": "maui-controls", "expected": "11.0.10",
               "observed": controls_version or "(missing)", "passed": controls_version is not None and re.match(r"11\.0\.10(\+|$)", controls_version) is not None})

# The IME must be able to show, otherwise "no keyboard" below would prove nothing.
check("control", "Entry keyboard is hidden before the case starts", "control.entry.imeHiddenAtStart", "True")
check("control", "Entry focus shows the keyboard", "control.entry.imeShownByFocus", "True")
check("control", "Entry.HideSoftInputAsync hides it", "control.entry.imeHiddenByHide", "True")
check("control", "Entry stays focused after the hide", "control.entry.isFocusedAfterHide", "True")
check("control", "Entry.ShowSoftInputAsync returns true", "control.entry.show.result", "True")
check("control", "Entry.ShowSoftInputAsync brings the keyboard back", "control.entry.show.imeVisible", "True")
check("control", "direct InputMethodManager call keeps the shared manager alive (handle)", "control.direct-hide.managerHandleAlive", "True")
check("control", "direct InputMethodManager call keeps the shared manager usable (IsActive)", "control.direct-hide.isActiveWorks", "True")

for case, label in [("hide-async", "HideSoftInputAsync"), ("show-async", "ShowSoftInputAsync"), ("focus", "Entry.Focus()")]:
    check("bug", f"{label}: shared manager is alive before the call (handle)", f"bug.{case}.managerHandleAliveBefore", "True")
    check("bug", f"{label}: shared manager is usable before the call (IsActive)", f"bug.{case}.isActiveWorksBefore", "True")
    check("bug", f"{label} disposes the shared manager (handle alive)", f"bug.{case}.managerHandleAlive", "False")
    check("bug", f"{label} disposes the shared manager (IsActive works)", f"bug.{case}.isActiveWorks", "False")

check("bug", "ShowSoftInputAsync: Entry is focused before the call (direct ShowSoftInput path)", "bug.show-async.isFocusedBefore", "True")

check("bug", "SearchBar: first TextView in the SearchView is search_badge", "bug.searchbar.firstTextView", "search_badge")
check("bug", "SearchBar: that TextView is GONE", "bug.searchbar.firstTextViewVisibility", "Gone")
check("bug", "SearchBar keyboard is hidden before the case starts (precondition)", "bug.searchbar.imeHiddenAtStart", "True")
check("bug", "SearchBar focus shows the keyboard (precondition)", "bug.searchbar.imeShownByFocus", "True")
check("bug", "SearchBar.HideSoftInputAsync hides it (precondition)", "bug.searchbar.imeHiddenByHide", "True")
check("bug", "SearchBar is still focused (precondition)", "bug.searchbar.isFocusedAfterHide", "True")
check("bug", "SearchBar.ShowSoftInputAsync returns false", "bug.searchbar.show.result", "False")
check("bug", "SearchBar.ShowSoftInputAsync leaves the keyboard hidden", "bug.searchbar.show.imeVisible", "False")

check("fix", "SearchView's EditText is search_src_text", "fix.searchbar.firstEditText", "search_src_text")
check("fix", "IMM.ShowSoftInput(EditText) returns true", "fix.searchbar.show.result", "True")
check("fix", "IMM.ShowSoftInput(EditText) brings the keyboard back", "fix.searchbar.show.imeVisible", "True")

(folder / "results.json").write_text(json.dumps({"api": args.api, "values": values, "checks": checks}, indent=2))

rows = ["| Kind | Check | Expected | Observed | Result |", "| --- | --- | --- | --- | --- |"]
for item in checks:
    rows.append(f"| {item['kind']} | {item['check']} | {item['expected']} | {item['observed']} | {'PASS' if item['passed'] else 'FAIL'} |")
summary = f"### API {args.api}\n\nbug rows pass when the bug is shown; control and fix rows pass when clean.\n\n" + "\n".join(rows) + "\n"
summary += "\n### Versions\n\n```\n" + versions.strip() + "\n```\n"
(folder / "summary.md").write_text(summary)
print(summary)
sys.exit(0 if all(item["passed"] for item in checks) else 1)
