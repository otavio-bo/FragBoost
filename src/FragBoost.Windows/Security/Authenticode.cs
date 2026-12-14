using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;

namespace FragBoost.Windows.Security;

/// <summary>Confere a assinatura digital de um executável (WinVerifyTrust), sem consultar a internet.</summary>
public static partial class Authenticode
{
    private static readonly Guid GenericVerifyV2 = new("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");

    /// <summary>True se o arquivo tem assinatura válida e a cadeia é confiável neste PC.</summary>
    public static unsafe bool IsTrusted(string path)
    {
        fixed (char* file = path)
        {
            var fileInfo = new WinTrustFileInfo { CbStruct = (uint)sizeof(WinTrustFileInfo), FilePath = file };
            var data = new WinTrustData
            {
                CbStruct = (uint)sizeof(WinTrustData),
                UiChoice = 2,               // WTD_UI_NONE
                RevocationChecks = 0,       // WTD_REVOKE_NONE: sem consulta de revogação pela rede
                UnionChoice = 1,            // WTD_CHOICE_FILE
                File = &fileInfo,
                ProvFlags = 0x1000,         // WTD_CACHE_ONLY_URL_RETRIEVAL
            };
            var action = GenericVerifyV2;
            return WinVerifyTrust(IntPtr.Zero, &action, &data) == 0;
        }
    }

    /// <summary>Nome de quem assinou (ex.: "CN=Intel Corporation, ..."), ou null sem assinatura.</summary>
    public static string? SignerSubject(string path)
    {
        try
        {
#pragma warning disable SYSLIB0057 // só lê o certificado embutido; a validação é feita pelo WinVerifyTrust
            using var certificate = X509Certificate.CreateFromSignedFile(path);
#pragma warning restore SYSLIB0057
            return certificate.Subject;
        }
        catch (System.Security.Cryptography.CryptographicException)
        {
            return null;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct WinTrustFileInfo
    {
        public uint CbStruct;
        public char* FilePath;
        public IntPtr File;
        public Guid* KnownSubject;
    }

    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct WinTrustData
    {
        public uint CbStruct;
        public IntPtr PolicyCallbackData;
        public IntPtr SipClientData;
        public uint UiChoice;
        public uint RevocationChecks;
        public uint UnionChoice;
        public WinTrustFileInfo* File;
        public uint StateAction;
        public IntPtr StateData;
        public char* UrlReference;
        public uint ProvFlags;
        public uint UiContext;
        public IntPtr SignatureSettings;
    }

    [LibraryImport("wintrust.dll")]
    private static unsafe partial int WinVerifyTrust(IntPtr hwnd, Guid* actionId, WinTrustData* data);
}
