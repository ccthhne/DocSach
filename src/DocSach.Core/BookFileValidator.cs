using System.IO.Compression;
using System.Xml;
using System.Xml.Linq;

namespace DocSach.Core;

/// <summary>Cheap checks that run before the reading engine opens a book.</summary>
public static class BookFileValidator
{
    private static readonly XNamespace Encryption = "http://www.w3.org/2001/04/xmlenc#";

    // Font obfuscation is not DRM: the reader can undo both of these.
    private static readonly HashSet<string> FontObfuscation =
    [
        "http://www.idpf.org/2008/embedding",
        "http://ns.adobe.com/pdf/enc#RC",
    ];

    /// <exception cref="UserFacingException">The extension is not supported.</exception>
    public static void CheckExtension(string path)
    {
        if (!Path.GetExtension(path).Equals(".epub", StringComparison.OrdinalIgnoreCase))
        {
            throw new UserFacingException("Định dạng này không được hỗ trợ. Ứng dụng chỉ đọc sách EPUB.");
        }
    }

    /// <exception cref="UserFacingException">The file is damaged, protected, or not an EPUB.</exception>
    public static void Validate(string path)
    {
        if (new FileInfo(path).Length == 0)
        {
            throw new UserFacingException("Tệp trống.");
        }

        try
        {
            using ZipArchive archive = ZipFile.OpenRead(path);
            if (archive.GetEntry("META-INF/container.xml") is null)
            {
                throw new UserFacingException("Tệp này không phải là EPUB hợp lệ (thiếu container.xml).");
            }

            if (IsProtected(archive))
            {
                throw new UserFacingException("Sách này có khóa bản quyền (DRM) nên ứng dụng không mở được.");
            }
        }
        catch (Exception error) when (error is InvalidDataException or XmlException)
        {
            throw new UserFacingException("Tệp EPUB bị hỏng hoặc không đúng định dạng.", error);
        }
    }

    private static bool IsProtected(ZipArchive archive)
    {
        if (archive.GetEntry("META-INF/encryption.xml") is not { } entry)
        {
            return false;
        }

        using Stream stream = entry.Open();
        return XDocument.Load(stream)
            .Descendants(Encryption + "EncryptedData")
            .Select(data => data.Element(Encryption + "EncryptionMethod")?.Attribute("Algorithm")?.Value)
            .Any(algorithm => algorithm is null || !FontObfuscation.Contains(algorithm));
    }
}
