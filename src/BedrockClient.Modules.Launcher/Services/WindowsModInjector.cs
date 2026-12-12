using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using BedrockClient.Core.Game;
using Microsoft.Extensions.Logging;

namespace BedrockClient.Modules.Launcher.Services;

/// <summary>
/// Lädt die Mod-DLL in den Minecraft-Prozess ("DLL-Injection").
/// </summary>
/// <remarks>
/// Das Prinzip in vier Schritten:
/// <list type="number">
///   <item>Den Minecraft-Prozess öffnen (<c>OpenProcess</c>).</item>
///   <item>Dort etwas Speicher reservieren und den Pfad zur DLL hineinschreiben.</item>
///   <item>Im Minecraft-Prozess einen Thread starten, der <c>LoadLibraryW(pfad)</c> aufruft.
///         Windows lädt die DLL dann ganz normal, als hätte Minecraft sie selbst geladen.</item>
///   <item>Warten, aufräumen, Ergebnis prüfen.</item>
/// </list>
/// Das ist dieselbe Technik, die auch Launcher wie Onix oder Flarial verwenden.
/// Sie verändert keine Minecraft-Dateien – nach einem Neustart von Minecraft ist alles weg.
/// </remarks>
public sealed partial class WindowsModInjector(ILogger<WindowsModInjector> logger) : IModInjector
{
    public bool IsLoaded(int processId, string dllPath)
    {
        var fileName = Path.GetFileName(dllPath);
        try
        {
            using var process = Process.GetProcessById(processId);
            foreach (ProcessModule module in process.Modules)
            {
                using (module)
                {
                    if (string.Equals(module.ModuleName, fileName, StringComparison.OrdinalIgnoreCase))
                        return true;
                }
            }
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or ArgumentException)
        {
            // Liste nicht lesbar – dann versuchen wir einfach zu laden.
            // Die DLL schützt sich selbst gegen doppeltes Laden.
            logger.LogDebug(ex, "Modulliste von Prozess {Pid} nicht lesbar", processId);
        }

        return false;
    }

    public void Inject(int processId, string dllPath)
    {
        dllPath = Path.GetFullPath(dllPath);
        if (!File.Exists(dllPath))
            throw new ModInjectionException($"Datei nicht gefunden: {dllPath}");

        AllowAppContainerAccess(dllPath);

        var process = Native.OpenProcess(Native.ProcessAccess, false, processId);
        if (process == IntPtr.Zero)
            throw new ModInjectionException($"Minecraft-Prozess konnte nicht geöffnet werden (Fehler {Marshal.GetLastWin32Error()}).");

        var remoteMemory = IntPtr.Zero;
        var thread = IntPtr.Zero;
        try
        {
            // 2) Pfad (UTF-16 mit abschließender 0) in den Minecraft-Prozess schreiben.
            var pathBytes = Encoding.Unicode.GetBytes(dllPath + '\0');
            remoteMemory = Native.VirtualAllocEx(process, IntPtr.Zero, (nuint)pathBytes.Length,
                Native.MemCommit | Native.MemReserve, Native.PageReadWrite);
            if (remoteMemory == IntPtr.Zero)
                throw new ModInjectionException($"Speicher im Prozess konnte nicht reserviert werden (Fehler {Marshal.GetLastWin32Error()}).");

            if (!Native.WriteProcessMemory(process, remoteMemory, pathBytes, (nuint)pathBytes.Length, out _))
                throw new ModInjectionException($"Pfad konnte nicht geschrieben werden (Fehler {Marshal.GetLastWin32Error()}).");

            // 3) LoadLibraryW liegt in kernel32.dll, und die ist in jedem Prozess an derselben Adresse.
            //    Deshalb können wir die Adresse aus unserem eigenen Prozess verwenden.
            var kernel32 = Native.GetModuleHandleW("kernel32.dll");
            var loadLibrary = Native.GetProcAddress(kernel32, "LoadLibraryW");
            if (loadLibrary == IntPtr.Zero)
                throw new ModInjectionException("LoadLibraryW nicht gefunden.");

            thread = Native.CreateRemoteThread(process, IntPtr.Zero, 0, loadLibrary, remoteMemory, 0, out _);
            if (thread == IntPtr.Zero)
                throw new ModInjectionException($"Lade-Thread konnte nicht gestartet werden (Fehler {Marshal.GetLastWin32Error()}).");

            // 4) Warten, bis LoadLibraryW fertig ist (max. 15 Sekunden).
            if (Native.WaitForSingleObject(thread, 15_000) != 0)
                throw new ModInjectionException("Zeitüberschreitung beim Laden der DLL.");

            // Rückgabewert von LoadLibraryW: 0 = fehlgeschlagen (z. B. DLL defekt oder blockiert).
            if (!Native.GetExitCodeThread(thread, out var exitCode) || exitCode == 0)
                throw new ModInjectionException("Windows konnte die DLL im Spiel nicht laden. Details stehen ggf. in %AppData%\\BedrockClient\\mods.log.");

            logger.LogInformation("Mod-DLL in Prozess {Pid} geladen", processId);
        }
        finally
        {
            if (thread != IntPtr.Zero)
                Native.CloseHandle(thread);
            if (remoteMemory != IntPtr.Zero)
                Native.VirtualFreeEx(process, remoteMemory, 0, Native.MemRelease);
            Native.CloseHandle(process);
        }
    }

    /// <summary>
    /// Ältere Minecraft-Versionen (UWP) laufen in einer "Sandbox" und dürfen nur Dateien lesen,
    /// die für "ALL APPLICATION PACKAGES" freigegeben sind. Neuere (GDK) brauchen das nicht,
    /// es schadet aber auch nicht.
    /// </summary>
    private void AllowAppContainerAccess(string dllPath)
    {
        try
        {
            var file = new FileInfo(dllPath);
            var security = file.GetAccessControl();
            var allPackages = new SecurityIdentifier("S-1-15-2-1");
            security.AddAccessRule(new FileSystemAccessRule(allPackages, FileSystemRights.ReadAndExecute, AccessControlType.Allow));
            file.SetAccessControl(security);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or InvalidOperationException)
        {
            logger.LogDebug(ex, "Freigabe für App-Pakete nicht gesetzt");
        }
    }

    /// <summary>Windows-Funktionen aus kernel32.dll.</summary>
    private static partial class Native
    {
        // PROCESS_CREATE_THREAD | PROCESS_QUERY_INFORMATION | PROCESS_VM_OPERATION | PROCESS_VM_WRITE | PROCESS_VM_READ
        public const uint ProcessAccess = 0x0002 | 0x0400 | 0x0008 | 0x0020 | 0x0010;
        public const uint MemCommit = 0x1000;
        public const uint MemReserve = 0x2000;
        public const uint MemRelease = 0x8000;
        public const uint PageReadWrite = 0x04;

        [LibraryImport("kernel32.dll", SetLastError = true)]
        public static partial IntPtr OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inheritHandle, int processId);

        [LibraryImport("kernel32.dll", SetLastError = true)]
        public static partial IntPtr VirtualAllocEx(IntPtr process, IntPtr address, nuint size, uint allocationType, uint protect);

        [LibraryImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static partial bool VirtualFreeEx(IntPtr process, IntPtr address, nuint size, uint freeType);

        [LibraryImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static partial bool WriteProcessMemory(IntPtr process, IntPtr address, byte[] buffer, nuint size, out nuint written);

        [LibraryImport("kernel32.dll", EntryPoint = "GetModuleHandleW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
        public static partial IntPtr GetModuleHandleW(string moduleName);

        [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf8, SetLastError = true)]
        public static partial IntPtr GetProcAddress(IntPtr module, string procName);

        [LibraryImport("kernel32.dll", SetLastError = true)]
        public static partial IntPtr CreateRemoteThread(IntPtr process, IntPtr attributes, nuint stackSize, IntPtr startAddress,
            IntPtr parameter, uint creationFlags, out uint threadId);

        [LibraryImport("kernel32.dll", SetLastError = true)]
        public static partial uint WaitForSingleObject(IntPtr handle, uint milliseconds);

        [LibraryImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static partial bool GetExitCodeThread(IntPtr thread, out uint exitCode);

        [LibraryImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static partial bool CloseHandle(IntPtr handle);
    }
}
