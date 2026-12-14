using System.ComponentModel;
using System.Runtime.InteropServices;

namespace FragBoost.Windows.Memory;

/// <summary>Memória em espera (standby) e livre, em bytes.</summary>
public sealed record MemoryListSizes(long StandbyBytes, long FreeBytes);

/// <summary>Lê as listas de memória do Windows e libera a lista em espera (como o ISLC). Fake nos testes.</summary>
public interface IMemoryLists
{
    MemoryListSizes Read();

    void PurgeStandby();
}

/// <summary>
/// Usa NtQuerySystemInformation/NtSetSystemInformation (SystemMemoryListInformation), as mesmas chamadas do ISLC e do
/// RAMMap. Precisa do app como administrador. Liberar a lista em espera não fecha nada: o Windows só esquece o cache.
/// </summary>
public sealed partial class WindowsMemoryLists : IMemoryLists
{
    private const int SystemMemoryListInformation = 0x50;
    private const int MemoryPurgeStandbyList = 4;
    private const uint TokenAdjustPrivileges = 0x20;
    private const uint TokenQuery = 0x08;
    private const uint SePrivilegeEnabled = 0x02;

    private bool _privilegeEnabled;

    public unsafe MemoryListSizes Read()
    {
        EnsurePrivilege();
        MemoryListInformation info;
        var status = NtQuerySystemInformation(SystemMemoryListInformation, &info, (uint)sizeof(MemoryListInformation), out _);
        if (status != 0)
        {
            throw new Win32Exception($"Não foi possível ler as listas de memória (NTSTATUS 0x{status:X8}).");
        }

        long standbyPages = 0;
        for (var i = 0; i < 8; i++)
        {
            standbyPages += (long)info.PageCountByPriority[i];
        }

        long pageSize = Environment.SystemPageSize;
        return new MemoryListSizes(standbyPages * pageSize, ((long)info.ZeroPageCount + (long)info.FreePageCount) * pageSize);
    }

    public unsafe void PurgeStandby()
    {
        EnsurePrivilege();
        var command = MemoryPurgeStandbyList;
        var status = NtSetSystemInformation(SystemMemoryListInformation, &command, sizeof(int));
        if (status != 0)
        {
            throw new Win32Exception($"Não foi possível liberar a memória em espera (NTSTATUS 0x{status:X8}).");
        }
    }

    /// <summary>Liga o privilégio SeProfileSingleProcessPrivilege no próprio FragBoost (exigido pelas duas chamadas).</summary>
    private unsafe void EnsurePrivilege()
    {
        if (_privilegeEnabled)
        {
            return;
        }

        if (!OpenProcessToken(GetCurrentProcess(), TokenAdjustPrivileges | TokenQuery, out var token))
        {
            throw new Win32Exception(Marshal.GetLastPInvokeError());
        }

        try
        {
            if (!LookupPrivilegeValueW(null, "SeProfileSingleProcessPrivilege", out var luid))
            {
                throw new Win32Exception(Marshal.GetLastPInvokeError());
            }

            var privileges = new TokenPrivileges { PrivilegeCount = 1, Luid = luid, Attributes = SePrivilegeEnabled };
            if (!AdjustTokenPrivileges(token, false, &privileges, 0, null, null) || Marshal.GetLastPInvokeError() != 0)
            {
                throw new Win32Exception("O FragBoost precisa rodar como administrador para liberar a memória em espera.");
            }

            _privilegeEnabled = true;
        }
        finally
        {
            CloseHandle(token);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct MemoryListInformation
    {
        public nuint ZeroPageCount;
        public nuint FreePageCount;
        public nuint ModifiedPageCount;
        public nuint ModifiedNoWritePageCount;
        public nuint BadPageCount;
        public fixed ulong PageCountByPriority[8];
        public fixed ulong RepurposedPagesByPriority[8];
        public nuint ModifiedPageCountPageFile;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TokenPrivileges
    {
        public uint PrivilegeCount;
        public long Luid;
        public uint Attributes;
    }

    [LibraryImport("ntdll.dll")]
    private static unsafe partial int NtQuerySystemInformation(int infoClass, void* info, uint length, out uint returnLength);

    [LibraryImport("ntdll.dll")]
    private static unsafe partial int NtSetSystemInformation(int infoClass, void* info, uint length);

    [LibraryImport("kernel32.dll")]
    private static partial IntPtr GetCurrentProcess();

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseHandle(IntPtr handle);

    [LibraryImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);

    [LibraryImport("advapi32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool LookupPrivilegeValueW(string? systemName, string name, out long luid);

    [LibraryImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool AdjustTokenPrivileges(
        IntPtr token,
        [MarshalAs(UnmanagedType.Bool)] bool disableAll,
        TokenPrivileges* newState,
        uint bufferLength,
        void* previousState,
        uint* returnLength);
}
