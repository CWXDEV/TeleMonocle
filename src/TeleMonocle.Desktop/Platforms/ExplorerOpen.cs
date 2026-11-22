using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;

namespace TeleMonocle.Desktop.Platforms;

[SupportedOSPlatform("windows")]
internal static class ExplorerOpen
{
    internal static Guid ClassIdFor(string executable)
    {
        // COM can cache LocalServer32, so a different executable path needs a different class ID.
        var identity = WindowsFileAssociations.ApplicationId + ":" + Path.GetFullPath(executable).ToUpperInvariant();
        return new Guid(SHA256.HashData(Encoding.UTF8.GetBytes(identity)).AsSpan(0, 16));
    }

    public static string[] ReceiveSelection() => Task.Run(() =>
    {
        // Keep the main STA free for Avalonia. Explorer delivers the selection on a COM worker thread.
        if (CoInitializeEx(0, 0) < 0) return [];
        try
        {
            var selection = new TaskCompletionSource<string[]>(TaskCreationOptions.RunContinuationsAsynchronously);
            var factory = new ExplorerOpenFactory(selection);
            var pointer = ExplorerOpenFactory.Wrappers.GetOrCreateComInterfaceForObject(factory, CreateComInterfaceFlags.None);
            try
            {
                var id = ClassIdFor(Environment.ProcessPath!);
                const uint localServer = 4;
                const uint singleUse = 0;
                if (CoRegisterClassObject(in id, pointer, localServer, singleUse, out var cookie) < 0) return [];
                try
                {
                    return selection.Task.WaitAsync(TimeSpan.FromSeconds(20)).GetAwaiter().GetResult();
                }
                catch (TimeoutException) { return []; }
                finally { CoRevokeClassObject(cookie); }
            }
            finally { Marshal.Release(pointer); }
        }
        finally { CoUninitialize(); }
    }).GetAwaiter().GetResult();

    [DllImport("ole32.dll", ExactSpelling = true)]
    private static extern int CoInitializeEx(nint reserved, uint mode);
    [DllImport("ole32.dll", ExactSpelling = true)]
    private static extern void CoUninitialize();
    [DllImport("ole32.dll", ExactSpelling = true)]
    private static extern int CoRegisterClassObject(in Guid clsid, nint factory, uint context, uint flags, out uint cookie);
    [DllImport("ole32.dll", ExactSpelling = true)]
    private static extern int CoRevokeClassObject(uint cookie);
}

[GeneratedComInterface, Guid("00000001-0000-0000-C000-000000000046")]
internal partial interface IExplorerClassFactory
{
    [PreserveSig] int CreateInstance(nint outer, in Guid interfaceId, out nint instance);
    [PreserveSig] int LockServer(int takeLock);
}

[GeneratedComInterface, Guid("7F9185B0-CB92-43C5-80A9-92277A4F7B54")]
internal partial interface IExplorerExecuteCommand
{
    [PreserveSig] int SetKeyState(uint keys);
    [PreserveSig] int SetParameters(nint parameters);
    [PreserveSig] int SetPosition(ExplorerPoint position);
    [PreserveSig] int SetShowWindow(int show);
    [PreserveSig] int SetNoShowUI(int noUi);
    [PreserveSig] int SetDirectory(nint directory);
    [PreserveSig] int Execute();
}

[StructLayout(LayoutKind.Sequential)]
internal struct ExplorerPoint
{
    public int X;
    public int Y;
}

[GeneratedComInterface, Guid("1C9CD5BB-98E9-4491-A60F-31AACC72B83C")]
internal partial interface IExplorerObjectWithSelection
{
    [PreserveSig] int SetSelection(nint selection);
    [PreserveSig] int GetSelection(in Guid interfaceId, out nint selection);
}

[GeneratedComClass]
internal sealed partial class ExplorerOpenFactory(TaskCompletionSource<string[]> result) : IExplorerClassFactory
{
    internal static readonly StrategyBasedComWrappers Wrappers = new();

    public int CreateInstance(nint outer, in Guid interfaceId, out nint instance)
    {
        instance = 0;
        if (outer != 0) return unchecked((int)0x80040110); // CLASS_E_NOAGGREGATION
        var command = new ExplorerOpenCommand(result);
        var pointer = Wrappers.GetOrCreateComInterfaceForObject(command, CreateComInterfaceFlags.None);
        try { return Marshal.QueryInterface(pointer, in interfaceId, out instance); }
        finally { Marshal.Release(pointer); }
    }

    public int LockServer(int takeLock) => 0;
}

[GeneratedComClass]
internal sealed partial class ExplorerOpenCommand(TaskCompletionSource<string[]> result)
    : IExplorerExecuteCommand, IExplorerObjectWithSelection
{
    private string[] _paths = [];

    public int SetSelection(nint selection)
    {
        _paths = selection == 0 ? [] : ReadPaths(selection);
        return 0;
    }

    public int GetSelection(in Guid interfaceId, out nint selection)
    {
        selection = 0;
        return unchecked((int)0x80004001); // E_NOTIMPL
    }

    public int Execute()
    {
        result.TrySetResult(_paths);
        return 0;
    }

    public int SetKeyState(uint keys) => 0;
    public int SetParameters(nint parameters) => 0;
    public int SetPosition(ExplorerPoint position) => 0;
    public int SetShowWindow(int show) => 0;
    public int SetNoShowUI(int noUi) => 0;
    public int SetDirectory(nint directory) => 0;

    private static unsafe string[] ReadPaths(nint selection)
    {
        // Windows SDK ABI: IShellItemArray::GetCount/GetItemAt and IShellItem::GetDisplayName.
        var vtable = *(nint**)selection;
        var getCount = (delegate* unmanaged[Stdcall]<nint, uint*, int>)vtable[7];
        var getItem = (delegate* unmanaged[Stdcall]<nint, uint, nint*, int>)vtable[8];
        uint count = 0;
        if (getCount(selection, &count) < 0) return [];
        var paths = new List<string>();
        for (uint index = 0; index < count; index++)
        {
            nint item = 0;
            if (getItem(selection, index, &item) < 0 || item == 0) continue;
            try
            {
                var getDisplayName = (delegate* unmanaged[Stdcall]<nint, uint, nint*, int>)(*(nint**)item)[5];
                const uint fileSystemPath = 0x80058000;
                nint name = 0;
                if (getDisplayName(item, fileSystemPath, &name) < 0 || name == 0) continue;
                try
                {
                    if (Marshal.PtrToStringUni(name) is { } path) paths.Add(path);
                }
                finally { Marshal.FreeCoTaskMem(name); }
            }
            finally { Marshal.Release(item); }
        }
        return paths.ToArray();
    }
}
