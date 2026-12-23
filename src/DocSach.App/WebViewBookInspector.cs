using System.Text.Json;
using System.Windows.Threading;
using DocSach.Core;
using Microsoft.Web.WebView2.Core;

namespace DocSach.App;

/// <summary>Opens each imported copy in a hidden browser with the same engine that the reader uses.</summary>
internal sealed class WebViewBookInspector(WebViewHost host, ReaderContent content, Dispatcher dispatcher) : IBookInspector, IDisposable
{
    // Parent handle for windows that are never shown (HWND_MESSAGE).
    private const nint MessageOnlyParent = -3;

    private static readonly TimeSpan Timeout = TimeSpan.FromMinutes(2);

    private CoreWebView2Controller? _controller;

    public Task<BookInspection> InspectAsync(string filePath, CancellationToken cancellationToken) =>
        // WebView2 objects belong to the UI thread.
        dispatcher.InvokeAsync(() => InspectOnUiThreadAsync(filePath, cancellationToken)).Task.Unwrap();

    /// <summary>Frees the hidden browser. The next import starts a new one.</summary>
    public void Dispose()
    {
        _controller?.Close();
        _controller = null;
    }

    private async Task<BookInspection> InspectOnUiThreadAsync(string filePath, CancellationToken cancellationToken)
    {
        CoreWebView2 browser = await GetBrowserAsync();
        string key = "import-" + Guid.NewGuid().ToString("N");
        string url = content.AddBook(key, filePath);
        var reply = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);

        void OnMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e) => reply.TrySetResult(e.TryGetWebMessageAsString());
        void OnFailed(object? sender, CoreWebView2ProcessFailedEventArgs e) =>
            reply.TrySetException(new UserFacingException("Trình đọc bị dừng khi mở sách này."));

        browser.WebMessageReceived += OnMessage;
        browser.ProcessFailed += OnFailed;
        try
        {
            browser.Navigate($"{ReaderContent.Origin}/inspect.html?url={Uri.EscapeDataString(url)}");
            string json = await reply.Task.WaitAsync(Timeout, cancellationToken);
            using JsonDocument document = JsonDocument.Parse(json);
            JsonElement root = document.RootElement;
            if (Text(root, "error") is { } error)
            {
                throw new UserFacingException(error);
            }

            string? cover = Text(root, "cover");
            return new BookInspection(Text(root, "title"), Text(root, "author"), cover is null ? null : Convert.FromBase64String(cover));
        }
        catch (TimeoutException error)
        {
            Dispose();
            throw new UserFacingException("Mở sách mất quá nhiều thời gian nên đã dừng lại.", error);
        }
        catch (UserFacingException) when (reply.Task.IsFaulted)
        {
            Dispose();
            throw;
        }
        finally
        {
            browser.WebMessageReceived -= OnMessage;
            browser.ProcessFailed -= OnFailed;
            content.RemoveBook(key);
        }
    }

    private async Task<CoreWebView2> GetBrowserAsync()
    {
        if (_controller is null)
        {
            CoreWebView2Environment environment = await host.GetEnvironmentAsync();
            _controller = await environment.CreateCoreWebView2ControllerAsync(MessageOnlyParent);
            host.Configure(_controller.CoreWebView2);
        }

        return _controller.CoreWebView2;
    }

    private static string? Text(JsonElement root, string name) =>
        root.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
