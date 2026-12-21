using System.Diagnostics;
using System.Runtime.CompilerServices;

namespace BetterBTD.Tests.RobotControl;

public sealed class DoubleCashQueueTests
{
    [Fact]
    public async Task Queue_StopsDefeatRetryAndWaitsForCancellationBeforeNextMap()
    {
        var directory = Directory.CreateTempSubdirectory("double-cash-test-");
        try
        {
            var script = Path.Combine(directory.FullName, "test.ps1");
            await File.WriteAllTextAsync(script, """
                param($Runner)
                $ErrorActionPreference = 'Stop'
                $env:LOCALAPPDATA = $PSScriptRoot
                $null = New-Item -ItemType Directory -Path BetterBTD,Bindings,Assets
                '{"ScriptExperienceModeName":"Apply"}' | Set-Content BetterBTD/appsettings.json
                $slots = [ordered]@{'collection/simple/Map1'='ignored'}
                1..13 | ForEach-Object {
                    $id = $_.ToString('x32')
                    $slots["collection/double-cash/Map$_"] = $id
                    '{"instructions":[{}]}' | Set-Content "Assets/$id.btd"
                }
                @{Bindings=$slots} | ConvertTo-Json | Set-Content Bindings/collection.json
                $mock = @{starts=0; cancels=0; polls=0; busy=$false; page='victory_stats'}
                function Start-Sleep {}
                function Invoke-RestMethod {
                    param($Uri,$Body)
                    $path = $Uri.Split('robot-task/')[1]
                    switch -Wildcard ($path) {
                        'status' { return @{runState='Listening'} }
                        'actions' { return @{actions=@(
                            [pscustomobject]@{key='click_control';isImplemented=$true}
                            [pscustomobject]@{key='run_auto_task';isImplemented=$true}
                        )} }
                        'tasks/loopstage' { return @{fields=@{maxRuns=$true}} }
                        'tasks/loopstage/validate' { return @{valid=$true;warnings=@('OverwriteSave')} }
                        'scripts/*' {
                            $n = [Convert]::ToInt32($path.Split('/')[1],16)
                            return @{available=$true;map="Map$n";stepCount=1}
                        }
                        'game' {
                            return @{isFresh=$true; validUntil=[DateTimeOffset]::Now.AddSeconds(2)
                                pageId=$mock.page; controls=@(@{id='next';canClick=$true},@{id='home';canClick=$true})}
                        }
                        'actions/click_control/execute' {
                            if ($mock.busy) { throw 'Input overlap' }
                            $mock.page = if (($Body|ConvertFrom-Json).parameters.controlId -eq 'next') {'victory'} else {'home'}
                            return
                        }
                        'actions/run_auto_task/start' {
                            $options = ($Body|ConvertFrom-Json).parameters.options
                            if ($mock.busy -or $mock.page -ne 'home' -or $options.maxRuns -ne 1) { throw 'Invalid start' }
                            $mock.starts++
                            if ($options.scriptId -ne $mock.starts.ToString('x32')) { throw 'Wrong order' }
                            $mock.busy = $true
                            return @{operationId="op$($mock.starts)"}
                        }
                        'operations/op1/cancel' { $mock.cancels++; return }
                        'operations/op1' {
                            $mock.page = 'defeat'
                            $mock.polls++
                            if ($mock.polls -le 2) { return @{status='Running';data=@{uiState='Defeat';currentRound=42}} }
                            $mock.busy = $false
                            return @{status='Cancelled'}
                        }
                        'operations/op2' { $mock.busy=$false; return @{status='Failed';message='Placement'} }
                        'operations/*' { $mock.busy=$false; return @{status='Completed';data=@{completedStageCount=1}} }
                        default { throw "Unexpected request $path" }
                    }
                }
                $params = @{Library=$PSScriptRoot;OutputDirectory=$PSScriptRoot;Token=(ConvertTo-SecureString 'mock' -AsPlainText -Force)}
                $null = & $Runner @params
                if ($mock.starts) { throw 'Preflight started a game' }
                & $Runner @params -Run
                $rows = Import-Csv results.csv
                if ($mock.cancels -ne 1 -or $rows.Count -ne 13 -or $rows[0].Round -ne 42 -or
                    $rows[0].Outcome -ne 'Defeat' -or $rows[1].Outcome -ne 'Failed' -or
                    ($rows | Where-Object Outcome -eq 'Won').Count -ne 11) { throw 'Incorrect outcome' }
                """);
            using var process = Process.Start(new ProcessStartInfo("pwsh")
            {
                WorkingDirectory = directory.FullName,
                ArgumentList = { "-NoProfile", "-NonInteractive", "-File", script, RunnerPath() },
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardError = true
            }) ?? throw new InvalidOperationException("PowerShell did not start.");
            var errors = process.StandardError.ReadToEndAsync();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            try
            {
                await process.WaitForExitAsync(timeout.Token);
            }
            finally
            {
                if (!process.HasExited) process.Kill(entireProcessTree: true);
            }
            Assert.True(process.ExitCode == 0, await errors);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    private static string RunnerPath([CallerFilePath] string file = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file) ?? ".", "../../tools/run-double-cash.ps1"));
}
