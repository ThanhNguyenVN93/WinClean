using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Xml.Linq;

namespace frm_cleanup.Core;

public sealed class WifiProfileInfo
{
    public string Name { get; init; } = "";
    public string Authentication { get; init; } = "";
    public string? Password { get; init; }
}

/// <summary>Liệt kê các profile Wi-Fi đã lưu trên máy kèm mật khẩu, dùng thẳng Native Wifi API (wlanapi.dll)
/// thay vì parse text "netsh wlan show profile" - vì text của netsh đổi theo ngôn ngữ hệ điều hành (tiếng Việt
/// sẽ khác tiếng Anh), parse theo nhãn tiếng Anh sẽ không tìm thấy gì trên máy cài Windows tiếng Việt. Gọi
/// WlanGetProfile với cờ WLAN_PROFILE_GET_PLAINTEXT_KEY để lấy mật khẩu dạng rõ - y hệt quyền mà "netsh wlan
/// show profile key=clear" cần (đòi hỏi quyền Admin, app này vốn đã chạy elevated). Chỉ đọc được mật khẩu Wi-Fi
/// mà CHÍNH máy này đã lưu, không phải công cụ dò/crack mật khẩu Wi-Fi của người khác.</summary>
public static class WifiPasswordService
{
    private const uint WLAN_PROFILE_GET_PLAINTEXT_KEY = 0x00000004;
    private const int WLAN_MAX_NAME_LENGTH = 256;

    [DllImport("wlanapi.dll")]
    private static extern uint WlanOpenHandle(uint clientVersion, IntPtr pReserved, out uint negotiatedVersion, out IntPtr clientHandle);

    [DllImport("wlanapi.dll")]
    private static extern uint WlanCloseHandle(IntPtr clientHandle, IntPtr pReserved);

    [DllImport("wlanapi.dll")]
    private static extern uint WlanEnumInterfaces(IntPtr clientHandle, IntPtr pReserved, out IntPtr ppInterfaceList);

    [DllImport("wlanapi.dll")]
    private static extern uint WlanGetProfileList(IntPtr clientHandle, ref Guid interfaceGuid, IntPtr pReserved, out IntPtr ppProfileList);

    [DllImport("wlanapi.dll", CharSet = CharSet.Unicode)]
    private static extern uint WlanGetProfile(IntPtr clientHandle, ref Guid interfaceGuid, string strProfileName, IntPtr pReserved,
        out IntPtr pstrProfileXml, ref uint pdwFlags, out uint pdwGrantedAccess);

    [DllImport("wlanapi.dll")]
    private static extern void WlanFreeMemory(IntPtr pMemory);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WLAN_INTERFACE_INFO
    {
        public Guid InterfaceGuid;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = WLAN_MAX_NAME_LENGTH)]
        public string strInterfaceDescription;
        public uint isState;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WLAN_PROFILE_INFO
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = WLAN_MAX_NAME_LENGTH)]
        public string strProfileName;
        public uint dwFlags;
    }

    public static Task<List<WifiProfileInfo>> GetProfilesAsync() => Task.Run(() =>
    {
        var result = new List<WifiProfileInfo>();
        IntPtr clientHandle = IntPtr.Zero;
        IntPtr interfaceListPtr = IntPtr.Zero;

        try
        {
            if (WlanOpenHandle(2, IntPtr.Zero, out _, out clientHandle) != 0) return result;
            if (WlanEnumInterfaces(clientHandle, IntPtr.Zero, out interfaceListPtr) != 0) return result;

            int ifaceCount = Marshal.ReadInt32(interfaceListPtr, 0);
            int ifaceStructSize = Marshal.SizeOf<WLAN_INTERFACE_INFO>();
            IntPtr ifaceArrayStart = IntPtr.Add(interfaceListPtr, 8);

            for (int i = 0; i < ifaceCount; i++)
            {
                var iface = Marshal.PtrToStructure<WLAN_INTERFACE_INFO>(IntPtr.Add(ifaceArrayStart, i * ifaceStructSize));
                var guid = iface.InterfaceGuid;

                if (WlanGetProfileList(clientHandle, ref guid, IntPtr.Zero, out IntPtr profileListPtr) != 0) continue;
                try
                {
                    int profileCount = Marshal.ReadInt32(profileListPtr, 0);
                    int profileStructSize = Marshal.SizeOf<WLAN_PROFILE_INFO>();
                    IntPtr profileArrayStart = IntPtr.Add(profileListPtr, 8);

                    for (int p = 0; p < profileCount; p++)
                    {
                        var profile = Marshal.PtrToStructure<WLAN_PROFILE_INFO>(IntPtr.Add(profileArrayStart, p * profileStructSize));
                        result.Add(ReadProfileDetails(clientHandle, guid, profile.strProfileName));
                    }
                }
                finally { WlanFreeMemory(profileListPtr); }
            }
        }
        catch { /* driver Wi-Fi/API không khả dụng - trả danh sách rỗng, UI tự báo */ }
        finally
        {
            if (interfaceListPtr != IntPtr.Zero) WlanFreeMemory(interfaceListPtr);
            if (clientHandle != IntPtr.Zero) WlanCloseHandle(clientHandle, IntPtr.Zero);
        }

        return result;
    });

    private static WifiProfileInfo ReadProfileDetails(IntPtr clientHandle, Guid interfaceGuid, string profileName)
    {
        uint flags = WLAN_PROFILE_GET_PLAINTEXT_KEY;
        IntPtr xmlPtr = IntPtr.Zero;
        try
        {
            uint result = WlanGetProfile(clientHandle, ref interfaceGuid, profileName, IntPtr.Zero, out xmlPtr, ref flags, out _);
            if (result != 0 || xmlPtr == IntPtr.Zero)
                return new WifiProfileInfo { Name = profileName };

            string xml = Marshal.PtrToStringUni(xmlPtr) ?? "";
            var doc = XDocument.Parse(xml);
            XNamespace ns = doc.Root!.Name.Namespace;

            string auth = doc.Descendants(ns + "authentication").FirstOrDefault()?.Value ?? "";
            string? password = doc.Descendants(ns + "keyMaterial").FirstOrDefault()?.Value;

            return new WifiProfileInfo { Name = profileName, Authentication = auth, Password = password };
        }
        catch
        {
            return new WifiProfileInfo { Name = profileName };
        }
        finally
        {
            if (xmlPtr != IntPtr.Zero) WlanFreeMemory(xmlPtr);
        }
    }
}
