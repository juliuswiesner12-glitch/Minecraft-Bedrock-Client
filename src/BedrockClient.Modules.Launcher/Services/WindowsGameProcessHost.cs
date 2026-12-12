using System.ComponentModel;
using System.Diagnostics;
using BedrockClient.Core.Game;
using BedrockClient.Core.Localization;

namespace BedrockClient.Modules.Launcher.Services;

/// <summary>Findet und startet Minecraft Bedrock unter Windows.</summary>
public sealed class WindowsGameProcessHost : IGameProcessHost
{
    /// <summary>
    /// Prozessnamen der Bedrock Edition.
    /// Seit Version 1.21.120 (GDK): "Minecraft.Windows". Ältere UWP-Versionen: "Minecraft.Win10.DX11".
    /// </summary>
    private static readonly string[] ProcessNames = ["Minecraft.Windows", "Minecraft.Win10.DX11"];

    public GameProcess? FindRunning()
    {
        foreach (var name in ProcessNames)
        {
            var processes = Process.GetProcessesByName(name);
            try
            {
                if (processes.Length > 0)
                    return new GameProcess(processes[0].Id, name);
            }
            finally
            {
                foreach (var process in processes)
                    process.Dispose();
            }
        }

        return null;
    }

    public void StartGame()
    {
        // "minecraft:" ist ein von Minecraft registrierter Link (wie "https:").
        // Windows startet damit die installierte Bedrock Edition – genau wie ein Klick im Startmenü.
        // So brauchen wir den Installationsordner nicht zu kennen.
        try
        {
            using var _ = Process.Start(new ProcessStartInfo("minecraft:") { UseShellExecute = true });
        }
        catch (Win32Exception ex)
        {
            throw new GameStartException(Loc.Get("Game.NotInstalled"), ex);
        }
    }

    public bool HasMainWindow(int processId)
    {
        try
        {
            using var process = Process.GetProcessById(processId);
            return process.MainWindowHandle != IntPtr.Zero;
        }
        catch (ArgumentException)
        {
            return false; // Prozess existiert nicht mehr
        }
    }

    public bool IsRunning(int processId)
    {
        try
        {
            using var process = Process.GetProcessById(processId);
            return !process.HasExited;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or Win32Exception)
        {
            return false;
        }
    }
}
