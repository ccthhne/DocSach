using System.Diagnostics;
using DocSach.Core;
using Microsoft.Web.WebView2.Core;

namespace DocSach.App;

/// <summary>Creates embedded browsers that can only show the app's own pages, from disk.</summary>
internal sealed class WebViewHost(AppPaths paths, ReaderContent content)
{
    public const string RuntimeDownloadPage = "https://developer.microsoft.com/microsoft-edge/webview2/";

    private Task<CoreWebView2Environment>? _environment;

    /// <exception cref="UserFacingException">The WebView2 Runtime is missing or cannot start.</exception>
    public async Task<CoreWebView2Environment> GetEnvironmentAsync()
    {
        try
        {
            return await (_environment ??= CoreWebView2Environment.CreateAsync(null, paths.WebViewFolder, new CoreWebView2EnvironmentOptions
            {
                // Keeps the browser quiet: no background requests and no crash reports sent out.
                AdditionalBrowserArguments = "--disable-background-networking --disable-component-update --disable-domain-reliability --no-pings",
                Language = "vi",
                IsCustomCrashReportingEnabled = true,
            }));
        }
        catch (WebView2RuntimeNotFoundException error)
        {
            _environment = null;
            throw new UserFacingException(
                "Máy này chưa có Microsoft Edge WebView2 Runtime nên không mở được sách.\n\n" +
                "Hãy cài bản \"Evergreen\" tại:\n" + RuntimeDownloadPage,
                error);
        }
        catch (Exception error)
        {
            _environment = null;
            throw new UserFacingException("Không khởi động được trình đọc WebView2: " + error.Message, error);
        }
    }

    public void Configure(CoreWebView2 browser)
    {
        CoreWebView2Settings settings = browser.Settings;
        settings.AreBrowserAcceleratorKeysEnabled = false;
        settings.AreDefaultContextMenusEnabled = false;
        settings.AreDevToolsEnabled = Debugger.IsAttached;
        settings.IsGeneralAutofillEnabled = false;
        settings.IsPasswordAutosaveEnabled = false;
        settings.IsReputationCheckingRequired = false;
        settings.IsStatusBarEnabled = false;
        settings.IsSwipeNavigationEnabled = false;
        settings.IsZoomControlEnabled = false;
        settings.IsPinchZoomEnabled = false;

        // Every request is answered here, so nothing in a book can reach the network.
        browser.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All, CoreWebView2WebResourceRequestSourceKinds.All);
        browser.WebResourceRequested += (_, e) =>
        {
            if (e.Request.Uri.StartsWith("blob:", StringComparison.OrdinalIgnoreCase)
                || e.Request.Uri.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            ContentResponse response = content.Get(e.Request.Uri);
            e.Response = browser.Environment.CreateWebResourceResponse(
                response.Body, response.StatusCode, response.Reason, response.Headers);
        };
        browser.NavigationStarting += (_, e) =>
            e.Cancel = !e.Uri.StartsWith(ReaderContent.Origin + "/", StringComparison.Ordinal) && e.Uri != "about:blank";
        browser.NewWindowRequested += (_, e) => e.Handled = true;
        browser.PermissionRequested += (_, e) => e.State = CoreWebView2PermissionState.Deny;
        browser.DownloadStarting += (_, e) => e.Cancel = true;
    }
}
