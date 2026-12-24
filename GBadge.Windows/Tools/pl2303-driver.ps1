<#
.SYNOPSIS
    Switches the driver of PL2303-based LED badges (USB VID 067B, PID 2303)
    between Windows' own WinUSB driver and the Prolific driver.

.DESCRIPTION
    -Driver WinUsb
        Binds the inbox "WinUsb Device" driver (C:\Windows\INF\winusb.inf, signed
        by Microsoft, already on every Windows 10/11 PC) to each PL2303 that is
        plugged in. GBadge then drives the chip itself. Nothing is downloaded.
        This is what Device Manager does with "Update driver > Browse my computer
        > Let me pick > Universal Serial Bus devices > WinUsb Device".

    -Driver Prolific
        Removes the device so Windows sets it up again from scratch, which picks
        the Prolific driver back (and the COM port with it).

    Needs administrator rights; GBadge starts it with a UAC prompt. Only devices
    with VID 067B and PID 2303 are touched.

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File pl2303-driver.ps1 -Driver WinUsb
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [ValidateSet('WinUsb', 'Prolific')]
    [string]$Driver,

    # Where to write what happened, for GBadge to show; optional.
    [string]$LogPath
)

$ErrorActionPreference = 'Stop'

function Write-Log([string]$text) {
    Write-Host $text
    if ($LogPath) { Add-Content -Path $LogPath -Value $text -Encoding UTF8 }
}

$admin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole(
    [Security.Principal.WindowsBuiltInRole]::Administrator)
if (-not $admin) { Write-Log 'ERROR: run this as administrator.'; exit 2 }

$devices = @(Get-PnpDevice -PresentOnly | Where-Object { $_.InstanceId -like 'USB\VID_067B&PID_2303\*' })
if ($devices.Count -eq 0) { Write-Log 'ERROR: no PL2303 badge is plugged in.'; exit 3 }

$PnpUtil = Join-Path $env:SystemRoot 'System32\pnputil.exe'

function Invoke-PnpUtil([string[]]$arguments) {
    # $ErrorActionPreference does not cover programs: only the exit code says that a step failed.
    & $PnpUtil @arguments | Out-Null
    $code = $LASTEXITCODE
    if ($code -eq 0) { return $true }
    if ($code -eq 3010) { Write-Log "pnputil $($arguments[0]): done, Windows asks for a restart"; return $true }
    Write-Log "ERROR: pnputil $($arguments[0]) failed (exit code $code)"
    return $false
}

function Reset-Device([string]$id) {
    # A clean slate: Windows sets the device up again with the best matching driver.
    if (-not (Invoke-PnpUtil '/remove-device', $id)) { return $false }
    return (Invoke-PnpUtil '/scan-devices')
}

function Restore-DefaultDriver([string[]]$ids) {
    $code = 0
    foreach ($id in $ids) {
        Write-Log "Restoring Windows' default driver for $id"
        if (-not (Reset-Device $id)) { $code = 1 }
    }
    if ($code -eq 0) { Write-Log 'OK' }
    return $code
}

if ($Driver -eq 'Prolific') {
    exit (Restore-DefaultDriver $devices.InstanceId)
}

Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
using System.Text;

public static class GBadgeDriverSwitch
{
    [StructLayout(LayoutKind.Sequential)]
    struct SP_DEVINFO_DATA { public int cbSize; public Guid ClassGuid; public int DevInst; public IntPtr Reserved; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct SP_DEVINSTALL_PARAMS
    {
        public int cbSize; public int Flags; public int FlagsEx;
        public IntPtr hwndParent; public IntPtr InstallMsgHandler; public IntPtr InstallMsgHandlerContext;
        public IntPtr FileQueue; public IntPtr ClassInstallReserved; public int Reserved;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string DriverPath;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct SP_DRVINFO_DATA
    {
        public int cbSize; public int DriverType; public IntPtr Reserved;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Description;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string MfgName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string ProviderName;
        public long DriverDate; public long DriverVersion;
    }

    const int SPDRP_CLASS = 0x07, SPDRP_CLASSGUID = 0x08;
    const int DI_ENUMSINGLEINF = 0x00010000, DI_FLAGSEX_ALLOWEXCLUDEDDRVS = 0x00000800;
    const int SPDIT_CLASSDRIVER = 1;
    const string UsbDeviceClass = "{88BAE032-5A81-49F0-BC3D-A4FF138216D6}";

    [DllImport("setupapi.dll", SetLastError = true)] static extern IntPtr SetupDiCreateDeviceInfoList(IntPtr classGuid, IntPtr hwnd);
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool SetupDiOpenDeviceInfo(IntPtr set, string id, IntPtr hwnd, int flags, ref SP_DEVINFO_DATA data);
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool SetupDiSetDeviceRegistryProperty(IntPtr set, ref SP_DEVINFO_DATA data, int property, byte[] buffer, int size);
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool SetupDiGetDeviceInstallParams(IntPtr set, ref SP_DEVINFO_DATA data, ref SP_DEVINSTALL_PARAMS p);
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool SetupDiSetDeviceInstallParams(IntPtr set, ref SP_DEVINFO_DATA data, ref SP_DEVINSTALL_PARAMS p);
    [DllImport("setupapi.dll", SetLastError = true)] static extern bool SetupDiBuildDriverInfoList(IntPtr set, ref SP_DEVINFO_DATA data, int type);
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool SetupDiEnumDriverInfo(IntPtr set, ref SP_DEVINFO_DATA data, int type, int index, ref SP_DRVINFO_DATA drv);
    [DllImport("setupapi.dll", SetLastError = true)] static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);
    [DllImport("newdev.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool DiInstallDevice(IntPtr hwnd, IntPtr set, ref SP_DEVINFO_DATA data, ref SP_DRVINFO_DATA drv, int flags, out bool reboot);

    static byte[] Sz(string s) { return Encoding.Unicode.GetBytes(s + "\0"); }

    static string Fail(string step) { return "ERROR: " + step + " failed (Win32 error " + Marshal.GetLastWin32Error() + ")"; }

    /// Installs the WinUsb Device node of the inbox winusb.inf on one device. Returns "OK" or an error line.
    public static string UseWinUsb(string instanceId)
    {
        IntPtr set = SetupDiCreateDeviceInfoList(IntPtr.Zero, IntPtr.Zero);
        if (set == new IntPtr(-1)) return Fail("SetupDiCreateDeviceInfoList");
        try
        {
            var data = new SP_DEVINFO_DATA(); data.cbSize = Marshal.SizeOf(typeof(SP_DEVINFO_DATA));
            if (!SetupDiOpenDeviceInfo(set, instanceId, IntPtr.Zero, 0, ref data)) return Fail("SetupDiOpenDeviceInfo");

            // winusb.inf belongs to the "Universal Serial Bus devices" class; the
            // device is moved there first, as Device Manager does when another class is picked.
            if (!SetupDiSetDeviceRegistryProperty(set, ref data, SPDRP_CLASSGUID, Sz(UsbDeviceClass), Sz(UsbDeviceClass).Length)) return Fail("Setting the device class");
            SetupDiSetDeviceRegistryProperty(set, ref data, SPDRP_CLASS, Sz("USBDevice"), Sz("USBDevice").Length);

            var p = new SP_DEVINSTALL_PARAMS(); p.cbSize = Marshal.SizeOf(typeof(SP_DEVINSTALL_PARAMS));
            if (!SetupDiGetDeviceInstallParams(set, ref data, ref p)) return Fail("SetupDiGetDeviceInstallParams");
            p.DriverPath = Environment.ExpandEnvironmentVariables(@"%SystemRoot%\INF\winusb.inf");
            p.Flags |= DI_ENUMSINGLEINF;
            p.FlagsEx |= DI_FLAGSEX_ALLOWEXCLUDEDDRVS;
            if (!SetupDiSetDeviceInstallParams(set, ref data, ref p)) return Fail("SetupDiSetDeviceInstallParams");

            if (!SetupDiBuildDriverInfoList(set, ref data, SPDIT_CLASSDRIVER)) return Fail("SetupDiBuildDriverInfoList");
            var drv = new SP_DRVINFO_DATA(); drv.cbSize = Marshal.SizeOf(typeof(SP_DRVINFO_DATA));
            if (!SetupDiEnumDriverInfo(set, ref data, SPDIT_CLASSDRIVER, 0, ref drv)) return Fail("Finding WinUsb Device in winusb.inf");

            bool reboot;
            if (!DiInstallDevice(IntPtr.Zero, set, ref data, ref drv, 0, out reboot)) return Fail("DiInstallDevice");
            return reboot ? "OK (restart needed)" : "OK";
        }
        finally
        {
            SetupDiDestroyDeviceInfoList(set);
        }
    }
}
'@

$exitCode = 0
foreach ($d in $devices) {
    $service = (Get-PnpDeviceProperty -InstanceId $d.InstanceId -KeyName DEVPKEY_Device_Service -ErrorAction SilentlyContinue).Data
    if ($service -eq 'WinUSB') { Write-Log "$($d.InstanceId) already uses WinUSB"; continue }

    Write-Log "Binding WinUSB to $($d.InstanceId) (was: $service)"
    $result = [GBadgeDriverSwitch]::UseWinUsb($d.InstanceId)
    Write-Log $result
    if (-not $result.StartsWith('OK')) {
        # Never leave a half-changed device behind.
        Write-Log 'Rolling back to the default driver'
        if (Reset-Device $d.InstanceId) { $exitCode = [Math]::Max($exitCode, 1) }
        else { $exitCode = 4 }      # the rollback failed too
    }
}

if ($exitCode) { exit $exitCode }
Write-Log 'OK'
exit 0
