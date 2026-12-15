using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace Acrux;

/// <summary>
/// The list the Explorer walks to build a submenu (IEnumExplorerCommand): it
/// asks Next for items until it gets fewer than it asked for.
/// </summary>
[GeneratedComClass]
internal sealed unsafe partial class SubCommandList(IExplorerCommand[] commands) : IEnumExplorerCommand
{
    private int next;

    public int Next(uint celt, nint* pUICommand, uint* pceltFetched)
    {
        uint fetched = 0;
        while (fetched < celt && next < commands.Length)
        {
            // each pointer goes out with a reference, which the Explorer releases
            int hr = Exports.QueryInterface(commands[next], Iid.ExplorerCommand, out pUICommand[fetched]);
            if (hr < 0)
                return hr;
            next++;
            fetched++;
        }
        if (pceltFetched != null)
            *pceltFetched = fetched;
        return fetched == celt ? HResult.S_OK : HResult.S_FALSE;
    }

    // "Not currently implemented" in Windows' own documentation
    public int Skip(uint celt) => HResult.E_NOTIMPL;

    public int Reset()
    {
        next = 0;
        return HResult.S_OK;
    }

    public int Clone(out nint ppenum)
    {
        ppenum = 0;
        return HResult.E_NOTIMPL;
    }
}

/// <summary>
/// The file in the window app, which sits next to this DLL as in the setup's
/// folder ({app}\Acrux.exe) and takes the file as its argument, like a double
/// click: "Open in Acrux" (the grid); with <paramref name="options"/>
/// "--filter", "Filter..." (the filter window alone); with "--convert csv",
/// "Convert to CSV..." (the conversion window, which writes next to the file).
/// The app is a window program: no console, and the CLI, an option of the
/// setup, isn't needed.
/// </summary>
/// <param name="sameFormat">
/// The extension the item hides on: a file already in the format it converts
/// to, which could only refuse. Judged by the name alone: opening the file here
/// would slow every right-click.
/// </param>
[GeneratedComClass]
internal sealed partial class OpenCommand(string title, string[] options, string? sameFormat = null) : IExplorerCommand
{
    public int GetTitle(IShellItemArray? psiItemArray, out nint ppszName)
    {
        ppszName = Marshal.StringToCoTaskMemUni(title);
        return HResult.S_OK;
    }

    public int GetIcon(IShellItemArray? psiItemArray, out nint ppszIcon)
    {
        ppszIcon = 0;
        return HResult.E_NOTIMPL;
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

    // Every type the menu shows on, the app opens
    public int GetState(IShellItemArray? psiItemArray, int fOkToBeSlow, out uint pCmdState)
    {
        string? path = sameFormat is null ? null : AcruxCommand.SelectedPath(psiItemArray);
        pCmdState = path is not null && Path.GetExtension(path).Equals("." + sameFormat, StringComparison.OrdinalIgnoreCase)
            ? Ecs.Hidden
            : Ecs.Enabled;
        return HResult.S_OK;
    }

    public int Invoke(IShellItemArray? psiItemArray, nint pbc)
    {
        // No exception may cross into native code: everything stays in the try
        try
        {
            string? path = AcruxCommand.SelectedPath(psiItemArray);
            if (path is null || ThisDll.Folder is null)
                return HResult.S_OK;

            string app = Path.Combine(ThisDll.Folder, "Acrux.exe");
            if (!File.Exists(app))
            {
                Message.Show($"The Acrux app isn't next to the menu's DLL: {app}");
                return HResult.S_OK;
            }

            // ArgumentList, not an Arguments string: it quotes spaces and quotes right
            var psi = new ProcessStartInfo(app) { UseShellExecute = false };
            foreach (var option in options)
                psi.ArgumentList.Add(option);
            psi.ArgumentList.Add(path);
            using var _ = Process.Start(psi);
            return HResult.S_OK;
        }
        catch (Exception ex)
        {
            return ex.HResult;
        }
    }

    public int GetFlags(out uint pFlags)
    {
        pFlags = Ecf.Default;
        return HResult.S_OK;
    }

    // Windows has no submenu inside a submenu
    public int EnumSubCommands(out nint ppEnum)
    {
        ppEnum = 0;
        return HResult.E_NOTIMPL;
    }
}

/// <summary>
/// A message box. It holds the Explorer until it is closed, so it is only
/// for what the click can't go on without.
/// </summary>
internal static partial class Message
{
    public static void Show(string text) => MessageBoxW(0, text, "Acrux", 0);

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int MessageBoxW(nint owner, string text, string caption, uint type);
}