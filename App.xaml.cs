using System;
using System.IO;
using System.Text;
using System.Windows;
using AudioBoostOne.Core;

namespace AudioBoostOne;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        // Elevated driver install helper mode
        if (e.Args.Length >= 3 && e.Args[0].Equals("--install-driver", StringComparison.OrdinalIgnoreCase))
        {
            int code = RootFixEngine.RunDriverInstallMode(e.Args[1], e.Args[2]);
            Shutdown(code);
            return;
        }

        // Deep forensics CLI verification mode
        if (Array.Exists(e.Args, a => a.Equals("--verify", StringComparison.OrdinalIgnoreCase)))
        {
            RunDeepVerify();
            Shutdown(0);
            return;
        }

        base.OnStartup(e);
        var win = new MainWindow();
        MainWindow = win;
        win.Show();
    }

    private static void RunDeepVerify()
    {
        var r = DeepForensicsService.ScanDeep();
        var sb = new StringBuilder();
        sb.AppendLine($"ScannedAt: {r.ScannedAt:O}");
        sb.AppendLine($"Services: Audiosrv={r.AudiosrvStatus}, IntelSST={r.IntelAudioServiceStatus}, Realtek={r.RealtekServiceStatus}, Ducking={r.UserDuckingPreference}, EqApoPreamp={r.EqApoPreampDb}");

        sb.AppendLine($"--- Endpoints ({r.Endpoints.Count}) ---");
        foreach (var ep in r.Endpoints)
        {
            sb.AppendLine($"  {ep.FriendlyName} [{ep.ConnectionType}] Master={ep.MasterScalar:P0} ({ep.MasterDb:F2}dB) Format={ep.MixFormatText} Spatial={ep.SpatialName} DisableSysFx={ep.DisableSysFx} BrokenEqHook={ep.HasBrokenEqApoHook} APO={ep.ApoSummary}");
        }

        sb.AppendLine($"--- Intel SST USB Offload ({r.UsbSst.InfName} {r.UsbSst.DriverVersion}, PnPEnabled={r.UsbSst.IsPnpEnabled}) ---");
        sb.AppendLine($"  ActiveUsbVidPids: {string.Join(", ", r.UsbSst.ActiveUsbAudioVidPids)}");
        sb.AppendLine($"  UAOLBlockList: {string.Join(", ", r.UsbSst.BlockListedDevices)}");
        foreach (var u in r.UsbSst.OffloadEntries)
        {
            sb.AppendLine($"  {u.SubkeyName} ({u.VidPid}): Gain={u.GainDb:F3} dB [{u.RawGainHex}] Muted={u.Muted}");
        }

        sb.AppendLine($"--- Codec Driver Audit ---");
        sb.AppendLine($"  HWID={r.CodecAudit.PrimaryHardwareId} | Active={r.CodecAudit.ActiveInf} v{r.CodecAudit.ActiveVersion} ({r.CodecAudit.ActiveDate}) | Mismatched={r.CodecAudit.IsMismatchedOldGeneric}");
        foreach (var c in r.CodecAudit.BetterOemCandidates)
        {
            sb.AppendLine($"  OEM Candidate: {c.InfFileName} v{c.DriverVersion} ({c.DriverDate}) - {c.Description}");
        }

        sb.AppendLine($"--- DTS Attenuation Params ({r.DtsAttenuationParams.Count}) ---");
        foreach (var d in r.DtsAttenuationParams)
            sb.AppendLine($"  {d.KeyName}: {d.Value}");

        sb.AppendLine($"--- Root-Cause Findings ({r.Findings.Count}) ---");
        foreach (var f in r.Findings)
            sb.AppendLine($"  [{f.Severity}] [{f.Layer}] {f.Title} | {f.Detail}");

        File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "verify_output.txt"), sb.ToString(), Encoding.UTF8);
    }
}
