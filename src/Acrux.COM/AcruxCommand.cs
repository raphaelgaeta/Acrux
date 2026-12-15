using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace Acrux;

/// <summary>
/// The "Acrux" item, whose submenu (<see cref="EnumSubCommands"/>) holds the
/// actions. The Explorer calls GetState to decide whether to show it and
/// GetTitle for its text; an item with a submenu is never invoked.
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
    // virtual libraries), and when it holds more than one item: every action
    // takes one file, and acting on the first alone would mislead (a batch
    // waits for its own design; owner, 2026-12-15).
    public int GetState(IShellItemArray? psiItemArray, int fOkToBeSlow, out uint pCmdState)
    {
        pCmdState = SelectedPath(psiItemArray) is null ? Ecs.Hidden : Ecs.Enabled;
        return HResult.S_OK;
    }

    // Never called: the Explorer opens the submenu instead
    public int Invoke(IShellItemArray? psiItemArray, nint pbc) => HResult.S_OK;

    public int GetFlags(out uint pFlags)
    {
        pFlags = Ecf.HasSubCommands;
        return HResult.S_OK;
    }

    // No submenus
    public int EnumSubCommands(out nint ppEnum)
    {
        var list = new SubCommandList([
            new OpenCommand("Open in Acrux", []),
            new OpenCommand("Filter...", ["--filter"]),
            new OpenCommand("Convert to Parquet...", ["--convert", "parquet"], sameFormat: "parquet"),
            new OpenCommand("Convert to CSV...", ["--convert", "csv"], sameFormat: "csv"),
        ]);
        return Exports.QueryInterface(list, Iid.EnumExplorerCommand, out ppEnum);
    }

    /// <summary>The path of the one item selected; null for none, several, or one with no path on disk.</summary>
    internal static string? SelectedPath(IShellItemArray? items)
    {
        if (items is null)
            return null;
        if (items.GetCount(out uint count) < 0 || count != 1)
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
