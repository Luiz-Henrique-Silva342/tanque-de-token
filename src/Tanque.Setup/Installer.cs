using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security;
using System.Threading;
using Microsoft.Win32;

namespace Tanque.Setup
{
    /// <summary>Copia os arquivos e registra o app no Windows.</summary>
    /// <param name="stopApp">Fecha o tanque, que mantém os arquivos em uso.</param>
    internal sealed class Installer(InstallTarget target, Action stopApp)
    {
        private const string ValueName = "Tanque";
        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string ApprovedKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
        private const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\Tanque";

        public bool IsInstalled => File.Exists(target.AppProgram);

        public bool HasDesktopShortcut => File.Exists(target.DesktopShortcut);

        public bool StartsWithWindows
        {
            get
            {
                using var run = target.Registry.OpenSubKey(RunKey);
                using var approved = target.Registry.OpenSubKey(ApprovedKey);

                // O Gerenciador de Tarefas desativa sem apagar o registro: marca o primeiro byte como ímpar.
                var isBlocked = approved?.GetValue(ValueName) is byte[] { Length: > 0 } state && (state[0] & 1) == 1;
                return run?.GetValue(ValueName) != null && !isBlocked;
            }
        }

        /// <returns>O que não deu para fazer. O programa em si está instalado.</returns>
        public IReadOnlyList<string> Install(Stream payload, bool desktopShortcut, bool startWithWindows)
        {
            // Extrai à parte: se faltar espaço, a versão instalada continua inteira.
            var staging = target.ProgramFolder + ".new";
            DeleteFolder(staging);
            try
            {
                using var archive = new ZipArchive(payload, ZipArchiveMode.Read);
                archive.ExtractToDirectory(staging);
            }
            catch
            {
                Try(() => DeleteFolder(staging));
                throw;
            }

            ReplaceProgram(staging);
            RegisterUninstaller();

            var failed = new List<string>();
            void Optional(string name, Action step)
            {
                if (!Try(step))
                {
                    failed.Add(name);
                }
            }

            Optional("o início com o Windows", () => SetStartWithWindows(startWithWindows));
            Optional("o atalho do menu Iniciar", () => CreateShortcut(target.StartMenuShortcut));
            Optional("o atalho da área de trabalho", () =>
            {
                if (desktopShortcut)
                {
                    CreateShortcut(target.DesktopShortcut);
                }
                else
                {
                    DeleteOwnShortcut(target.DesktopShortcut);
                }
            });
            return failed;
        }

        // Atalho e registro podem ser bloqueados pelo antivírus ou por uma política do Windows.
        private static bool Try(Action step)
        {
            try
            {
                step();
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException or COMException or ArgumentException)
            {
                return false;
            }
        }

        /// <summary>Desfaz a instalação, menos a pasta do programa, que contém o próprio desinstalador.</summary>
        public void Unregister()
        {
            stopApp();
            // Um atalho ou registro que sobra não pode impedir de remover o resto.
            Try(() => SetStartWithWindows(false));
            Try(() => DeleteOwnShortcut(target.StartMenuShortcut));
            Try(() => DeleteOwnShortcut(target.DesktopShortcut));
            target.Registry.DeleteSubKeyTree(UninstallKey, throwOnMissingSubKey: false);
        }

        /// <summary>Pede para o tanque fechar e, se não responder, encerra só o que está instalado aqui.</summary>
        public static void StopApp(InstallTarget target)
        {
            var asked = EventWaitHandle.TryOpenExisting(@"Local\Tanque.Exit", out var exit);
            if (asked)
            {
                using (exit)
                {
                    exit.Set();
                }
            }

            foreach (var process in Process.GetProcessesByName("Tanque"))
            {
                try
                {
                    // Outro programa pode ter o mesmo nome: só o caminho diz que é o nosso.
                    if (!string.Equals(process.MainModule.FileName, target.AppProgram, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    if (!process.WaitForExit(asked ? 5000 : 0))
                    {
                        process.Kill();
                        process.WaitForExit();
                    }
                }
                catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
                {
                    // Já fechou sozinho, ou é de outro usuário do Windows.
                }
            }
        }

        private void ReplaceProgram(string staging)
        {
            var previous = target.ProgramFolder + ".old";
            DeleteFolder(previous);
            stopApp();
            if (Directory.Exists(target.ProgramFolder))
            {
                Move(target.ProgramFolder, previous);
            }

            try
            {
                Move(staging, target.ProgramFolder);
            }
            catch when (Directory.Exists(previous))
            {
                Move(previous, target.ProgramFolder);
                throw;
            }

            try
            {
                DeleteFolder(previous);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Uma sobra em uso não é motivo para a instalação falhar.
            }
        }

        // O antivírus costuma segurar por um instante os arquivos que acabaram de ser gravados.
        private static void Move(string from, string to)
        {
            for (var tries = 0; ; tries++)
            {
                try
                {
                    Directory.Move(from, to);
                    return;
                }
                catch (Exception ex) when (tries < 10 && ex is IOException or UnauthorizedAccessException)
                {
                    Thread.Sleep(300);
                }
            }
        }

        private void SetStartWithWindows(bool isEnabled)
        {
            using var run = target.Registry.CreateSubKey(RunKey);
            using var approved = target.Registry.OpenSubKey(ApprovedKey, writable: true);
            approved?.DeleteValue(ValueName, throwOnMissingValue: false);
            if (isEnabled)
            {
                run.SetValue(ValueName, $"\"{target.AppProgram}\"");
            }
            else
            {
                run.DeleteValue(ValueName, throwOnMissingValue: false);
            }
        }

        private void RegisterUninstaller()
        {
            var size = new DirectoryInfo(target.ProgramFolder).EnumerateFiles("*", SearchOption.AllDirectories).Sum(file => file.Length);
            using var key = target.Registry.CreateSubKey(UninstallKey);
            key.SetValue("DisplayName", InstallTarget.AppName);
            key.SetValue("DisplayIcon", target.AppProgram);
            key.SetValue("DisplayVersion", Assembly.GetExecutingAssembly().GetName().Version.ToString(3));
            key.SetValue("Publisher", InstallTarget.AppName);
            key.SetValue("InstallLocation", target.ProgramFolder);
            key.SetValue("UninstallString", $"\"{target.Uninstaller}\"");
            key.SetValue("EstimatedSize", (int)(size / 1024), RegistryValueKind.DWord);
            key.SetValue("NoModify", 1, RegistryValueKind.DWord);
            key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
        }

        private void CreateShortcut(string path)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            Shortcut.Create(path, target.AppProgram, target.ProgramFolder, "Mostra quanto resta dos seus tokens de IA");
        }

        // Um atalho com o mesmo nome pode ser da pessoa e apontar para outro lugar.
        private void DeleteOwnShortcut(string path)
        {
            if (File.Exists(path)
                && string.Equals(Shortcut.TargetOf(path), target.AppProgram, StringComparison.OrdinalIgnoreCase))
            {
                File.Delete(path);
            }
        }

        private static void DeleteFolder(string folder)
        {
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, recursive: true);
            }
        }
    }
}
