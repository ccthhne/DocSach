using System.Security.Cryptography;
using System.Text;
using DocSach.Core;

namespace DocSach.App;

/// <summary>
/// Keeps the GitHub token in the settings, encrypted by Windows for the current user.
/// A copy of the data folder on another computer or account cannot reveal it.
/// </summary>
public sealed class TokenStore(LibraryDatabase database)
{
    private const string Key = "github-token";

    public string? Read()
    {
        try
        {
            return database.GetSetting(Key) is { Length: > 0 } stored
                ? Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(stored), null, DataProtectionScope.CurrentUser))
                : null;
        }
        catch (Exception error) when (error is CryptographicException or FormatException)
        {
            // The app was moved to another computer, so the token has to be entered again.
            return null;
        }
    }

    public void Save(string token) => database.SetSetting(
        Key, Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(token), null, DataProtectionScope.CurrentUser)));
}
