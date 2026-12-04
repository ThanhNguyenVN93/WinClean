using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using frm_cleanup.UI;

namespace frm_cleanup.Core;

/// <summary>Mã hoá/giải mã file bằng AES-256, dẫn khoá từ mật khẩu qua PBKDF2. File mã hoá lưu với phần mở rộng
/// riêng của tool (".wcenc" - WinClean ENCrypted) thay vì ".enc" chung chung, để dễ nhận biết file nào do
/// WinClean mã hoá.</summary>
public static class FileEncrypterService
{
    public const string Extension = ".wcenc";

    private static readonly byte[] Magic = Encoding.ASCII.GetBytes("WCENC1"); // 6 bytes, đánh dấu định dạng file của tool
    private static readonly byte[] Marker = Encoding.ASCII.GetBytes("WCOK"); // 4 bytes, nằm trong phần mã hoá để xác minh mật khẩu đúng lúc giải mã
    private const int SaltSize = 16;
    private const int IvSize = 16;
    private const int Pbkdf2Iterations = 100_000;

    private static byte[] DeriveKey(string password, byte[] salt)
    {
        using var pbkdf2 = new Rfc2898DeriveBytes(password, salt, Pbkdf2Iterations, HashAlgorithmName.SHA256);
        return pbkdf2.GetBytes(32);
    }

    private static byte[] GetRandomBytes(int count)
    {
        var bytes = new byte[count];
        using var rng = RandomNumberGenerator.Create();
        rng.GetBytes(bytes);
        return bytes;
    }

    /// <summary>Mã hoá 1 file, ghi ra "&lt;đường dẫn gốc&gt;.wcenc", rồi xoá file gốc nếu thành công.</summary>
    public static void EncryptFile(string path, string password, CancellationToken token)
    {
        string outPath = path + Extension;
        byte[] salt = GetRandomBytes(SaltSize);
        byte[] iv = GetRandomBytes(IvSize);
        byte[] key = DeriveKey(password, salt);

        try
        {
            using var aes = Aes.Create();
            aes.Key = key;
            aes.IV = iv;
            aes.Mode = CipherMode.CBC;
            aes.Padding = PaddingMode.PKCS7;

            using var outFs = new FileStream(outPath, FileMode.Create, FileAccess.Write);
            outFs.Write(Magic, 0, Magic.Length);
            outFs.Write(salt, 0, salt.Length);
            outFs.Write(iv, 0, iv.Length);

            using var encryptor = aes.CreateEncryptor();
            using var cs = new CryptoStream(outFs, encryptor, CryptoStreamMode.Write, leaveOpen: true);
            cs.Write(Marker, 0, Marker.Length);
            using var inFs = File.OpenRead(path);
            var buffer = new byte[1024 * 1024];
            int read;
            while ((read = inFs.Read(buffer, 0, buffer.Length)) > 0)
            {
                token.ThrowIfCancellationRequested();
                cs.Write(buffer, 0, read);
            }
            cs.FlushFinalBlock();
        }
        catch
        {
            if (File.Exists(outPath)) { try { File.Delete(outPath); } catch { } }
            throw;
        }

        File.Delete(path);
    }

    /// <summary>Giải mã file ".wcenc". Trả về false nếu sai mật khẩu (không ghi ra file nào trong trường hợp này).</summary>
    public static bool DecryptFile(string path, string password, CancellationToken token)
    {
        using var inFs = File.OpenRead(path);
        var magic = new byte[Magic.Length];
        var salt = new byte[SaltSize];
        var iv = new byte[IvSize];
        inFs.ReadExactly(magic);
        inFs.ReadExactly(salt);
        inFs.ReadExactly(iv);
        if (!magic.AsSpan().SequenceEqual(Magic))
            throw new InvalidDataException(Strings.T("Không phải file do WinClean mã hoá.", "Not a file encrypted by WinClean."));

        byte[] key = DeriveKey(password, salt);
        using var aes = Aes.Create();
        aes.Key = key;
        aes.IV = iv;
        aes.Mode = CipherMode.CBC;
        aes.Padding = PaddingMode.PKCS7;

        string outPath = path.EndsWith(Extension, StringComparison.OrdinalIgnoreCase)
            ? path[..^Extension.Length]
            : path + ".decrypted";
        if (File.Exists(outPath))
            outPath = Path.Combine(Path.GetDirectoryName(outPath) ?? "", Path.GetFileNameWithoutExtension(outPath) + " (decrypted)" + Path.GetExtension(outPath));

        try
        {
            using var decryptor = aes.CreateDecryptor();
            using var cs = new CryptoStream(inFs, decryptor, CryptoStreamMode.Read);
            var marker = new byte[Marker.Length];
            cs.ReadExactly(marker);
            if (!marker.AsSpan().SequenceEqual(Marker))
                return false;

            using var outFs = new FileStream(outPath, FileMode.Create, FileAccess.Write);
            var buffer = new byte[1024 * 1024];
            int read;
            while ((read = cs.Read(buffer, 0, buffer.Length)) > 0)
            {
                token.ThrowIfCancellationRequested();
                outFs.Write(buffer, 0, read);
            }
            return true;
        }
        catch (CryptographicException)
        {
            if (File.Exists(outPath)) { try { File.Delete(outPath); } catch { } }
            return false; // sai mật khẩu -> padding không hợp lệ
        }
        catch
        {
            if (File.Exists(outPath)) { try { File.Delete(outPath); } catch { } }
            throw;
        }
    }

    public static void EncryptFolder(string folderPath, string password, Action<string>? onLine, CancellationToken token)
    {
        foreach (var file in Directory.EnumerateFiles(folderPath, "*", SearchOption.AllDirectories))
        {
            token.ThrowIfCancellationRequested();
            if (file.EndsWith(Extension, StringComparison.OrdinalIgnoreCase)) continue;
            try
            {
                EncryptFile(file, password, token);
                onLine?.Invoke(Strings.T($"Đã mã hoá: {file}", $"Encrypted: {file}"));
            }
            catch (Exception ex)
            {
                onLine?.Invoke(Strings.T($"Lỗi mã hoá {file}: {ex.Message}", $"Error encrypting {file}: {ex.Message}"));
            }
        }
    }

    public static void DecryptFolder(string folderPath, string password, Action<string>? onLine, CancellationToken token)
    {
        foreach (var file in Directory.EnumerateFiles(folderPath, "*" + Extension, SearchOption.AllDirectories))
        {
            token.ThrowIfCancellationRequested();
            try
            {
                bool ok = DecryptFile(file, password, token);
                onLine?.Invoke(ok
                    ? Strings.T($"Đã giải mã: {file}", $"Decrypted: {file}")
                    : Strings.T($"Sai mật khẩu, bỏ qua: {file}", $"Wrong password, skipped: {file}"));
            }
            catch (Exception ex)
            {
                onLine?.Invoke(Strings.T($"Lỗi giải mã {file}: {ex.Message}", $"Error decrypting {file}: {ex.Message}"));
            }
        }
    }
}
