using System;
using System.IO;
using Microsoft.Win32;

namespace Tanque.Setup
{
    /// <summary>Onde instalar. Tudo fica no usuário atual, então não precisa de administrador.</summary>
    internal sealed class InstallTarget
    {
        public const string AppName = "Tanque";

        public InstallTarget(string programFolder, string desktop, string startMenu, RegistryKey registry)
        {
            ProgramFolder = programFolder;
            DesktopShortcut = Path.Combine(desktop, AppName + ".lnk");
            StartMenuShortcut = Path.Combine(startMenu, AppName + ".lnk");
            Registry = registry;
        }

        public static InstallTarget CurrentUser { get; } = new InstallTarget(
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Programs\Tanque"),
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            Environment.GetFolderPath(Environment.SpecialFolder.Programs),
            Microsoft.Win32.Registry.CurrentUser);

        public string ProgramFolder { get; }
        public string DesktopShortcut { get; }
        public string StartMenuShortcut { get; }
        public RegistryKey Registry { get; }

        public string AppProgram => Path.Combine(ProgramFolder, "Tanque.exe");
        public string Uninstaller => Path.Combine(ProgramFolder, "Uninstall.exe");
    }
}
