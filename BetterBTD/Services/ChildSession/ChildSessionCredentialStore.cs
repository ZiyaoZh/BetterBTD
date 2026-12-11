using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;

namespace BetterBTD.Services.ChildSession;

internal sealed record ChildSessionCredential(string UserName, string Password);

internal static class ChildSessionCredentialStore
{
    private const string TargetName = "BetterBTD/ChildSession";
    private const uint CredTypeGeneric = 1;
    private const uint CredPersistLocalMachine = 2;
    private const int ErrorNotFound = 1168;
    private const int ErrorCancelled = 1223;
    private const int ErrorInsufficientBuffer = 122;
    private const uint CredUiWinGeneric = 0x1;
    private const uint CredPackGenericCredentials = 0x4;
    private const int MaxCredentialFieldLength = 1024;

    public static bool Exists()
    {
        return TryRead() is not null;
    }

    public static ChildSessionCredential? TryRead()
    {
        if (!CredRead(TargetName, CredTypeGeneric, 0, out var credentialPointer))
        {
            var error = Marshal.GetLastPInvokeError();
            if (error == ErrorNotFound)
            {
                return null;
            }

            throw new Win32Exception(error, "Unable to read the saved desktop clone credential.");
        }

        try
        {
            var credential = Marshal.PtrToStructure<NativeCredential>(credentialPointer);
            if (string.IsNullOrEmpty(credential.UserName)
                || credential.CredentialBlob == nint.Zero
                || credential.CredentialBlobSize == 0)
            {
                return null;
            }

            var password = Marshal.PtrToStringUni(
                credential.CredentialBlob,
                (int)(credential.CredentialBlobSize / sizeof(char)));
            return new ChildSessionCredential(credential.UserName, password ?? string.Empty);
        }
        finally
        {
            CredFree(credentialPointer);
        }
    }

    public static void Save(ChildSessionCredential credential)
    {
        ArgumentNullException.ThrowIfNull(credential);
        var passwordBytes = Encoding.Unicode.GetBytes(credential.Password);
        var blob = Marshal.AllocCoTaskMem(Math.Max(passwordBytes.Length, 1));
        try
        {
            if (passwordBytes.Length > 0)
            {
                Marshal.Copy(passwordBytes, 0, blob, passwordBytes.Length);
            }

            var nativeCredential = new NativeCredential
            {
                Type = CredTypeGeneric,
                TargetName = TargetName,
                Comment = "BetterBTD Desktop Clone Credential",
                CredentialBlobSize = (uint)passwordBytes.Length,
                CredentialBlob = blob,
                Persist = CredPersistLocalMachine,
                UserName = credential.UserName,
            };

            if (!CredWrite(ref nativeCredential, 0))
            {
                throw new Win32Exception(
                    Marshal.GetLastPInvokeError(),
                    "Unable to save the desktop clone credential to Windows Credential Manager.");
            }
        }
        finally
        {
            ZeroMemory(blob, passwordBytes.Length);
            Array.Clear(passwordBytes);
            Marshal.FreeCoTaskMem(blob);
        }
    }

    public static void Delete()
    {
        if (!CredDelete(TargetName, CredTypeGeneric, 0))
        {
            var error = Marshal.GetLastPInvokeError();
            if (error != ErrorNotFound)
            {
                throw new Win32Exception(error, "Unable to delete the saved desktop clone credential.");
            }
        }
    }

    public static string GetDefaultUserName()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return identity.Name;
    }

    public static ChildSessionCredential? Prompt(
        nint owner,
        string? defaultUserName,
        string caption,
        string message)
    {
        var uiInfo = new CredUiInfo
        {
            Size = Marshal.SizeOf<CredUiInfo>(),
            ParentWindow = owner,
            CaptionText = caption,
            MessageText = message,
        };

        var inBuffer = nint.Zero;
        var inBufferSize = 0;
        if (!string.IsNullOrEmpty(defaultUserName))
        {
            inBuffer = PackUserName(defaultUserName, out inBufferSize);
        }

        var outBuffer = nint.Zero;
        uint outBufferSize = 0;
        try
        {
            uint authPackage = 0;
            var save = false;
            var result = CredUIPromptForWindowsCredentials(
                ref uiInfo,
                0,
                ref authPackage,
                inBuffer,
                (uint)inBufferSize,
                out outBuffer,
                out outBufferSize,
                ref save,
                CredUiWinGeneric);

            if (result == ErrorCancelled)
            {
                return null;
            }

            if (result != 0)
            {
                throw new Win32Exception(result, "Unable to open the Windows credential prompt.");
            }

            var userName = new StringBuilder(MaxCredentialFieldLength);
            var domainName = new StringBuilder(MaxCredentialFieldLength);
            var password = new StringBuilder(MaxCredentialFieldLength);
            var userNameLength = MaxCredentialFieldLength;
            var domainNameLength = MaxCredentialFieldLength;
            var passwordLength = MaxCredentialFieldLength;

            if (!CredUnPackAuthenticationBuffer(
                    0,
                    outBuffer,
                    outBufferSize,
                    userName,
                    ref userNameLength,
                    domainName,
                    ref domainNameLength,
                    password,
                    ref passwordLength))
            {
                throw new Win32Exception(
                    Marshal.GetLastPInvokeError(),
                    "Unable to unpack the entered Windows credential.");
            }

            var fullUserName = domainName.Length > 0
                ? $"{domainName}\\{userName}"
                : userName.ToString();
            var credential = new ChildSessionCredential(fullUserName.Trim(), password.ToString());
            password.Clear();
            return string.IsNullOrWhiteSpace(credential.UserName) ? null : credential;
        }
        finally
        {
            if (inBuffer != nint.Zero)
            {
                ZeroMemory(inBuffer, inBufferSize);
                Marshal.FreeCoTaskMem(inBuffer);
            }

            if (outBuffer != nint.Zero)
            {
                ZeroMemory(outBuffer, (int)outBufferSize);
                Marshal.FreeCoTaskMem(outBuffer);
            }
        }
    }

    private static nint PackUserName(string userName, out int size)
    {
        size = 0;
        if (CredPackAuthenticationBuffer(CredPackGenericCredentials, userName, string.Empty, nint.Zero, ref size)
            || Marshal.GetLastPInvokeError() != ErrorInsufficientBuffer
            || size <= 0)
        {
            size = 0;
            return nint.Zero;
        }

        var buffer = Marshal.AllocCoTaskMem(size);
        if (CredPackAuthenticationBuffer(CredPackGenericCredentials, userName, string.Empty, buffer, ref size))
        {
            return buffer;
        }

        Marshal.FreeCoTaskMem(buffer);
        size = 0;
        return nint.Zero;
    }

    private static void ZeroMemory(nint buffer, int size)
    {
        if (buffer == nint.Zero || size <= 0)
        {
            return;
        }

        Marshal.Copy(new byte[size], 0, buffer, size);
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NativeCredential
    {
        public uint Flags;
        public uint Type;
        public string? TargetName;
        public string? Comment;
        public System.Runtime.InteropServices.ComTypes.FILETIME LastWritten;
        public uint CredentialBlobSize;
        public nint CredentialBlob;
        public uint Persist;
        public uint AttributeCount;
        public nint Attributes;
        public string? TargetAlias;
        public string? UserName;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct CredUiInfo
    {
        public int Size;
        public nint ParentWindow;
        public string? MessageText;
        public string? CaptionText;
        public nint Banner;
    }

    [DllImport("advapi32.dll", EntryPoint = "CredReadW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CredRead(string target, uint type, uint flags, out nint credential);

    [DllImport("advapi32.dll", EntryPoint = "CredWriteW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CredWrite(ref NativeCredential credential, uint flags);

    [DllImport("advapi32.dll", EntryPoint = "CredDeleteW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CredDelete(string target, uint type, uint flags);

    [DllImport("advapi32.dll", SetLastError = false)]
    private static extern void CredFree(nint buffer);

    [DllImport("credui.dll", EntryPoint = "CredUIPromptForWindowsCredentialsW", CharSet = CharSet.Unicode)]
    private static extern int CredUIPromptForWindowsCredentials(
        ref CredUiInfo uiInfo,
        int authError,
        ref uint authPackage,
        nint inAuthBuffer,
        uint inAuthBufferSize,
        out nint outAuthBuffer,
        out uint outAuthBufferSize,
        [MarshalAs(UnmanagedType.Bool)] ref bool save,
        uint flags);

    [DllImport("credui.dll", EntryPoint = "CredPackAuthenticationBufferW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CredPackAuthenticationBuffer(
        uint flags,
        string userName,
        string password,
        nint packedCredentials,
        ref int packedCredentialsSize);

    [DllImport("credui.dll", EntryPoint = "CredUnPackAuthenticationBufferW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CredUnPackAuthenticationBuffer(
        uint flags,
        nint authBuffer,
        uint authBufferSize,
        StringBuilder userName,
        ref int maxUserName,
        StringBuilder domainName,
        ref int maxDomainName,
        StringBuilder password,
        ref int maxPassword);
}
