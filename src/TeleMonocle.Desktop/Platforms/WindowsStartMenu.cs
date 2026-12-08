using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace TeleMonocle.Desktop.Platforms;

[SupportedOSPlatform("windows")]
internal static class WindowsStartMenu
{
    private const string Description = "TeleMonocle Start menu shortcut";
    private static readonly Guid ShellLinkClass = new("00021401-0000-0000-C000-000000000046");
    private static readonly Guid ShellLinkW = new("000214F9-0000-0000-C000-000000000046");
    private static readonly Guid PersistFile = new("0000010B-0000-0000-C000-000000000046");

    internal static void AddShortcut(string executable)
    {
        var programs = Environment.GetFolderPath(Environment.SpecialFolder.Programs, Environment.SpecialFolderOption.Create);
        if (programs.Length == 0) throw new IOException("The Windows Start menu folder is unavailable.");

        const uint apartmentThreaded = 2;
        Marshal.ThrowExceptionForHR(CoInitializeEx(0, apartmentThreaded));
        try
        {
            const uint inProcessServer = 1;
            Marshal.ThrowExceptionForHR(CoCreateInstance(in ShellLinkClass, 0, inProcessServer, in ShellLinkW, out var link));
            try
            {
                Marshal.ThrowExceptionForHR(Marshal.QueryInterface(link, in PersistFile, out var file));
                try { SaveShortcut(link, file, executable, Path.Combine(programs, "TeleMonocle.lnk")); }
                finally { Marshal.Release(file); }
            }
            finally { Marshal.Release(link); }
        }
        finally { CoUninitialize(); }
    }

    private static unsafe void SaveShortcut(nint link, nint file, string executable, string shortcut)
    {
        // Windows SDK vtable slots for IShellLinkW and IPersistFile.
        var linkMethods = *(nint**)link;
        var fileMethods = *(nint**)file;
        var getDescription = (delegate* unmanaged[Stdcall]<nint, char*, int, int>)linkMethods[6];
        var setDescription = (delegate* unmanaged[Stdcall]<nint, char*, int>)linkMethods[7];
        var setWorkingDirectory = (delegate* unmanaged[Stdcall]<nint, char*, int>)linkMethods[9];
        var setArguments = (delegate* unmanaged[Stdcall]<nint, char*, int>)linkMethods[11];
        var setIconLocation = (delegate* unmanaged[Stdcall]<nint, char*, int, int>)linkMethods[17];
        var setPath = (delegate* unmanaged[Stdcall]<nint, char*, int>)linkMethods[20];
        var load = (delegate* unmanaged[Stdcall]<nint, char*, uint, int>)fileMethods[5];
        var save = (delegate* unmanaged[Stdcall]<nint, char*, int, int>)fileMethods[6];

        var exists = File.Exists(shortcut);
        if (exists)
        {
            fixed (char* path = shortcut) Marshal.ThrowExceptionForHR(load(file, path, 0));
            Span<char> description = stackalloc char[260];
            fixed (char* buffer = description) Marshal.ThrowExceptionForHR(getDescription(link, buffer, description.Length));
            if (!description.StartsWith(Description + '\0', StringComparison.Ordinal))
                throw new IOException("A different TeleMonocle shortcut already exists.");
        }

        fixed (char* target = executable, directory = Path.GetDirectoryName(executable), description = Description, arguments = "")
        {
            Marshal.ThrowExceptionForHR(setPath(link, target));
            Marshal.ThrowExceptionForHR(setWorkingDirectory(link, directory));
            Marshal.ThrowExceptionForHR(setDescription(link, description));
            Marshal.ThrowExceptionForHR(setArguments(link, arguments));
            Marshal.ThrowExceptionForHR(setIconLocation(link, target, 0));
        }

        var temporary = shortcut + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            fixed (char* path = temporary) Marshal.ThrowExceptionForHR(save(file, path, 0));
            File.Move(temporary, shortcut, overwrite: exists);
        }
        finally { File.Delete(temporary); }
    }

    [DllImport("ole32.dll", ExactSpelling = true)]
    private static extern int CoInitializeEx(nint reserved, uint mode);

    [DllImport("ole32.dll", ExactSpelling = true)]
    private static extern void CoUninitialize();

    [DllImport("ole32.dll", ExactSpelling = true)]
    private static extern int CoCreateInstance(in Guid clsid, nint outer, uint context, in Guid interfaceId, out nint instance);
}
