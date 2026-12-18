param([switch]$Disable)
$ErrorActionPreference="Stop"
$taskName='AirLyrics - Follow Apple Music'
$target=Join-Path $PSScriptRoot 'AirLyrics.exe'
$svc=New-Object -ComObject 'Schedule.Service'
$svc.Connect()
$root=$svc.GetFolder('\')
$exists=$root.GetTasks(1) | Where-Object { $_.Name -eq $taskName }
if($exists -and ($exists.Definition.Actions.Item(1).Path -ne $target)){ throw "Task belongs to another installation." }
if($Disable) {
    if ($exists) { $root.DeleteTask($taskName,0) }
    return
}
if(!(Test-Path -LiteralPath $target -PathType Leaf)){ throw 'AirLyrics.exe missing.' }
$identity=[System.Security.Principal.WindowsIdentity]::GetCurrent()
$def=$svc.NewTask(0)
$def.RegistrationInfo.Author=$identity.Name
$def.RegistrationInfo.Description="Start the lyric overlay only when Windows launches Apple Music in the current user's session."
$def.Principal.UserId=$identity.Name
$def.Principal.LogonType=3
$def.Principal.RunLevel=0
$def.Settings.ExecutionTimeLimit="PT0S"
$def.Settings.MultipleInstances=2
$def.Settings.DisallowStartIfOnBatteries=$false
$def.Settings.StopIfGoingOnBatteries=$false
$def.Settings.AllowDemandStart=$true
$def.Settings.Enabled=$true
$def.Settings.StartWhenAvailable=$false
$def.Settings.WakeToRun=$false
$trigger=$def.Triggers.Create(0)
$channel="Microsoft-Windows-AppModel-Runtime/Admin"
$xpath="*[System[(EventID=201)] and EventData[Data[@Name='ImageName']='AppleMusic.exe' and Data[@Name='ApplicationName']='AppleInc.AppleMusicWin_nzyj5cx40ttqa!App']]"
$trigger.Subscription="<QueryList><Query Id='0' Path='$channel'><Select Path='$channel'>$xpath</Select></Query></QueryList>"
$trigger.Enabled=$true
$act=$def.Actions.Create(0)
$act.Path=$target
$act.Arguments='--follow'
$act.WorkingDirectory=$PSScriptRoot
$root.RegisterTaskDefinition($taskName,$def,6,$identity.Name,$null,3,$null) | Select-Object Name,Enabled,State
