using System.IO;
using System.Runtime.InteropServices;
using MaxaVault.App.Localization;

namespace MaxaVault.App.Security;

public enum SignatureState { Valid, Unsigned, Invalid, Unknown }

/// <summary>
/// Б4г (29.11.2026): проверка на цифровия подпис (Authenticode) на MaxaVault.exe и помощника при пускане –
/// дали програмата не е подменена. Без интернет (само кеша на Windows, без проверка за отнети сертификати).
/// Честно: докато програмата НЕ е подписана (няма сертификат Certum), проверката не може да хване подмяна –
/// подмененият файл може да махне и самата проверка. Истинска защита дава подписът + проверката от Windows.
/// </summary>
public static class SelfCheck
{
    public static string[] Files => [
        Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "MaxaVault.exe"),
        Path.Combine(AppContext.BaseDirectory, "MaxaVault.OfficeHelper.exe"),
    ];

    /// <summary>Най-лошото състояние от двата файла (липсващ помощник не се брои).</summary>
    public static SignatureState Check()
    {
        var states = Files.Where(File.Exists).Select(Verify).ToList();
        if (states.Contains(SignatureState.Invalid)) return SignatureState.Invalid;
        if (states.Contains(SignatureState.Unknown)) return SignatureState.Unknown;
        if (states.Contains(SignatureState.Unsigned)) return SignatureState.Unsigned;
        return states.Count > 0 ? SignatureState.Valid : SignatureState.Unknown;
    }

    public static string Describe(SignatureState s) => Loc.Instance[s switch
    {
        SignatureState.Valid => "Sig_Valid",
        SignatureState.Unsigned => "Sig_Unsigned",
        SignatureState.Invalid => "Sig_Invalid",
        _ => "Sig_Unknown",
    }];

    public static SignatureState Verify(string path)
    {
        var fileInfo = new WINTRUST_FILE_INFO { cbStruct = (uint)Marshal.SizeOf<WINTRUST_FILE_INFO>(), pcwszFilePath = path };
        IntPtr pFile = Marshal.AllocHGlobal(Marshal.SizeOf<WINTRUST_FILE_INFO>());
        IntPtr pData = IntPtr.Zero;
        try
        {
            Marshal.StructureToPtr(fileInfo, pFile, false);
            var data = new WINTRUST_DATA
            {
                cbStruct = (uint)Marshal.SizeOf<WINTRUST_DATA>(),
                dwUIChoice = 2,              // WTD_UI_NONE
                fdwRevocationChecks = 0,     // WTD_REVOKE_NONE
                dwUnionChoice = 1,           // WTD_CHOICE_FILE
                pFile = pFile,
                dwStateAction = 1,           // WTD_STATEACTION_VERIFY
                dwProvFlags = 0x1000 | 0x80, // WTD_CACHE_ONLY_URL_RETRIEVAL | WTD_REVOCATION_CHECK_NONE – без интернет
            };
            pData = Marshal.AllocHGlobal(Marshal.SizeOf<WINTRUST_DATA>());
            Marshal.StructureToPtr(data, pData, false);
            var action = new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE"); // WINTRUST_ACTION_GENERIC_VERIFY_V2
            uint r = WinVerifyTrust(new IntPtr(-1), ref action, pData);

            // Затваряне на състоянието.
            data = Marshal.PtrToStructure<WINTRUST_DATA>(pData);
            data.dwStateAction = 2; // WTD_STATEACTION_CLOSE
            Marshal.StructureToPtr(data, pData, true);
            WinVerifyTrust(new IntPtr(-1), ref action, pData);

            return r switch
            {
                0 => SignatureState.Valid,
                0x800B0100 => SignatureState.Unsigned,        // TRUST_E_NOSIGNATURE
                0x800B0003 or 0x800B0001 => SignatureState.Unsigned, // SUBJECT_FORM_UNKNOWN / PROVIDER_UNKNOWN
                _ => SignatureState.Invalid,                  // напр. TRUST_E_BAD_DIGEST – файлът е променен след подписа
            };
        }
        catch { return SignatureState.Unknown; }
        finally
        {
            Marshal.DestroyStructure<WINTRUST_FILE_INFO>(pFile);
            Marshal.FreeHGlobal(pFile);
            if (pData != IntPtr.Zero) Marshal.FreeHGlobal(pData);
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WINTRUST_FILE_INFO
    {
        public uint cbStruct;
        [MarshalAs(UnmanagedType.LPWStr)] public string pcwszFilePath;
        public IntPtr hFile;
        public IntPtr pgKnownSubject;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WINTRUST_DATA
    {
        public uint cbStruct;
        public IntPtr pPolicyCallbackData;
        public IntPtr pSIPClientData;
        public uint dwUIChoice;
        public uint fdwRevocationChecks;
        public uint dwUnionChoice;
        public IntPtr pFile;
        public uint dwStateAction;
        public IntPtr hWVTStateData;
        public IntPtr pwszURLReference;
        public uint dwProvFlags;
        public uint dwUIContext;
        public IntPtr pSignatureSettings;
    }

    [DllImport("wintrust.dll", CharSet = CharSet.Unicode)]
    private static extern uint WinVerifyTrust(IntPtr hwnd, ref Guid action, IntPtr data);
}
