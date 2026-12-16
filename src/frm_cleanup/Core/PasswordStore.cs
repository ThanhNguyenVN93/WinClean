using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace frm_cleanup.Core;

/// <summary>
/// Lưu danh sách mật khẩu hay dùng được mã hóa theo tài khoản Windows (DPAPI CryptProtectData).
/// </summary>
public static class PasswordStore
{
    private const int CRYPTPROTECT_UI_FORBIDDEN = 0x1;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DATA_BLOB
    {
        public int cbData;
        public IntPtr pbData;
    }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptProtectData(
        ref DATA_BLOB pDataIn,
        string? szDataDescr,
        IntPtr pOptionalEntropy,
        IntPtr pvReserved,
        IntPtr pPromptStruct,
        int dwFlags,
        out DATA_BLOB pDataOut);

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptUnprotectData(
        ref DATA_BLOB pDataIn,
        IntPtr ppszDataDescr,
        IntPtr pOptionalEntropy,
        IntPtr pvReserved,
        IntPtr pPromptStruct,
        int dwFlags,
        out DATA_BLOB pDataOut);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr hMem);

    private static string StorePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "WinClean",
        "7z-passwords.dat");

    public static List<string> LoadPasswords()
    {
        try
        {
            if (!File.Exists(StorePath)) return new List<string>();
            byte[] encrypted = File.ReadAllBytes(StorePath);
            if (encrypted.Length == 0) return new List<string>();

            byte[]? plain = Unprotect(encrypted);
            if (plain == null) return new List<string>();

            string json = Encoding.UTF8.GetString(plain);
            var list = JsonSerializer.Deserialize<List<string>>(json);
            return list?.Where(s => !string.IsNullOrEmpty(s)).Distinct().ToList() ?? new List<string>();
        }
        catch
        {
            return new List<string>();
        }
    }

    public static void SavePasswords(IEnumerable<string> passwords)
    {
        try
        {
            var clean = passwords.Where(s => !string.IsNullOrEmpty(s)).Distinct().ToList();
            string json = JsonSerializer.Serialize(clean);
            byte[] plain = Encoding.UTF8.GetBytes(json);
            byte[]? encrypted = Protect(plain);
            if (encrypted == null) return;

            string? dir = Path.GetDirectoryName(StorePath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                Directory.CreateDirectory(dir);
            File.WriteAllBytes(StorePath, encrypted);
        }
        catch
        {
            // Non-fatal
        }
    }

    public static void AddPassword(string password)
    {
        if (string.IsNullOrEmpty(password)) return;
        var list = LoadPasswords();
        if (!list.Contains(password))
        {
            list.Insert(0, password);
            SavePasswords(list);
        }
    }

    public static void RemovePassword(string password)
    {
        var list = LoadPasswords();
        if (list.Remove(password))
            SavePasswords(list);
    }

    private static byte[]? Protect(byte[] data)
    {
        DATA_BLOB inBlob = default;
        DATA_BLOB outBlob = default;
        try
        {
            inBlob.cbData = data.Length;
            inBlob.pbData = Marshal.AllocHGlobal(data.Length);
            Marshal.Copy(data, 0, inBlob.pbData, data.Length);

            if (!CryptProtectData(ref inBlob, "WinClean7z", IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, CRYPTPROTECT_UI_FORBIDDEN, out outBlob))
                return null;

            byte[] result = new byte[outBlob.cbData];
            Marshal.Copy(outBlob.pbData, result, 0, outBlob.cbData);
            return result;
        }
        finally
        {
            if (inBlob.pbData != IntPtr.Zero) Marshal.FreeHGlobal(inBlob.pbData);
            if (outBlob.pbData != IntPtr.Zero) LocalFree(outBlob.pbData);
        }
    }

    private static byte[]? Unprotect(byte[] data)
    {
        DATA_BLOB inBlob = default;
        DATA_BLOB outBlob = default;
        try
        {
            inBlob.cbData = data.Length;
            inBlob.pbData = Marshal.AllocHGlobal(data.Length);
            Marshal.Copy(data, 0, inBlob.pbData, data.Length);

            if (!CryptUnprotectData(ref inBlob, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, CRYPTPROTECT_UI_FORBIDDEN, out outBlob))
                return null;

            byte[] result = new byte[outBlob.cbData];
            Marshal.Copy(outBlob.pbData, result, 0, outBlob.cbData);
            return result;
        }
        finally
        {
            if (inBlob.pbData != IntPtr.Zero) Marshal.FreeHGlobal(inBlob.pbData);
            if (outBlob.pbData != IntPtr.Zero) LocalFree(outBlob.pbData);
        }
    }
}
