/*
    Copyright (c) 2017 Marcin Szeniak (https://github.com/Klocman/)
    Apache License Version 2.0
    Modified for LightUninstall: metadata-only classifier for BCU 6.3 RegistryFactory.
    Do not use the result to construct or execute an uninstall command.
*/
using System;

namespace UninstallTools.Factory.InfoAdders;

internal static class UninstallerTypeAdder
{
    // Upstream scans executable contents for NSIS. Unknown entries stay generic in the list.
    public static UninstallerType GetUninstallerType(string command)
    {
        if (ApplicationEntryTools.PathPointsToMsiExec(command)) return UninstallerType.Msiexec;
        if (command.Contains("sdbinst", StringComparison.OrdinalIgnoreCase) &&
            command.Contains(".sdb", StringComparison.OrdinalIgnoreCase)) return UninstallerType.SdbInst;
        if (command.Contains(@"InstallShield Installation Information\{", StringComparison.OrdinalIgnoreCase))
            return UninstallerType.InstallShield;
        if (command.Contains("powershell.exe", StringComparison.OrdinalIgnoreCase) ||
            command.Contains(".ps1", StringComparison.OrdinalIgnoreCase)) return UninstallerType.PowerShell;
        return UninstallerType.Unknown;
    }
}
