using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace Acrux;

/// <summary>
/// The command itself; for now, the base example's "Open Terminal here".
/// The Explorer calls GetState to decide whether to show it, GetTitle for its
/// text and Invoke when it is clicked.
/// </summary>
[GeneratedComClass]
internal sealed partial class AcruxCommand : IExplorerCommand
{
    // The same GUID as AppxManifest.xml (the Verb's Clsid and com:Class Id).
    // Not the base example's: that one is still registered on the test VM.
    public static readonly Guid Clsid = new("721996d1-956f-4624-9f6d-afd4fa896119");

    private const uint SIGDN_FILESYSPATH = 0x80058000;

    public int GetTitle(IShellItemArray? psiItemArray, out nint ppszName)
    {
        ppszName = Marshal.StringToCoTaskMemUni("Acrux");
        return HResult.S_OK;
    }

    // E_NOTIMPL = no icon, no tooltip: normal to the Explorer. An icon is a
    // path such as "C:\folder\file.ico" or "file.exe,0".
    public int GetIcon(IShellItemArray? psiItemArray, out nint ppszIcon)
    {
        ppszIcon = 0;
        if (ThisDll.Folder is null)
            return HResult.E_NOTIMPL;

        ppszIcon = Marshal.StringToCoTaskMemUni(Path.Combine(ThisDll.Folder, "acrux.ico"));
        return HResult.S_OK;
    }
    public int GetToolTip(IShellItemArray? psiItemArray, out nint ppszInfotip)
    {
        ppszInfotip = 0;
        return HResult.E_NOTIMPL;
    }

    public int GetCanonicalName(out Guid pguidCommandName)
    {
        pguidCommandName = Guid.Empty;
        return HResult.S_OK;
    }

    // Called EVERY time the menu opens, so it must be quick. Hidden when the
    // selection has no real path on disk (Recycle Bin, "This PC", items of
    // virtual libraries).
    public int GetState(IShellItemArray? psiItemArray, int fOkToBeSlow, out uint pCmdState)
    {   
        
        pCmdState = FirstFileSystemPath(psiItemArray) is null ? Ecs.Hidden : Ecs.Enabled;
        return HResult.S_OK;
    }

    public int Invoke(IShellItemArray? psiItemArray, nint pbc)
    {
        // No exception may cross into native code: it goes back as an HRESULT
        try
        {
            string? path = FirstFileSystemPath(psiItemArray);
            if (path is null)
                return HResult.S_OK;

            // A file opens in its folder; a folder, in itself
            string folder = Directory.Exists(path) ? path : Path.GetDirectoryName(path)!;

            // ArgumentList, not an Arguments string: it quotes spaces and
            // quotes right, where a hand-built command line breaks
            var psi = new ProcessStartInfo("wt.exe") { UseShellExecute = false };
            psi.ArgumentList.Add("-d");
            psi.ArgumentList.Add(folder);
            Process.Start(psi);

            return HResult.S_OK;
        }
        catch (Exception ex)
        {
            return ex.HResult;
        }
    }

    public int GetFlags(out uint pFlags)
    {
        pFlags = Ecf.HasSubCommands;
        return HResult.S_OK;
    }

    // No submenus
    public int EnumSubCommands(out nint ppEnum)
    {
        var list = new SubCommandList([
            new OpenCommand("Open in Acrux"),
            new OpenCommand("Filter...", "--filter"),
            new ConvertCommand("Convert to Parquet...", "parquet"),
            new ConvertCommand("Convert to CSV...", "csv"),
        ]);
        return Exports.QueryInterface(list, Iid.EnumExplorerCommand, out ppEnum);
    }

    internal static string? FirstFileSystemPath(IShellItemArray? items)
    {
        if (items is null)
            return null;
        if (items.GetCount(out uint count) < 0 || count == 0)
            return null;
        if (items.GetItemAt(0, out IShellItem item) < 0)
            return null;

        // Fails (a negative HRESULT) for a virtual item, with no path on disk
        if (item.GetDisplayName(SIGDN_FILESYSPATH, out nint pszPath) < 0)
            return null;

        try
        {
            return Marshal.PtrToStringUni(pszPath);
        }
        finally
        {
            // Windows allocated it with CoTaskMemAlloc: freeing it is ours to do
            Marshal.FreeCoTaskMem(pszPath);
        }
    }
}
