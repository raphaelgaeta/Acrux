using System.Runtime.InteropServices;

namespace Acrux;

/// <summary>
/// The folder this DLL was loaded from. AppContext.BaseDirectory could be the
/// host process's (dllhost.exe, in System32): Windows is asked instead, by an
/// address inside this DLL.
/// </summary>
internal static unsafe partial class ThisDll
{
    // null when Windows didn't say: the callers go without the file
    public static readonly string? Folder = FindFolder();

    private const uint GET_MODULE_HANDLE_EX_FLAG_UNCHANGED_REFCOUNT = 0x2;
    private const uint GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS = 0x4;

    private static string? FindFolder()
    {
        // any function of this DLL is an address inside it
        delegate* unmanaged<int> inside = &Exports.DllCanUnloadNow;
        if (!GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS | GET_MODULE_HANDLE_EX_FLAG_UNCHANGED_REFCOUNT,
                                (nint)inside, out nint module))
            return null;

        var buffer = new char[32768];   // the longest path Windows has
        fixed (char* path = buffer)
        {
            uint length = GetModuleFileNameW(module, path, (uint)buffer.Length);
            if (length == 0 || length >= buffer.Length)
                return null;
            return Path.GetDirectoryName(new string(path, 0, (int)length));
        }
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetModuleHandleExW(uint flags, nint address, out nint module);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial uint GetModuleFileNameW(nint module, char* path, uint size);
}

