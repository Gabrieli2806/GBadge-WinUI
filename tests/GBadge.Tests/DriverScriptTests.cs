using System.Diagnostics;

namespace GBadge.Tests;

/// <summary>
/// Whether Tools\pl2303-driver.ps1 notices that pnputil failed. The script itself is never run: its functions are
/// taken out of it with the PowerShell parser, and pnputil is a made-up .cmd that only writes down its arguments.
/// </summary>
public sealed class DriverScriptTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("gbadge-tests-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private (string Output, string Calls) Restore(int removeCode, int scanCode)
    {
        var fake = Path.Combine(_folder, "fake-pnputil.cmd");
        var calls = Path.Combine(_folder, "calls.txt");
        File.WriteAllText(fake, $"""
            @echo off
            echo %1>>"{calls}"
            if "%1"=="/remove-device" exit /b {removeCode}
            exit /b {scanCode}
            """);
        var harness = Path.Combine(_folder, "harness.ps1");
        File.WriteAllText(harness, """
            param([string]$Script, [string]$Fake)
            $ErrorActionPreference = 'Stop'
            $LogPath = $null
            $tokens = $null; $errors = $null
            $ast = [System.Management.Automation.Language.Parser]::ParseFile($Script, [ref]$tokens, [ref]$errors)
            if ($errors) { throw "$errors" }
            $wanted = 'Write-Log', 'Invoke-PnpUtil', 'Reset-Device', 'Restore-DefaultDriver'
            $functions = $ast.FindAll({ param($n) $n -is [System.Management.Automation.Language.FunctionDefinitionAst] }, $false) |
                Where-Object Name -in $wanted
            if (@($functions).Count -ne $wanted.Count) { throw 'the script no longer has the functions under test' }
            foreach ($f in $functions) { . ([scriptblock]::Create($f.Extent.Text)) }
            $PnpUtil = $Fake
            "code=$(Restore-DefaultDriver @('FAKE\DEVICE'))"
            """);

        var start = new ProcessStartInfo("powershell.exe") { RedirectStandardOutput = true, CreateNoWindow = true, UseShellExecute = false };
        foreach (var a in new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File", harness,
            "-Script", Path.Combine(AppContext.BaseDirectory, "Fixtures", "pl2303-driver.ps1"), "-Fake", fake })
            start.ArgumentList.Add(a);
        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        return (output, File.Exists(calls) ? File.ReadAllText(calls) : "");
    }

    [Theory]
    [InlineData(0, 0, 0)]
    [InlineData(3010, 0, 0)]     // done, but Windows wants a restart
    [InlineData(5, 0, 1)]
    [InlineData(0, 5, 1)]
    public void Going_back_to_prolific_fails_when_pnputil_does(int removeCode, int scanCode, int expected)
    {
        var (output, calls) = Restore(removeCode, scanCode);

        Assert.Contains($"code={expected}", output);
        Assert.Contains("/remove-device", calls);
        Assert.Equal(expected == 1, output.Contains("ERROR: pnputil"));
    }
}
