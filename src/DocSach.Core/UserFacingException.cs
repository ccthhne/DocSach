namespace DocSach.Core;

/// <summary>An error whose message is written in Vietnamese and is safe to show to the user as is.</summary>
public sealed class UserFacingException : Exception
{
    public UserFacingException(string message) : base(message)
    {
    }

    public UserFacingException(string message, Exception inner) : base(message, inner)
    {
    }
}

public static class ErrorText
{
    /// <summary>Turns any exception into a clear Vietnamese sentence.</summary>
    public static string Describe(Exception error) => error switch
    {
        UserFacingException or UpdateAccessException => error.Message,
        UnauthorizedAccessException => "Không có quyền đọc hoặc ghi tệp.",
        FileNotFoundException or DirectoryNotFoundException => "Không tìm thấy tệp.",
        IOException io when IsDiskFull(io) => "Ổ đĩa đã đầy.",
        IOException => "Không đọc hoặc ghi được tệp. Tệp có thể đang được ứng dụng khác sử dụng.",
        _ => "Đã xảy ra lỗi ngoài dự kiến: " + error.Message,
    };

    // ERROR_HANDLE_DISK_FULL and ERROR_DISK_FULL.
    private static bool IsDiskFull(IOException error) => (error.HResult & 0xFFFF) is 0x27 or 0x70;
}
