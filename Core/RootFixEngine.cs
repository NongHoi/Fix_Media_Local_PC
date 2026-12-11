using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace AudioBoostOne.Core;

public sealed class BackupFileInfo
{
    public string FileName { get; init; } = "";
    public string FullPath { get; init; } = "";
    public DateTime CreatedAt { get; init; }
}

public static class RootFixEngine
{
    private const uint INSTALLFLAG_FORCE = 0x00000001;

    [DllImport("newdev.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool UpdateDriverForPlugAndPlayDevices(
        IntPtr hwndParent,
        string HardwareId,
        string FullInfPath,
        uint InstallFlags,
        [MarshalAs(UnmanagedType.Bool)] out bool bRebootRequired);

    public static string BackupFolder
    {
        get
        {
            var dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "AudioBoostOne", "backups");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    public static List<BackupFileInfo> ListBackups()
    {
        if (!Directory.Exists(BackupFolder)) return new();
        return Directory.EnumerateFiles(BackupFolder, "*.reg")
            .Select(p => new FileInfo(p))
            .OrderByDescending(f => f.LastWriteTime)
            .Select(f => new BackupFileInfo
            {
                FileName = f.Name,
                FullPath = f.FullName,
                CreatedAt = f.LastWriteTime
            })
            .ToList();
    }

    /// <summary>
    /// Resets Windows Communications Ducking, Endpoint Master & L/R Balance, Hardware Topology Volumes/Mutes, and all App Audio Sessions (no UAC needed).
    /// </summary>
    public static string FixMixerTopologyAndDucking()
    {
        int actions = 0;

        try
        {
            using var k = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Multimedia\Audio");
            k?.SetValue("UserDuckingPreference", 3, RegistryValueKind.DWord);
            actions++;
        }
        catch { }

        var en = AudioInterop.CreateEnumerator();
        if (en.EnumAudioEndpoints(AudioInterop.EDataFlow.eRender, AudioInterop.DEVICE_STATE_ACTIVE, out var col) == 0)
        {
            col.GetCount(out uint count);
            Guid ctx = Guid.Empty;
            for (uint i = 0; i < count; i++)
            {
                if (col.Item(i, out var dev) != 0) continue;

                try
                {
                    var iidVol = AudioInterop.IID_IAudioEndpointVolume;
                    if (dev.Activate(ref iidVol, AudioInterop.CLSCTX_ALL, IntPtr.Zero, out var vObj) == 0)
                    {
                        var vol = (AudioInterop.IAudioEndpointVolume)vObj;
                        vol.SetMute(false, ref ctx);
                        vol.SetMasterVolumeLevelScalar(1.0f, ref ctx);
                        vol.GetChannelCount(out uint ch);
                        for (uint c = 0; c < ch; c++)
                            vol.SetChannelVolumeLevelScalar(c, 1.0f, ref ctx);
                        actions++;
                    }
                }
                catch { }

                // Reset hardware topology IAudioVolumeLevel / IAudioMute nodes to max (usually 0 dB) & unmuted
                try
                {
                    var gTopo = AudioInterop.IID_IDeviceTopology;
                    if (dev.Activate(ref gTopo, AudioInterop.CLSCTX_ALL, IntPtr.Zero, out var tObj) == 0)
                    {
                        var topo = (AudioInterop.IDeviceTopology)tObj;
                        if (topo.GetConnector(0, out var conn) == 0 &&
                            conn.GetConnectedTo(out var other) == 0 &&
                            other is AudioInterop.IPart part)
                        {
                            ResetTopologyRecursive(part, new HashSet<string>(), 0, ref actions);
                        }
                    }
                }
                catch { }

                // Reset per-app sessions
                try
                {
                    var iidSess = AudioInterop.IID_IAudioSessionManager2;
                    if (dev.Activate(ref iidSess, AudioInterop.CLSCTX_ALL, IntPtr.Zero, out var sObj) == 0)
                    {
                        var mgr = (AudioInterop.IAudioSessionManager2)sObj;
                        if (mgr.GetSessionEnumerator(out var se) == 0 && se.GetCount(out int sc) == 0)
                        {
                            for (int s = 0; s < sc; s++)
                            {
                                if (se.GetSession(s, out IntPtr pSess) != 0 || pSess == IntPtr.Zero) continue;
                                try
                                {
                                    if (Marshal.GetObjectForIUnknown(pSess) is AudioInterop.ISimpleAudioVolume sav)
                                    {
                                        sav.SetMute(false, ref ctx);
                                        sav.SetMasterVolume(1.0f, ref ctx);
                                        actions++;
                                    }
                                }
                                finally { Marshal.Release(pSess); }
                            }
                        }
                    }
                }
                catch { }
            }
        }

        return $"Đã chuẩn hóa {actions} thành phần (Master 100%, L/R cân bằng, Topology 0dB, App Sessions 100%, tắt Ducking).";
    }

    private static void ResetTopologyRecursive(AudioInterop.IPart part, HashSet<string> seen, int depth, ref int actions)
    {
        if (depth > 14) return;
        part.GetGlobalId(out string gid);
        if (string.IsNullOrEmpty(gid) || !seen.Add(gid)) return;

        Guid ctx = Guid.Empty;
        try
        {
            var gVol = AudioInterop.IID_IAudioVolumeLevel;
            if (part.Activate(AudioInterop.CLSCTX_ALL, ref gVol, out var vObj) == 0 && vObj != null)
            {
                var vl = (AudioInterop.IAudioVolumeLevel)vObj;
                vl.GetChannelCount(out uint ch);
                for (uint c = 0; c < ch; c++)
                {
                    vl.GetLevelRange(c, out _, out float mx, out _);
                    vl.GetLevel(c, out float cur);
                    if (cur < mx - 0.5f)
                    {
                        vl.SetLevel(c, mx, ref ctx);
                        actions++;
                    }
                }
            }
        }
        catch { }

        try
        {
            var gMute = AudioInterop.IID_IAudioMute;
            if (part.Activate(AudioInterop.CLSCTX_ALL, ref gMute, out var mObj) == 0 && mObj != null)
            {
                var m = (AudioInterop.IAudioMute)mObj;
                m.GetMute(out bool muted);
                if (muted)
                {
                    m.SetMute(false, ref ctx);
                    actions++;
                }
            }
        }
        catch { }

        if (part.EnumPartsIncoming(out var inc) == 0 && inc != null)
        {
            inc.GetCount(out uint cnt);
            for (uint i = 0; i < cnt; i++)
                if (inc.GetPart(i, out var p) == 0 && p != null)
                    ResetTopologyRecursive(p, seen, depth + 1, ref actions);
        }
        if (part is AudioInterop.IConnector conn && conn.IsConnected(out bool isConn) == 0 && isConn)
        {
            if (conn.GetConnectedTo(out var o) == 0 && o is AudioInterop.IPart op)
                ResetTopologyRecursive(op, seen, depth + 1, ref actions);
        }
    }

    public static string? ExportRegBackup(string regKeyPath, string prefix)
    {
        try
        {
            string file = Path.Combine(BackupFolder, $"{prefix}_{DateTime.Now:yyyyMMdd_HHmmss}.reg");
            var psi = new ProcessStartInfo("reg.exe", $"export \"{regKeyPath}\" \"{file}\" /y")
            {
                CreateNoWindow = true,
                UseShellExecute = false
            };
            using var p = Process.Start(psi);
            p?.WaitForExit(5000);
            return File.Exists(file) ? file : null;
        }
        catch { return null; }
    }

    /// <summary>
    /// Resets Intel SST USB Offload Gain (e.g. -33.88dB -> 0.00dB) and adds connected USB Audio VID/PID to UAOLBlockListedDevices.
    /// </summary>
    public static (bool ok, string msg) FixIntelSstUsbOffloadElevated(UsbIntelSstInfo usb, bool alsoDisableIntcUsb)
    {
        if (string.IsNullOrEmpty(usb.ClassSubkeyPath))
            return (false, "Không tìm thấy driver Intel SST for USB Audio trong hệ thống.");

        ExportRegBackup($@"HKLM\{usb.ClassSubkeyPath}", "IntcUSB_Backup");

        var vidPids = new HashSet<string>(usb.BlockListedDevices, StringComparer.OrdinalIgnoreCase);
        foreach (var v in usb.ActiveUsbAudioVidPids) vidPids.Add(v);
        foreach (var e in usb.OffloadEntries)
            if (!string.IsNullOrEmpty(e.VidPid)) vidPids.Add(e.VidPid);

        string psArray = string.Join(",", vidPids.Select(v => $"'{v.Replace("'", "''")}'"));
        string psScript = BuildUsbFixScript(usb.ClassSubkeyPath, psArray, usb.PnpInstanceId, alsoDisableIntcUsb) + "\nRestart-Service -Name Audiosrv -Force\n";

        bool ok = RunElevatedPowerShell(psScript);
        return ok
            ? (true, $"Đã reset Intel SST USB Gain về 0.00 dB, chặn offload ({string.Join(", ", vidPids)})" + (alsoDisableIntcUsb ? " và tắt Intel SST USB Audio để dùng driver USB gốc." : " và khởi động lại Audiosrv/USB Audio."))
            : (false, "Thao tác bị hủy hoặc thiếu quyền Administrator.");
    }

    public static (bool ok, string msg) SetIntelSstUsbEnabledElevated(string pnpInstanceId, bool enable)
    {
        if (string.IsNullOrEmpty(pnpInstanceId))
            return (false, "Không tìm thấy InstanceId của Intel SST USB Audio.");

        string cmd = enable
            ? $"Enable-PnpDevice -InstanceId '{pnpInstanceId}' -Confirm:$false; Restart-Service -Name Audiosrv -Force"
            : $"Disable-PnpDevice -InstanceId '{pnpInstanceId}' -Confirm:$false; Restart-Service -Name Audiosrv -Force";

        bool ok = RunElevatedPowerShell(cmd);
        return ok
            ? (true, enable ? "Đã bật lại Intel SST for USB Audio." : "Đã tắt Intel SST for USB Audio — tai nghe USB sẽ chạy qua driver Windows USB Audio gốc (cắm lại USB nếu chưa tự nhận).")
            : (false, "Thao tác bị hủy hoặc thiếu quyền Administrator.");
    }

    public static (bool ok, string msg) InstallCodecOemDriverElevated(CodecDriverAudit audit, DriverMatchCandidate candidate)
    {
        if (string.IsNullOrEmpty(audit.PrimaryHardwareId) || !File.Exists(candidate.FullInfPath))
            return (false, "Thiếu Hardware ID hoặc file INF.");

        if (!string.IsNullOrEmpty(audit.ActiveClassKey))
            ExportRegBackup($@"HKLM\SYSTEM\CurrentControlSet\Control\Class\{audit.ActiveClassKey}", "RealtekClass_Backup");

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = Environment.ProcessPath ?? Process.GetCurrentProcess().MainModule!.FileName,
                Arguments = $"--install-driver \"{audit.PrimaryHardwareId}\" \"{candidate.FullInfPath}\"",
                Verb = "runas",
                UseShellExecute = true
            };
            using var p = Process.Start(psi);
            p?.WaitForExit(30000);
            if (p != null && p.ExitCode == 0)
            {
                return (true, $"Đã cài đặt driver OEM '{candidate.InfFileName}' ({candidate.DriverVersion}) cho '{audit.PrimaryHardwareId}'. Hãy bấm Quét lại (nếu chưa có tiếng ngay, nên khởi động lại máy).");
            }
            if (p != null && p.ExitCode == 3010)
            {
                return (true, $"Đã cài đặt driver OEM '{candidate.InfFileName}' ({candidate.DriverVersion}). Windows yêu cầu khởi động lại máy để hoàn tất chuyển đổi driver.");
            }
            return (false, $"Cài đặt driver thất bại (ExitCode={p?.ExitCode}).");
        }
        catch (Exception ex)
        {
            return (false, "Không thể chạy quyền Administrator: " + ex.Message);
        }
    }

    /// <summary>
    /// Executed inside elevated child process via --install-driver
    /// </summary>
    public static int RunDriverInstallMode(string hardwareId, string fullInfPath)
    {
        bool ok = UpdateDriverForPlugAndPlayDevices(IntPtr.Zero, hardwareId, fullInfPath, INSTALLFLAG_FORCE, out bool reboot);
        if (!ok)
        {
            int err = Marshal.GetLastWin32Error();
            return err == 0 ? 1 : err;
        }
        return reboot ? 3010 : 0;
    }

    public static (bool ok, string msg) SetEndpointSysFxDisabledElevated(EndpointDeepInfo ep, bool disableSysFx)
    {
        ExportRegBackup($@"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Render\{ep.GuidKey}\FxProperties", $"FxProps_{ep.GuidKey}");
        int val = disableSysFx ? 1 : 0;
        string script = $@"
$fx = 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Render\{ep.GuidKey}\FxProperties'
Set-ItemProperty -Path $fx -Name '{{1da5d803-d492-4edd-8c23-e0c0ffee7f0e}},5' -Value {val} -Type DWord
Restart-Service -Name Audiosrv -Force
";
        bool ok = RunElevatedPowerShell(script);
        return ok
            ? (true, $"Đã {(disableSysFx ? "TẮT" : "BẬT lại")} OEM Audio Enhancements (SysFx) trên '{ep.FriendlyName}' và khởi động lại Audiosrv.")
            : (false, "Thao tác bị hủy hoặc thiếu quyền Administrator.");
    }

    /// <summary>
    /// Fixes distorted/hollow/clipping audio after volume recovery:
    /// - Disables Windows Sonic / Spatial Sound on all active physical endpoints
    /// - Sets Disable_SysFx = 1 on all active physical endpoints (bypasses WM Home Theater / DTS Room+TruBass+MBRL)
    /// - Cleans leftover Equalizer APO config include if any, unmutes and ensures safe audible volume if at 0-2%
    /// - Restarts Audiosrv
    /// </summary>
    public static (bool ok, string msg) CleanAudioQualityElevated(DeepSystemReport report)
    {
        var physicals = report.Endpoints.Where(e => !e.IsVirtual).ToList();
        foreach (var ep in physicals)
        {
            ExportRegBackup($@"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Render\{ep.GuidKey}\Properties", $"Props_{ep.GuidKey}");
            ExportRegBackup($@"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Render\{ep.GuidKey}\FxProperties", $"FxProps_{ep.GuidKey}");
        }

        string script = BuildCleanAllActiveEndpointsScript(disableSysFx: true, disableSpatial: true, cleanEqApo: true) +
                        "\nRestart-Service -Name Audiosrv -Force\n";

        bool ok = RunElevatedPowerShell(script);
        if (!ok)
            return (false, "Thao tác bị hủy hoặc thiếu quyền Administrator.");

        // Unmute & lift from 0-2% to comfortable 25% if muted/near-zero so user can hear clean output immediately
        var en = AudioInterop.CreateEnumerator();
        Guid ctx = Guid.Empty;
        if (en.EnumAudioEndpoints(AudioInterop.EDataFlow.eRender, AudioInterop.DEVICE_STATE_ACTIVE, out var col) == 0)
        {
            col.GetCount(out uint count);
            for (uint i = 0; i < count; i++)
            {
                if (col.Item(i, out var dev) != 0) continue;
                try
                {
                    var iidVol = AudioInterop.IID_IAudioEndpointVolume;
                    if (dev.Activate(ref iidVol, AudioInterop.CLSCTX_ALL, IntPtr.Zero, out var vObj) == 0)
                    {
                        var vol = (AudioInterop.IAudioEndpointVolume)vObj;
                        vol.SetMute(false, ref ctx);
                        vol.GetMasterVolumeLevelScalar(out float cur);
                        if (cur < 0.05f) vol.SetMasterVolumeLevelScalar(0.25f, ref ctx);
                    }
                }
                catch { }
            }
        }

        return (true, "Đã tắt Windows Sonic / Spatial Sound, bật Bypass SysFx (tắt WM Home Theater & DTS APO gây méo tiếng) và khởi động lại Windows Audio.");
    }

    private static string BuildCleanAllActiveEndpointsScript(bool disableSysFx, bool disableSpatial, bool cleanEqApo)
    {
        return $@"
Get-ChildItem 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Render' | ForEach-Object {{
  $state = (Get-ItemProperty $_.PSPath -ErrorAction SilentlyContinue).DeviceState
  if ($state -eq 1) {{
    $propsPath = Join-Path $_.PSPath 'Properties'
    $fxPath = Join-Path $_.PSPath 'FxProperties'
    $props = Get-ItemProperty $propsPath -ErrorAction SilentlyContinue
    $desc = $props.'{{b3f8fa53-0004-438e-9003-51a46e139bfc}},6'
    if ($desc -notmatch 'FxSound|VB-Audio|Krisp|Virtual|NVIDIA') {{
      if ({(disableSysFx ? "$true" : "$false")} -and (Test-Path $fxPath)) {{
        Set-ItemProperty -Path $fxPath -Name '{{1da5d803-d492-4edd-8c23-e0c0ffee7f0e}},5' -Value 1 -Type DWord
      }}
      if ({(cleanEqApo ? "$true" : "$false")} -and (Test-Path $fxPath)) {{
        $fx = Get-ItemProperty $fxPath -ErrorAction SilentlyContinue
        if ($fx.'{{d04e05a6-594b-4fb6-a80d-01af5eed7d1d}},5' -match 'EACD2258') {{
          Remove-ItemProperty -Path $fxPath -Name '{{d04e05a6-594b-4fb6-a80d-01af5eed7d1d}},5' -ErrorAction SilentlyContinue
        }}
        if ($fx.'{{d04e05a6-594b-4fb6-a80d-01af5eed7d1d}},7' -match 'EC1CC9CE') {{
          Remove-ItemProperty -Path $fxPath -Name '{{d04e05a6-594b-4fb6-a80d-01af5eed7d1d}},7' -ErrorAction SilentlyContinue
        }}
        $child = ""HKLM:\SOFTWARE\EqualizerAPO\Child APOs\$($_.PSChildName)""
        if (Test-Path $child) {{ Remove-Item -Path $child -Recurse -ErrorAction SilentlyContinue }}
      }}
      if ({(disableSpatial ? "$true" : "$false")} -and (Test-Path $propsPath)) {{
        $sp = $props.'{{908dba32-edff-4c28-8e45-c918561f6748}},2'
        if ($sp -is [byte[]] -and $sp.Length -ge 40) {{
          for ($i = 12; $i -lt $sp.Length; $i++) {{ $sp[$i] = 0 }}
          Set-ItemProperty -Path $propsPath -Name '{{908dba32-edff-4c28-8e45-c918561f6748}},2' -Value $sp -Type Binary
        }}
        $fd = $props.'{{fd8a7b27-0b18-4025-ab1c-bdd6b32e1604}},2'
        if ($fd -is [byte[]] -and $fd.Length -gt 9) {{
          $off = [byte[]](0x41,0x00,0x00,0x00,0x01,0x00,0x00,0x00,0x00)
          Set-ItemProperty -Path $propsPath -Name '{{fd8a7b27-0b18-4025-ab1c-bdd6b32e1604}},2' -Value $off -Type Binary
        }}
      }}
    }}
  }}
}}
";
    }

    public static (bool ok, string msg) CleanEqualizerApoHooksElevated(IEnumerable<EndpointDeepInfo> endpoints)
    {
        var sb = new StringBuilder();
        foreach (var ep in endpoints)
        {
            ExportRegBackup($@"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Render\{ep.GuidKey}\FxProperties", $"FxProps_{ep.GuidKey}");
            ExportRegBackup($@"HKLM\SOFTWARE\EqualizerAPO\Child APOs\{ep.GuidKey}", $"EqAPO_{ep.GuidKey}");
            sb.AppendLine($@"
$fx = 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Render\{ep.GuidKey}\FxProperties'
if (Test-Path $fx) {{
  $k5 = (Get-ItemProperty $fx -ErrorAction SilentlyContinue).'{{d04e05a6-594b-4fb6-a80d-01af5eed7d1d}},5'
  $k7 = (Get-ItemProperty $fx -ErrorAction SilentlyContinue).'{{d04e05a6-594b-4fb6-a80d-01af5eed7d1d}},7'
  if ($k5 -match 'EACD2258') {{ Remove-ItemProperty -Path $fx -Name '{{d04e05a6-594b-4fb6-a80d-01af5eed7d1d}},5' -ErrorAction SilentlyContinue }}
  if ($k7 -match 'EC1CC9CE') {{ Remove-ItemProperty -Path $fx -Name '{{d04e05a6-594b-4fb6-a80d-01af5eed7d1d}},7' -ErrorAction SilentlyContinue }}
}}
Remove-Item -Path 'HKLM:\SOFTWARE\EqualizerAPO\Child APOs\{ep.GuidKey}' -Recurse -ErrorAction SilentlyContinue
");
        }
        sb.AppendLine("Restart-Service -Name Audiosrv -Force");
        bool ok = RunElevatedPowerShell(sb.ToString());
        return ok
            ? (true, "Đã gỡ bỏ sạch các hook LFX/GFX của Equalizer APO trên thiết bị vật lý (đã backup .reg trước đó) và khởi động lại Audiosrv.")
            : (false, "Thao tác bị hủy hoặc thiếu quyền Administrator.");
    }

    /// <summary>
    /// Executes all safe root-cause fixes in a single coordinated sequence:
    /// 1. Export full .reg backups
    /// 2. Fix Mixer/Topology/Sessions/Ducking
    /// 3. Reset IntcUSB Gain=0dB + UAOLBlockListedDevices
    /// 4. Clean broken EqualizerAPO LFX/GFX hooks + disable OEM SysFx if requested
    /// 5. Update mismatched Realtek driver if needed
    /// </summary>
    public static (bool ok, string msg) FixAllRootCauses(
        DeepSystemReport report,
        bool disableIntcSstUsb,
        bool disableOemSysFxOnAll,
        bool cleanEqApoHooks,
        bool updateRealtekOemDriver)
    {
        var log = new List<string>();

        // Step 1: Non-elevated mixer/topology/ducking fix
        log.Add(FixMixerTopologyAndDucking());

        // Step 2: Backups
        if (!string.IsNullOrEmpty(report.UsbSst.ClassSubkeyPath))
            ExportRegBackup($@"HKLM\{report.UsbSst.ClassSubkeyPath}", "AllFix_IntcUSB");
        foreach (var ep in report.Endpoints.Where(e => !e.IsVirtual))
            ExportRegBackup($@"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Render\{ep.GuidKey}\FxProperties", $"AllFix_Fx_{ep.GuidKey}");

        // Step 3: Build single elevated PowerShell script for registry + USB + APO + Audiosrv
        var sb = new StringBuilder();
        if (!string.IsNullOrEmpty(report.UsbSst.ClassSubkeyPath))
        {
            var vidPids = new HashSet<string>(report.UsbSst.BlockListedDevices, StringComparer.OrdinalIgnoreCase);
            foreach (var v in report.UsbSst.ActiveUsbAudioVidPids) vidPids.Add(v);
            foreach (var e in report.UsbSst.OffloadEntries)
                if (!string.IsNullOrEmpty(e.VidPid)) vidPids.Add(e.VidPid);
            string psArray = string.Join(",", vidPids.Select(v => $"'{v.Replace("'", "''")}'"));
            sb.AppendLine(BuildUsbFixScript(report.UsbSst.ClassSubkeyPath, psArray, report.UsbSst.PnpInstanceId, disableIntcSstUsb));
        }

        foreach (var ep in report.Endpoints.Where(e => !e.IsVirtual))
        {
            if (cleanEqApoHooks)
            {
                sb.AppendLine($@"
$fx = 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Render\{ep.GuidKey}\FxProperties'
if (Test-Path $fx) {{
  $k5 = (Get-ItemProperty $fx -ErrorAction SilentlyContinue).'{{d04e05a6-594b-4fb6-a80d-01af5eed7d1d}},5'
  $k7 = (Get-ItemProperty $fx -ErrorAction SilentlyContinue).'{{d04e05a6-594b-4fb6-a80d-01af5eed7d1d}},7'
  if ($k5 -match 'EACD2258') {{ Remove-ItemProperty -Path $fx -Name '{{d04e05a6-594b-4fb6-a80d-01af5eed7d1d}},5' -ErrorAction SilentlyContinue }}
  if ($k7 -match 'EC1CC9CE') {{ Remove-ItemProperty -Path $fx -Name '{{d04e05a6-594b-4fb6-a80d-01af5eed7d1d}},7' -ErrorAction SilentlyContinue }}
}}
Remove-Item -Path 'HKLM:\SOFTWARE\EqualizerAPO\Child APOs\{ep.GuidKey}' -Recurse -ErrorAction SilentlyContinue
");
            }

            if (disableOemSysFxOnAll)
            {
                sb.AppendLine($@"
$fx2 = 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Render\{ep.GuidKey}\FxProperties'
if (Test-Path $fx2) {{
  Set-ItemProperty -Path $fx2 -Name '{{1da5d803-d492-4edd-8c23-e0c0ffee7f0e}},5' -Value 1 -Type DWord
}}
");
            }
        }

        sb.AppendLine("Restart-Service -Name Audiosrv -Force");
        bool regOk = RunElevatedPowerShell(sb.ToString());
        if (!regOk)
            return (false, "Đã chuẩn hóa Mixer/Ducking, nhưng thao tác Registry/USB bị hủy hoặc thiếu quyền Administrator.");

        log.Add("Đã reset USB Offload Gain = 0 dB, cập nhật UAOLBlockList, dọn APO & restart Audiosrv.");

        if (updateRealtekOemDriver && report.CodecAudit.IsMismatchedOldGeneric && report.CodecAudit.BetterOemCandidates.Count > 0)
        {
            var best = report.CodecAudit.BetterOemCandidates[0];
            var (drvOk, drvMsg) = InstallCodecOemDriverElevated(report.CodecAudit, best);
            log.Add(drvMsg);
        }

        // Step 4: Apply Spatial OFF & Disable_SysFx = 1 dynamically onto ANY newly enumerated endpoint GUIDs
        if (disableOemSysFxOnAll || cleanEqApoHooks)
        {
            System.Threading.Thread.Sleep(1200);
            string postScript = BuildCleanAllActiveEndpointsScript(disableOemSysFxOnAll, disableSpatial: true, cleanEqApoHooks) +
                                "\nRestart-Service -Name Audiosrv -Force\n";
            RunElevatedPowerShell(postScript);
        }

        return (true, string.Join(" ", log));
    }

    public static (bool ok, string msg) RestoreBackupElevated(string regFilePath)
    {
        if (!File.Exists(regFilePath)) return (false, "Không tìm thấy file backup.");
        string script = $@"
reg.exe import '{regFilePath.Replace("'", "''")}'
Restart-Service -Name Audiosrv -Force
";
        bool ok = RunElevatedPowerShell(script);
        return ok
            ? (true, $"Đã khôi phục Registry từ '{Path.GetFileName(regFilePath)}' và khởi động lại Audiosrv.")
            : (false, "Khôi phục thất bại hoặc đã hủy UAC.");
    }

    private static string BuildUsbFixScript(string classSubkeyPath, string psArray, string pnpInstanceId, bool disableIntcUsb)
    {
        var sb = new StringBuilder();
        sb.AppendLine($@"
$cls = 'HKLM:\{classSubkeyPath}'
$gs = Join-Path $cls 'GlobalSettings'
if (-not (Test-Path $gs)) {{ New-Item -Path $gs -Force | Out-Null }}
$blk = @({psArray}) | Where-Object {{ $_ -ne '' }} | Select-Object -Unique
if ($blk.Count -gt 0) {{
  Set-ItemProperty -Path $gs -Name 'UAOLBlockListedDevices' -Value ([string[]]$blk) -Type MultiString
}}
Get-ChildItem $cls | Where-Object {{ $_.PSChildName -like 'Device_*' }} | ForEach-Object {{
  $p = Get-ItemProperty $_.PSPath -ErrorAction SilentlyContinue
  if ($null -ne $p.Gain) {{ Set-ItemProperty -Path $_.PSPath -Name 'Gain' -Value ([byte[]](0,0,0,0)) -Type Binary }}
  if ($null -ne $p.Mute) {{ Set-ItemProperty -Path $_.PSPath -Name 'Mute' -Value ([byte[]](0,0,0,0)) -Type Binary }}
}}
");
        if (!string.IsNullOrEmpty(pnpInstanceId))
        {
            if (disableIntcUsb)
            {
                sb.AppendLine($"Disable-PnpDevice -InstanceId '{pnpInstanceId}' -Confirm:$false -ErrorAction SilentlyContinue");
            }
            else
            {
                sb.AppendLine($"Disable-PnpDevice -InstanceId '{pnpInstanceId}' -Confirm:$false -ErrorAction SilentlyContinue");
                sb.AppendLine("Start-Sleep -Milliseconds 600");
                sb.AppendLine($"Enable-PnpDevice -InstanceId '{pnpInstanceId}' -Confirm:$false -ErrorAction SilentlyContinue");
            }
        }
        return sb.ToString();
    }

    private static bool RunElevatedPowerShell(string script)
    {
        try
        {
            string tmp = Path.Combine(Path.GetTempPath(), $"audiofix_{Guid.NewGuid():N}.ps1");
            File.WriteAllText(tmp, script, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
            var psi = new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = $"-NoProfile -ExecutionPolicy Bypass -File \"{tmp}\"",
                Verb = "runas",
                UseShellExecute = true,
                WindowStyle = ProcessWindowStyle.Hidden
            };
            using var p = Process.Start(psi);
            p?.WaitForExit(30000);
            try { File.Delete(tmp); } catch { }
            return p != null && p.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }
}

