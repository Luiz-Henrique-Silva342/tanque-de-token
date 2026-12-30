using Microsoft.Win32;

namespace Tanque;

/// <summary>"Iniciar com o Windows", no mesmo registro que o instalador usa.</summary>
sealed class Startup(RegistryKey root, string program)
{
    const string ValueName = "Tanque";
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string ApprovedKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";

    public static Startup CurrentUser { get; } = new(Registry.CurrentUser, Environment.ProcessPath ?? "");

    public bool Enabled
    {
        get
        {
            using var run = root.OpenSubKey(RunKey);
            using var approved = root.OpenSubKey(ApprovedKey);
            // O Gerenciador de Tarefas desativa sem apagar o registro: marca o primeiro byte como ímpar.
            bool blocked = approved?.GetValue(ValueName) is byte[] { Length: > 0 } state && (state[0] & 1) == 1;
            return run?.GetValue(ValueName) != null && !blocked;
        }
        set
        {
            using var run = root.CreateSubKey(RunKey);
            using var approved = root.OpenSubKey(ApprovedKey, writable: true);
            approved?.DeleteValue(ValueName, throwOnMissingValue: false);
            if (value) run.SetValue(ValueName, $"\"{program}\"");
            else run.DeleteValue(ValueName, throwOnMissingValue: false);
        }
    }
}
