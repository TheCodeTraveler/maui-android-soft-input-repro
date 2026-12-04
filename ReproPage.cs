using Android.Content;
using Android.Util;
using Android.Views;
using Android.Views.InputMethods;
using AndroidX.Core.View;
using AView = Android.Views.View;
using AEditText = Android.Widget.EditText;
using ATextView = Android.Widget.TextView;
using Build = Android.OS.Build;

namespace SoftInputRepro;

public class ReproPage : ContentPage
{
	const string logTag = "SoftInputRepro";
	static readonly TimeSpan imeTimeout = TimeSpan.FromSeconds(5);

	readonly Entry entry = new() { Placeholder = "Entry" };
	readonly SearchBar searchBar = new() { Placeholder = "SearchBar" };

	public ReproPage()
	{
		Content = new VerticalStackLayout { Children = { entry, searchBar } };
		Loaded += async (_, _) => await RunAsync();
	}

	async Task RunAsync()
	{
		try
		{
			await Task.Delay(1500);
			Report("sdk", (int)Build.VERSION.SdkInt);

			await RunInputMethodManagerCasesAsync();
			await RunEntryCaseAsync();
			await RunSearchBarCaseAsync();

			Report("completed", true);
		}
		catch (Exception exception)
		{
			Report("completed", false);
			Report("exception", exception.GetType().Name + ": " + exception.Message.ReplaceLineEndings(" "));
		}
		finally
		{
			Log.Info(logTag, "DONE");
		}
	}

	async Task RunInputMethodManagerCasesAsync()
	{
		var entryView = GetPlatformView(entry);

		// Control: the same InputMethodManager call without MAUI's helper.
		var controlManager = GetInputMethodManager(entryView);
		controlManager.HideSoftInputFromWindow(entryView.WindowToken, HideSoftInputFlags.None);
		ReportManagerState("control.direct-hide", controlManager);

		var hideManager = GetInputMethodManager(entryView);
		var hideResult = await entry.HideSoftInputAsync(CancellationToken.None);
		Report("bug.hide-async.result", hideResult);
		ReportManagerState("bug.hide-async", hideManager);

		entry.Focus();
		await WaitForImeAsync(entryView, visible: true);
		var showManager = GetInputMethodManager(entryView);
		var showResult = await entry.ShowSoftInputAsync(CancellationToken.None);
		Report("bug.show-async.result", showResult);
		ReportManagerState("bug.show-async", showManager);

		entry.Unfocus();
		await WaitForImeAsync(entryView, visible: false);
		var focusManager = GetInputMethodManager(entryView);
		entry.Focus();
		await Task.Delay(500);
		ReportManagerState("bug.focus", focusManager);

		entry.Unfocus();
		await WaitForImeAsync(entryView, visible: false);
	}

	async Task RunEntryCaseAsync()
	{
		var entryView = GetPlatformView(entry);

		entry.Focus();
		Report("control.entry.imeShownByFocus", await WaitForImeAsync(entryView, visible: true));

		await entry.HideSoftInputAsync(CancellationToken.None);
		Report("control.entry.imeHiddenByHide", await WaitForImeAsync(entryView, visible: false));
		Report("control.entry.isFocusedAfterHide", entry.IsFocused);

		var showResult = await entry.ShowSoftInputAsync(CancellationToken.None);
		Report("control.entry.show.result", showResult);
		Report("control.entry.show.imeVisible", await WaitForImeAsync(entryView, visible: true));

		entry.Unfocus();
		await WaitForImeAsync(entryView, visible: false);
	}

	async Task RunSearchBarCaseAsync()
	{
		var searchView = GetPlatformView(searchBar);

		var firstTextView = FindFirst<ATextView>(searchView);
		Report("bug.searchbar.firstTextView", DescribeView(firstTextView));
		Report("bug.searchbar.firstTextViewVisibility", firstTextView?.Visibility.ToString() ?? "none");
		Report("fix.searchbar.firstEditText", DescribeView(FindFirst<AEditText>(searchView)));

		searchBar.Focus();
		Report("bug.searchbar.imeShownByFocus", await WaitForImeAsync(searchView, visible: true));

		await searchBar.HideSoftInputAsync(CancellationToken.None);
		Report("bug.searchbar.imeHiddenByHide", await WaitForImeAsync(searchView, visible: false));
		Report("bug.searchbar.isFocusedAfterHide", searchBar.IsFocused);

		var showResult = await searchBar.ShowSoftInputAsync(CancellationToken.None);
		Report("bug.searchbar.show.result", showResult);
		Report("bug.searchbar.show.imeVisible", await WaitForImeAsync(searchView, visible: true, TimeSpan.FromSeconds(2)));

		var editText = FindFirst<AEditText>(searchView) ?? throw new InvalidOperationException("SearchView has no EditText.");
		var fixResult = GetInputMethodManager(searchView).ShowSoftInput(editText, 0);
		Report("fix.searchbar.show.result", fixResult);
		Report("fix.searchbar.show.imeVisible", await WaitForImeAsync(searchView, visible: true));

		searchBar.Unfocus();
	}

	AView GetPlatformView(VisualElement element) =>
		element.Handler?.PlatformView as AView ?? throw new InvalidOperationException($"{element.GetType().Name} has no Android view.");

	static InputMethodManager GetInputMethodManager(AView view) =>
		view.Context?.GetSystemService(Context.InputMethodService) as InputMethodManager ?? throw new InvalidOperationException("No InputMethodManager.");

	void ReportManagerState(string prefix, InputMethodManager manager)
	{
		Report($"{prefix}.managerHandleAlive", manager.Handle != IntPtr.Zero);

		var isActiveWorks = true;
		try
		{
			_ = manager.IsActive;
		}
		catch (Exception exception)
		{
			isActiveWorks = false;
			Report($"{prefix}.isActiveException", exception.GetType().Name);
		}

		Report($"{prefix}.isActiveWorks", isActiveWorks);
	}

	static async Task<bool> WaitForImeAsync(AView view, bool visible, TimeSpan? timeout = null)
	{
		var deadline = DateTime.UtcNow + (timeout ?? imeTimeout);
		while (DateTime.UtcNow < deadline)
		{
			if (IsImeVisible(view) == visible)
			{
				return true;
			}

			await Task.Delay(100);
		}

		return IsImeVisible(view) == visible;
	}

	static bool IsImeVisible(AView view) =>
		ViewCompat.GetRootWindowInsets(view)?.IsVisible(WindowInsetsCompat.Type.Ime()) is true;

	static T? FindFirst<T>(AView view) where T : AView
	{
		if (view is T match)
		{
			return match;
		}

		if (view is ViewGroup group)
		{
			for (var index = 0; index < group.ChildCount; index++)
			{
				var child = group.GetChildAt(index);
				if (child is not null && FindFirst<T>(child) is T found)
				{
					return found;
				}
			}
		}

		return null;
	}

	static string DescribeView(AView? view)
	{
		if (view is null)
		{
			return "none";
		}

		var name = "no-id";
		if (view.Id != AView.NoId)
		{
			try
			{
				name = view.Resources?.GetResourceEntryName(view.Id) ?? name;
			}
			catch (Exception)
			{
				name = $"unnamed-id-{view.Id}";
			}
		}

		return name;
	}

	static void Report(string key, object value) => Log.Info(logTag, $"RESULT {key}={value}");
}
