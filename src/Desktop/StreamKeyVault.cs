using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace StreamSys32.Desktop;

/// <summary>Explicit per-user stream key storage in Windows Credential Manager.</summary>
internal static class StreamKeyVault
{
    private const uint Generic = 1;
    private const uint LocalMachine = 2; // Same Windows user, across logon sessions.
    private const int NotFound = 1168;
    [StructLayout(LayoutKind.Sequential)]
    private struct NativeCredential
    {
        public uint Flags, Type;
        public IntPtr TargetName, Comment;
        public System.Runtime.InteropServices.ComTypes.FILETIME LastWritten;
        public uint CredentialBlobSize;
        public IntPtr CredentialBlob;
        public uint Persist, AttributeCount;
        public IntPtr Attributes, TargetAlias, UserName;
    }
    [DllImport("advapi32.dll", EntryPoint="CredWriteW", ExactSpelling=true, SetLastError=true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CredWrite(ref NativeCredential credential, uint flags);
    [DllImport("advapi32.dll", EntryPoint="CredReadW", CharSet=CharSet.Unicode, ExactSpelling=true, SetLastError=true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CredRead(string target, uint type, uint flags, out IntPtr credential);
    [DllImport("advapi32.dll", EntryPoint="CredDeleteW", CharSet=CharSet.Unicode, ExactSpelling=true, SetLastError=true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CredDelete(string target, uint type, uint flags);
    [DllImport("advapi32.dll")]
    private static extern void CredFree(IntPtr credential);

    public static string Target(string label, string server)
    {
        label = label.Trim();
        if (label.Length is < 1 or > 120 || label.Any(char.IsControl) ||
            !Uri.TryCreate(server.Trim(), UriKind.Absolute, out var uri) ||
            uri.Scheme is not ("rtmp" or "rtmps") ||
            uri.HostNameType != UriHostNameType.Dns || !string.IsNullOrEmpty(uri.UserInfo) ||
            !string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment) ||
            uri.AbsolutePath.Trim('/').Length == 0 || NetworkTunnel.RemotePort(uri) is not (1935 or 443))
            throw new ArgumentException("Enter an account label and valid ingest server first.");
        // Avoid exposing account labels or server addresses in credential entry names.
        var id = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(label + "\n" + uri.AbsoluteUri)));
        return "Stream-sys32/stream-key/" + id;
    }

    public static void Save(string target, string key)
    {
        if (key.Length is < 1 or > 512 || key.Any(c => c < 32 || c > 126))
            throw new ArgumentException("Enter a valid stream key first.");
        IntPtr name = IntPtr.Zero, secret = IntPtr.Zero;
        try
        {
            name = Marshal.StringToHGlobalUni(target);
            secret = Marshal.StringToHGlobalUni(key);
            var native = new NativeCredential { Type=Generic, TargetName=name, Persist=LocalMachine,
                CredentialBlob=secret, CredentialBlobSize=checked((uint)(key.Length*2)) };
            if (!CredWrite(ref native,0)) throw new Win32Exception(Marshal.GetLastWin32Error());
        }
        finally
        {
            if (secret != IntPtr.Zero) Marshal.ZeroFreeGlobalAllocUnicode(secret);
            if (name != IntPtr.Zero) Marshal.FreeHGlobal(name);
        }
    }

    public static string? Load(string target)
    {
        if (!CredRead(target,Generic,0,out var pointer))
        {
            int error=Marshal.GetLastWin32Error();
            if (error==NotFound) return null;
            throw new Win32Exception(error);
        }
        try
        {
            var credential=Marshal.PtrToStructure<NativeCredential>(pointer);
            if (credential.CredentialBlob == IntPtr.Zero || credential.CredentialBlobSize is < 2 or > 1024 ||
                credential.CredentialBlobSize % 2 != 0) throw new InvalidOperationException("Invalid stored credential.");
            var secret=Marshal.PtrToStringUni(credential.CredentialBlob,(int)credential.CredentialBlobSize/2);
            if (secret is null || secret.Any(c=>c < 32 || c > 126)) throw new InvalidOperationException("Invalid stored credential.");
            return secret;
        }
        finally { CredFree(pointer); }
    }

    public static bool Delete(string target)
    {
        if (CredDelete(target,Generic,0)) return true;
        int error=Marshal.GetLastWin32Error();
        if (error==NotFound) return false;
        throw new Win32Exception(error);
    }
}
