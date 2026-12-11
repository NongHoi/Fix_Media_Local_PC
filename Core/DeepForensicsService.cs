using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace AudioBoostOne.Core;

public sealed class ApoSlotEntry
{
    public string SlotName { get; init; } = "";
    public string Clsid { get; init; } = "";
    public string ClassName { get; init; } = "";
    public string DllPath { get; init; } = "";
}

public sealed class TopologyNodeInfo
{
    public string EndpointName { get; init; } = "";
    public string NodeName { get; init; } = "";
    public string Details { get; init; } = "";
    public bool HasAttenuationOrMute { get; init; }
}

public sealed class EndpointDeepInfo
{
    public string Id { get; init; } = "";
    public string GuidKey { get; init; } = "";
    public string FriendlyName { get; init; } = "";
    public string InterfaceDesc { get; init; } = "";
    public string ConnectionType { get; init; } = "";
    public float MasterScalar { get; init; }
    public float MasterDb { get; init; }
    public float LeftScalar { get; init; } = 1f;
    public float RightScalar { get; init; } = 1f;
    public bool IsMuted { get; init; }
    public bool IsDefaultConsole { get; init; }
    public bool IsVirtual { get; init; }
    public bool? DisableSysFx { get; init; }
    public bool SpatialSoundEnabled { get; init; }
    public string SpatialName { get; init; } = "Tắt";
    public string MixFormatText { get; init; } = "";
    public List<ApoSlotEntry> ApoSlots { get; init; } = new();
    public string ApoSummary { get; init; } = "";
    public bool HasBrokenEqApoHook { get; init; }
    public string? PnpDriverRef { get; init; }
}

public sealed class UsbOffloadEntry
{
    public string SubkeyName { get; init; } = "";
    public string VidPid { get; init; } = "";
    public float? GainDb { get; init; }
    public string RawGainHex { get; init; } = "";
    public bool? Muted { get; init; }
    public bool IsRenderSlot => SubkeyName.EndsWith("_1", StringComparison.OrdinalIgnoreCase);
    public bool IsAttenuated => GainDb.HasValue && GainDb.Value < -1.0f;
}

public sealed class UsbIntelSstInfo
{
    public string? ClassSubkeyPath { get; init; }
    public string DriverVersion { get; init; } = "";
    public string InfName { get; init; } = "";
    public string PnpInstanceId { get; init; } = "";
    public bool IsPnpEnabled { get; init; }
    public List<string> BlockListedDevices { get; init; } = new();
    public List<string> ActiveUsbAudioVidPids { get; init; } = new();
    public List<UsbOffloadEntry> OffloadEntries { get; init; } = new();
}

public sealed class DriverMatchCandidate
{
    public string InfFileName { get; init; } = "";
    public string FullInfPath { get; init; } = "";
    public string DriverVersion { get; init; } = "";
    public string DriverDate { get; init; } = "";
    public string Description { get; init; } = "";
    public bool ExactSubsystemMatch { get; init; }
}

public sealed class CodecDriverAudit
{
    public string PnpInstanceId { get; init; } = "";
    public string PrimaryHardwareId { get; init; } = "";
    public string ActiveClassKey { get; init; } = "";
    public string ActiveInf { get; init; } = "";
    public string ActiveVersion { get; init; } = "";
    public string ActiveDate { get; init; } = "";
    public string ActiveDesc { get; init; } = "";
    public List<DriverMatchCandidate> BetterOemCandidates { get; init; } = new();
    public bool IsMismatchedOldGeneric { get; init; }
}

public sealed class DtsParamInfo
{
    public string KeyName { get; init; } = "";
    public string Value { get; init; } = "";
}

public sealed class AudioSessionInfo
{
    public string EndpointName { get; init; } = "";
    public uint ProcessId { get; init; }
    public string ProcessName { get; init; } = "";
    public float VolumeScalar { get; init; }
    public bool IsMuted { get; init; }
    public int State { get; init; }
}

public sealed class RootCauseFinding
{
    public string Severity { get; init; } = "INFO"; // CRITICAL, HIGH, WARNING, OK
    public string Layer { get; init; } = "";
    public string Title { get; init; } = "";
    public string Detail { get; init; } = "";
    public string FixHint { get; init; } = "";
}

public sealed class DeepSystemReport
{
    public DateTime ScannedAt { get; init; } = DateTime.Now;
    public List<EndpointDeepInfo> Endpoints { get; init; } = new();
    public List<TopologyNodeInfo> TopologyNodes { get; init; } = new();
    public List<AudioSessionInfo> Sessions { get; init; } = new();
    public UsbIntelSstInfo UsbSst { get; set; } = new();
    public CodecDriverAudit CodecAudit { get; set; } = new();
    public List<DtsParamInfo> DtsAttenuationParams { get; init; } = new();
    public bool EqApoInstalled { get; init; }
    public float? EqApoPreampDb { get; set; }
    public bool DisableProtectedAudioDg { get; set; }
    public int UserDuckingPreference { get; set; } = -1;
    public string AudiosrvStatus { get; set; } = "";
    public string IntelAudioServiceStatus { get; set; } = "";
    public string RealtekServiceStatus { get; set; } = "";
    public List<RootCauseFinding> Findings { get; init; } = new();
}

public static class DeepForensicsService
{
    private const string AudioClassPath = @"SYSTEM\CurrentControlSet\Control\Class\{4d36e96c-e325-11ce-bfc1-08002be10318}";
    private const string EqApoLfxGuid = "{EACD2258-FCAC-4FF4-B36D-419E924A6D79}";
    private const string EqApoGfxGuid = "{EC1CC9CE-FAED-4822-828A-82A81A6F018F}";

    public static DeepSystemReport ScanDeep()
    {
        var report = new DeepSystemReport
        {
            EqApoInstalled = File.Exists(@"C:\Program Files\EqualizerAPO\EqualizerAPO.dll"),
            AudiosrvStatus = AudioInterop.GetServiceStatus("Audiosrv"),
            IntelAudioServiceStatus = AudioInterop.GetServiceStatus("IntelAudioService"),
            RealtekServiceStatus = AudioInterop.GetServiceStatus("RtkAudioUniversalService")
        };

        // 1. Ducking & Protected AudioDG
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Multimedia\Audio");
            if (k?.GetValue("UserDuckingPreference") is int d) report.UserDuckingPreference = d;
        }
        catch { }

        try
        {
            using var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Audio");
            if (k?.GetValue("DisableProtectedAudioDG") is int dp) report.DisableProtectedAudioDg = dp != 0;
        }
        catch { }

        // 2. Equalizer APO config Preamp
        try
        {
            string cfg = @"C:\Program Files\EqualizerAPO\config\config.txt";
            if (File.Exists(cfg))
            {
                foreach (var line in File.ReadAllLines(cfg))
                {
                    var m = Regex.Match(line.Trim(), @"^Preamp:\s*([+-]?\d+(?:\.\d+)?(?:[eE][+-]?\d+)?)\s*dB", RegexOptions.IgnoreCase);
                    if (m.Success && float.TryParse(m.Groups[1].Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float db))
                        report.EqApoPreampDb = db;
                }
            }
        }
        catch { }

        // 3. CoreAudio Endpoints, Hardware Topology, Sessions
        ScanCoreAudio(report);

        // 4. Deep Intel SST USB Audio Offload Audit
        report.UsbSst = ScanIntelSstUsb();

        // 5. Realtek Codec Driver vs DriverStore Audit
        report.CodecAudit = ScanCodecDriver();

        // 6. DTS APO4x Attenuation Params Audit
        ScanDtsParams(report.DtsAttenuationParams);

        // 7. Synthesize Root-Cause Findings
        AnalyzeFindings(report);

        return report;
    }

    private static void ScanCoreAudio(DeepSystemReport report)
    {
        var en = AudioInterop.CreateEnumerator();
        string? defId = null;
        if (en.GetDefaultAudioEndpoint(AudioInterop.EDataFlow.eRender, AudioInterop.ERole.eConsole, out var defDev) == 0)
            defDev.GetId(out defId);

        if (en.EnumAudioEndpoints(AudioInterop.EDataFlow.eRender, AudioInterop.DEVICE_STATE_ACTIVE, out var col) != 0)
            return;

        col.GetCount(out uint count);
        for (uint i = 0; i < count; i++)
        {
            if (col.Item(i, out var dev) != 0) continue;
            dev.GetId(out string id);
            string guidKey = ExtractGuidKey(id);

            string friendly = "(Unknown)";
            string ifDesc = "";
            if (dev.OpenPropertyStore(AudioInterop.STGM_READ, out var ps) == 0)
            {
                friendly = AudioInterop.GetStringProperty(ps, AudioInterop.PKEY_Device_FriendlyName) ?? friendly;
                ifDesc = AudioInterop.GetStringProperty(ps, AudioInterop.PKEY_DeviceInterface_FriendlyName) ?? "";
            }

            float scalar = 1f, db = 0f, left = 1f, right = 1f;
            bool mute = false;
            try
            {
                var iidVol = AudioInterop.IID_IAudioEndpointVolume;
                if (dev.Activate(ref iidVol, AudioInterop.CLSCTX_ALL, IntPtr.Zero, out var vObj) == 0)
                {
                    var vol = (AudioInterop.IAudioEndpointVolume)vObj;
                    vol.GetMasterVolumeLevelScalar(out scalar);
                    vol.GetMasterVolumeLevel(out db);
                    vol.GetMute(out mute);
                    vol.GetChannelCount(out uint ch);
                    if (ch >= 1) vol.GetChannelVolumeLevelScalar(0, out left);
                    if (ch >= 2) vol.GetChannelVolumeLevelScalar(1, out right);
                    else right = left;
                }
            }
            catch { }

            bool isVirtual = friendly.Contains("FxSound", StringComparison.OrdinalIgnoreCase) ||
                             friendly.Contains("VB-Audio", StringComparison.OrdinalIgnoreCase) ||
                             friendly.Contains("Krisp", StringComparison.OrdinalIgnoreCase) ||
                             friendly.Contains("Virtual", StringComparison.OrdinalIgnoreCase);

            string connType = isVirtual ? "Virtual" :
                (friendly.Contains("USB", StringComparison.OrdinalIgnoreCase) || ifDesc.Contains("USB", StringComparison.OrdinalIgnoreCase)) ? "USB" :
                (friendly.Contains("Realtek", StringComparison.OrdinalIgnoreCase) || ifDesc.Contains("Realtek", StringComparison.OrdinalIgnoreCase)) ? "Jack 3.5mm / Loa" : "Khác";

            var slots = new List<ApoSlotEntry>();
            bool? disableSysFx = null;
            string? drvRef = null;
            bool hasEqApo = false;
            bool spatialOn = false;
            string spatialName = "Tắt";
            string mixFormatText = "";

            try
            {
                using var propsKey = Registry.LocalMachine.OpenSubKey($@"SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Render\{guidKey}\Properties");
                if (propsKey != null)
                {
                    if (propsKey.GetValue("{f19f064d-082c-4e27-bc73-6882a1bb8e4c},0") is byte[] fmt && fmt.Length >= 24)
                    {
                        short ch = BitConverter.ToInt16(fmt, 10);
                        int sr = BitConverter.ToInt32(fmt, 12);
                        short bits = BitConverter.ToInt16(fmt, 22);
                        mixFormatText = $"{sr}Hz / {bits}bit / {ch}ch";
                    }

                    if (propsKey.GetValue("{908dba32-edff-4c28-8e45-c918561f6748},2") is byte[] sp && sp.Length >= 28)
                    {
                        int enabledFlag = BitConverter.ToInt32(sp, 12);
                        if (enabledFlag != 0)
                        {
                            spatialOn = true;
                            var spGuid = new Guid(sp.AsSpan(24, 16));
                            spatialName = spGuid == new Guid("B53D940C-B846-4831-9F76-D102B9B725A0")
                                ? "Windows Sonic for Headphones"
                                : $"Spatial ({spGuid:B})";
                        }
                    }
                }
            }
            catch { }

            try
            {
                using var fxKey = Registry.LocalMachine.OpenSubKey($@"SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Render\{guidKey}\FxProperties");
                if (fxKey != null)
                {
                    if (fxKey.GetValue("{1da5d803-d492-4edd-8c23-e0c0ffee7f0e},5") is int dsf)
                        disableSysFx = dsf != 0;

                    drvRef = fxKey.GetValue("{88d5b221-5f9e-41ca-8de1-f3c4c9fe77a6},83") as string;

                    var slotMap = new (string key, string label)[]
                    {
                        ("{d04e05a6-594b-4fb6-a80d-01af5eed7d1d},5", "LFX"),
                        ("{d04e05a6-594b-4fb6-a80d-01af5eed7d1d},7", "GFX"),
                        ("{d04e05a6-594b-4fb6-a80d-01af5eed7d1d},13", "SFX"),
                        ("{d04e05a6-594b-4fb6-a80d-01af5eed7d1d},14", "MFX"),
                        ("{d04e05a6-594b-4fb6-a80d-01af5eed7d1d},15", "EFX"),
                        ("{d04e05a6-594b-4fb6-a80d-01af5eed7d1d},19", "OSFX"),
                        ("{d04e05a6-594b-4fb6-a80d-01af5eed7d1d},20", "OMFX")
                    };

                    foreach (var (k, label) in slotMap)
                    {
                        var clsids = ReadGuids(fxKey.GetValue(k));
                        foreach (var clsid in clsids)
                        {
                            if (clsid == "{00000000-0000-0000-0000-000000000000}") continue;
                            if (clsid.Equals(EqApoLfxGuid, StringComparison.OrdinalIgnoreCase) ||
                                clsid.Equals(EqApoGfxGuid, StringComparison.OrdinalIgnoreCase))
                                hasEqApo = true;
                            var (clsName, dll) = ResolveClsid(clsid);
                            slots.Add(new ApoSlotEntry
                            {
                                SlotName = label,
                                Clsid = clsid,
                                ClassName = clsName,
                                DllPath = dll
                            });
                        }
                    }
                }
            }
            catch { }

            bool brokenEqHook = false;
            if (hasEqApo)
            {
                try
                {
                    using var childKey = Registry.LocalMachine.OpenSubKey($@"SOFTWARE\EqualizerAPO\Child APOs\{guidKey}");
                    if (childKey != null)
                    {
                        var pre = childKey.GetValue("PreMixChild") as string;
                        var k5 = childKey.GetValue("{d04e05a6-594b-4fb6-a80d-01af5eed7d1d},5") as string;
                        if (string.IsNullOrEmpty(pre) && k5 == "!VALUE")
                            brokenEqHook = true;
                    }
                }
                catch { }
            }

            string apoSummary = disableSysFx == true
                ? "SysFx ĐÃ TẮT (Bypass APO)"
                : slots.Count == 0
                    ? "Không có APO"
                    : string.Join(", ", slots.Select(s => $"{s.SlotName}:{ShortName(s.ClassName)}").Distinct());

            report.Endpoints.Add(new EndpointDeepInfo
            {
                Id = id,
                GuidKey = guidKey,
                FriendlyName = friendly,
                InterfaceDesc = ifDesc,
                ConnectionType = connType,
                MasterScalar = scalar,
                MasterDb = db,
                LeftScalar = left,
                RightScalar = right,
                IsMuted = mute,
                IsDefaultConsole = string.Equals(id, defId, StringComparison.OrdinalIgnoreCase),
                IsVirtual = isVirtual,
                DisableSysFx = disableSysFx,
                SpatialSoundEnabled = spatialOn,
                SpatialName = spatialName,
                MixFormatText = mixFormatText,
                ApoSlots = slots,
                ApoSummary = apoSummary,
                HasBrokenEqApoHook = brokenEqHook,
                PnpDriverRef = drvRef
            });

            ScanTopology(dev, friendly, report.TopologyNodes);
            ScanSessions(dev, friendly, report.Sessions);
        }
    }

    private static void ScanTopology(AudioInterop.IMMDevice dev, string endpointName, List<TopologyNodeInfo> nodes)
    {
        try
        {
            var gTopo = AudioInterop.IID_IDeviceTopology;
            if (dev.Activate(ref gTopo, AudioInterop.CLSCTX_ALL, IntPtr.Zero, out var tObj) != 0) return;
            var topo = (AudioInterop.IDeviceTopology)tObj;
            if (topo.GetConnector(0, out var conn) != 0 || conn == null) return;
            if (conn.GetConnectedTo(out var other) != 0 || other == null) return;
            if (other is AudioInterop.IPart part)
                WalkTopology(part, endpointName, nodes, new HashSet<string>(), 0);
        }
        catch { }
    }

    private static void WalkTopology(AudioInterop.IPart part, string epName, List<TopologyNodeInfo> nodes, HashSet<string> seen, int depth)
    {
        if (depth > 14) return;
        part.GetGlobalId(out string gid);
        if (string.IsNullOrEmpty(gid) || !seen.Add(gid)) return;

        part.GetName(out string name);
        var details = new List<string>();
        bool bad = false;

        try
        {
            var gVol = AudioInterop.IID_IAudioVolumeLevel;
            if (part.Activate(AudioInterop.CLSCTX_ALL, ref gVol, out var vObj) == 0 && vObj != null)
            {
                var vl = (AudioInterop.IAudioVolumeLevel)vObj;
                vl.GetChannelCount(out uint ch);
                for (uint c = 0; c < ch; c++)
                {
                    vl.GetLevelRange(c, out float mn, out float mx, out _);
                    vl.GetLevel(c, out float cur);
                    details.Add($"ch{c}={cur:F2}dB [{mn:F1}..{mx:F1}]");
                    if (cur < mx - 1.0f) bad = true;
                }
            }
        }
        catch { }

        try
        {
            var gMute = AudioInterop.IID_IAudioMute;
            if (part.Activate(AudioInterop.CLSCTX_ALL, ref gMute, out var mObj) == 0 && mObj != null)
            {
                ((AudioInterop.IAudioMute)mObj).GetMute(out bool m);
                details.Add($"Mute={m}");
                if (m) bad = true;
            }
        }
        catch { }

        if (details.Count > 0)
        {
            nodes.Add(new TopologyNodeInfo
            {
                EndpointName = epName,
                NodeName = string.IsNullOrWhiteSpace(name) ? "(Hardware Node)" : name,
                Details = string.Join(" | ", details),
                HasAttenuationOrMute = bad
            });
        }

        if (part.EnumPartsIncoming(out var inc) == 0 && inc != null)
        {
            inc.GetCount(out uint cnt);
            for (uint i = 0; i < cnt; i++)
            {
                if (inc.GetPart(i, out var p) == 0 && p != null)
                    WalkTopology(p, epName, nodes, seen, depth + 1);
            }
        }
        if (part is AudioInterop.IConnector conn && conn.IsConnected(out bool isConn) == 0 && isConn)
        {
            if (conn.GetConnectedTo(out var o) == 0 && o is AudioInterop.IPart op)
                WalkTopology(op, epName, nodes, seen, depth + 1);
        }
    }

    private static void ScanSessions(AudioInterop.IMMDevice dev, string endpointName, List<AudioSessionInfo> sessions)
    {
        try
        {
            var iid = AudioInterop.IID_IAudioSessionManager2;
            if (dev.Activate(ref iid, AudioInterop.CLSCTX_ALL, IntPtr.Zero, out var obj) != 0) return;
            var mgr = (AudioInterop.IAudioSessionManager2)obj;
            if (mgr.GetSessionEnumerator(out var se) != 0 || se.GetCount(out int count) != 0) return;

            for (int i = 0; i < count; i++)
            {
                if (se.GetSession(i, out IntPtr pSess) != 0 || pSess == IntPtr.Zero) continue;
                try
                {
                    var unk = Marshal.GetObjectForIUnknown(pSess);
                    var c2 = unk as AudioInterop.IAudioSessionControl2;
                    var sav = unk as AudioInterop.ISimpleAudioVolume;
                    if (sav == null) continue;

                    int st = 0; uint pid = 0;
                    c2?.GetState(out st);
                    c2?.GetProcessId(out pid);
                    sav.GetMasterVolume(out float vol);
                    sav.GetMute(out bool mute);

                    string pname = pid == 0 ? "System Sounds" : $"PID {pid}";
                    if (pid > 0) { try { pname = Process.GetProcessById((int)pid).ProcessName; } catch { } }

                    sessions.Add(new AudioSessionInfo
                    {
                        EndpointName = endpointName,
                        ProcessId = pid,
                        ProcessName = pname,
                        VolumeScalar = vol,
                        IsMuted = mute,
                        State = st
                    });
                }
                finally { Marshal.Release(pSess); }
            }
        }
        catch { }
    }

    private static UsbIntelSstInfo ScanIntelSstUsb()
    {
        var info = new UsbIntelSstInfo();
        string? classPath = null;
        string drvVer = "", infName = "";

        try
        {
            using var root = Registry.LocalMachine.OpenSubKey(AudioClassPath);
            if (root != null)
            {
                foreach (var sub in root.GetSubKeyNames())
                {
                    if (!Regex.IsMatch(sub, @"^\d{4}$")) continue;
                    using var sk = root.OpenSubKey(sub);
                    var desc = sk?.GetValue("DriverDesc") as string ?? "";
                    var inf = sk?.GetValue("InfPath") as string ?? "";
                    if (desc.Contains("Smart Sound Technology for USB Audio", StringComparison.OrdinalIgnoreCase) ||
                        inf.Contains("intcusb", StringComparison.OrdinalIgnoreCase))
                    {
                        classPath = $@"{AudioClassPath}\{sub}";
                        drvVer = sk?.GetValue("DriverVersion") as string ?? "";
                        infName = inf;
                        break;
                    }
                }
            }
        }
        catch { }

        var blockList = new List<string>();
        var offloadEntries = new List<UsbOffloadEntry>();

        if (classPath != null)
        {
            try
            {
                using var sk = Registry.LocalMachine.OpenSubKey(classPath);
                if (sk != null)
                {
                    using var gs = sk.OpenSubKey("GlobalSettings");
                    if (gs?.GetValue("UAOLBlockListedDevices") is string[] arr)
                        blockList.AddRange(arr.Where(s => !string.IsNullOrWhiteSpace(s)));
                    else if (gs?.GetValue("UAOLBlockListedDevices") is string single)
                        blockList.AddRange(single.Split(' ', StringSplitOptions.RemoveEmptyEntries));

                    CollectUsbOffloadEntries(sk, blockList, offloadEntries);
                }
            }
            catch { }
        }

        // Find Intel SST USB Audio PnP InstanceId & state
        string pnpId = "";
        bool pnpEnabled = false;
        try
        {
            using var intelEnum = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\INTELAUDIO");
            if (intelEnum != null)
            {
                foreach (var hw in intelEnum.GetSubKeyNames())
                {
                    if (!hw.Contains("LINKTYPE_06", StringComparison.OrdinalIgnoreCase) &&
                        !hw.Contains("DEV_AE50", StringComparison.OrdinalIgnoreCase)) continue;
                    using var hwk = intelEnum.OpenSubKey(hw);
                    foreach (var inst in hwk?.GetSubKeyNames() ?? Array.Empty<string>())
                    {
                        pnpId = $@"INTELAUDIO\{hw}\{inst}";
                        using var ik = hwk!.OpenSubKey(inst);
                        int cfgFlags = (ik?.GetValue("ConfigFlags") as int?) ?? 0;
                        pnpEnabled = (cfgFlags & 0x1) == 0;
                    }
                }
            }
        }
        catch { }

        // Find active USB Audio devices VID/PID
        var activeVidPids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var usbEnum = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\USB");
            if (usbEnum != null)
            {
                foreach (var devId in usbEnum.GetSubKeyNames())
                {
                    if (!devId.StartsWith("VID_", StringComparison.OrdinalIgnoreCase)) continue;
                    using var dk = usbEnum.OpenSubKey(devId);
                    foreach (var inst in dk?.GetSubKeyNames() ?? Array.Empty<string>())
                    {
                        using var ik = dk!.OpenSubKey(inst);
                        var svc = ik?.GetValue("Service") as string ?? "";
                        var cls = ik?.GetValue("Class") as string ?? "";
                        if (svc.Equals("usbaudio", StringComparison.OrdinalIgnoreCase) ||
                            cls.Equals("MEDIA", StringComparison.OrdinalIgnoreCase))
                        {
                            var m = Regex.Match(devId, @"(VID_[0-9A-Fa-f]{4}&PID_[0-9A-Fa-f]{4})", RegexOptions.IgnoreCase);
                            if (m.Success) activeVidPids.Add(m.Groups[1].Value.ToUpperInvariant());
                        }
                    }
                }
            }
        }
        catch { }

        return new UsbIntelSstInfo
        {
            ClassSubkeyPath = classPath,
            DriverVersion = drvVer,
            InfName = infName,
            PnpInstanceId = pnpId,
            IsPnpEnabled = pnpEnabled,
            BlockListedDevices = blockList,
            ActiveUsbAudioVidPids = activeVidPids.ToList(),
            OffloadEntries = offloadEntries
        };
    }

    private static void CollectUsbOffloadEntries(RegistryKey parent, List<string> blockList, List<UsbOffloadEntry> offloadEntries)
    {
        foreach (var subName in parent.GetSubKeyNames())
        {
            try
            {
                using var sk = parent.OpenSubKey(subName);
                if (sk == null) continue;
                if (subName.StartsWith("Device_", StringComparison.OrdinalIgnoreCase))
                {
                    var gainBytes = sk.GetValue("Gain") as byte[];
                    var muteBytes = sk.GetValue("Mute") as byte[];
                    if (gainBytes != null || muteBytes != null)
                    {
                        float? gainDb = null;
                        string hex = "";
                        if (gainBytes != null && gainBytes.Length >= 4)
                        {
                            int raw = BitConverter.ToInt32(gainBytes, 0);
                            gainDb = raw / 65536.0f;
                            hex = BitConverter.ToString(gainBytes).Replace('-', ' ');
                        }
                        bool? muted = (muteBytes != null && muteBytes.Length >= 4) ? BitConverter.ToInt32(muteBytes, 0) != 0 : null;

                        string vidPid = "";
                        var m = Regex.Match(subName, @"^Device_[0-9A-Fa-f]{4}([0-9A-Fa-f]{4})([0-9A-Fa-f]{4})");
                        if (m.Success)
                            vidPid = $"VID_{m.Groups[1].Value.ToUpperInvariant()}&PID_{m.Groups[2].Value.ToUpperInvariant()}";

                        offloadEntries.Add(new UsbOffloadEntry
                        {
                            SubkeyName = subName,
                            VidPid = vidPid,
                            GainDb = gainDb,
                            RawGainHex = hex,
                            Muted = muted
                        });
                    }
                }
                else
                {
                    CollectUsbOffloadEntries(sk, blockList, offloadEntries);
                }
            }
            catch { }
        }
    }

    private static CodecDriverAudit ScanCodecDriver()
    {
        string pnpId = "", primaryHwId = "", drvRef = "", activeInf = "", activeVer = "", activeDate = "", activeDesc = "";
        string? subsysTag = null;

        try
        {
            using var intelEnum = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\INTELAUDIO");
            if (intelEnum != null)
            {
                foreach (var hw in intelEnum.GetSubKeyNames())
                {
                    if (!hw.StartsWith("FUNC_01&VEN_10EC", StringComparison.OrdinalIgnoreCase)) continue;
                    using var hwk = intelEnum.OpenSubKey(hw);
                    var inst = hwk?.GetSubKeyNames().FirstOrDefault();
                    if (inst == null) continue;
                    using var ik = hwk!.OpenSubKey(inst);
                    pnpId = $@"INTELAUDIO\{hw}\{inst}";
                    if (ik?.GetValue("HardwareID") is string[] hwIds && hwIds.Length > 0)
                        primaryHwId = hwIds[0];
                    drvRef = ik?.GetValue("Driver") as string ?? "";

                    var sm = Regex.Match(primaryHwId, @"SUBSYS_([0-9A-Fa-f]{8})", RegexOptions.IgnoreCase);
                    if (sm.Success) subsysTag = sm.Groups[1].Value.ToUpperInvariant();
                    break;
                }
            }
        }
        catch { }

        if (!string.IsNullOrEmpty(drvRef))
        {
            try
            {
                using var ck = Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Control\Class\{drvRef}");
                activeInf = ck?.GetValue("InfPath") as string ?? "";
                activeVer = ck?.GetValue("DriverVersion") as string ?? "";
                activeDate = ck?.GetValue("DriverDate") as string ?? "";
                activeDesc = ck?.GetValue("DriverDesc") as string ?? "";
            }
            catch { }
        }

        // Scan C:\Windows\INF\oem*.inf for better matching Realtek codec driver
        var candidates = new List<DriverMatchCandidate>();
        if (!string.IsNullOrEmpty(primaryHwId))
        {
            string shortHw = Regex.Replace(primaryHwId, @"&REV_[0-9A-Fa-f]+", "", RegexOptions.IgnoreCase);
            try
            {
                foreach (var infPath in Directory.EnumerateFiles(@"C:\Windows\INF", "oem*.inf"))
                {
                    string text = File.ReadAllText(infPath);
                    if (!text.Contains("Class=MEDIA", StringComparison.OrdinalIgnoreCase) &&
                        !text.Contains("Class = MEDIA", StringComparison.OrdinalIgnoreCase))
                        continue;

                    bool exactMatch = !string.IsNullOrEmpty(subsysTag) &&
                                      text.Contains(shortHw, StringComparison.OrdinalIgnoreCase);
                    if (!exactMatch) continue;

                    string ver = "", date = "";
                    var vm = Regex.Match(text, @"DriverVer\s*=\s*([^,\r\n]+)\s*,\s*([^\r\n;]+)", RegexOptions.IgnoreCase);
                    if (vm.Success)
                    {
                        date = vm.Groups[1].Value.Trim();
                        ver = vm.Groups[2].Value.Trim();
                    }

                    candidates.Add(new DriverMatchCandidate
                    {
                        InfFileName = Path.GetFileName(infPath),
                        FullInfPath = infPath,
                        DriverDate = date,
                        DriverVersion = ver,
                        Description = infPath.Contains(activeInf, StringComparison.OrdinalIgnoreCase) ? "Đang dùng" : "Acer OEM Codec Driver (Khớp HardwareID)",
                        ExactSubsystemMatch = true
                    });
                }
            }
            catch { }
        }

        bool isMismatched = false;
        if (Version.TryParse(activeVer, out var curV))
        {
            foreach (var c in candidates)
            {
                if (Version.TryParse(c.DriverVersion, out var candV) && candV > curV)
                    isMismatched = true;
            }
        }
        if (activeInf.Equals("oem114.inf", StringComparison.OrdinalIgnoreCase) || activeVer.StartsWith("6.0.1."))
        {
            if (candidates.Any(c => !c.InfFileName.Equals(activeInf, StringComparison.OrdinalIgnoreCase)))
                isMismatched = true;
        }

        return new CodecDriverAudit
        {
            PnpInstanceId = pnpId,
            PrimaryHardwareId = primaryHwId,
            ActiveClassKey = drvRef,
            ActiveInf = activeInf,
            ActiveVersion = activeVer,
            ActiveDate = activeDate,
            ActiveDesc = activeDesc,
            BetterOemCandidates = candidates.OrderByDescending(c => c.DriverVersion).ToList(),
            IsMismatchedOldGeneric = isMismatched
        };
    }

    private static void ScanDtsParams(List<DtsParamInfo> list)
    {
        try
        {
            using var root = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\DTS\APO4x");
            if (root == null) return;
            foreach (var sub in root.GetSubKeyNames())
            {
                using var sk = root.OpenSubKey(sub);
                if (sk == null) continue;
                foreach (var valName in sk.GetValueNames())
                {
                    if (sk.GetValue(valName) is not byte[] bytes || bytes.Length < 10) continue;
                    // Strip 0x00 bytes so UTF-16LE names and ASCII values become one contiguous readable stream
                    var clean = new StringBuilder(bytes.Length);
                    foreach (byte b in bytes)
                    {
                        if (b >= 32 && b <= 126) clean.Append((char)b);
                        else if (b != 0) clean.Append(' ');
                    }
                    string decoded = clean.ToString();
                    foreach (Match m in Regex.Matches(decoded, @"Eagle-[A-Za-z0-9\s]+Gain\s+(-?\d+)", RegexOptions.IgnoreCase))
                    {
                        if (int.TryParse(m.Groups[1].Value, out int g) && g < 0)
                            list.Add(new DtsParamInfo { KeyName = $"{sub} ({valName})", Value = m.Value.Trim() });
                    }
                    foreach (Match m in Regex.Matches(decoded, @"Eagle-LC\s+Loudness\s+(-?\d+)", RegexOptions.IgnoreCase))
                    {
                        if (int.TryParse(m.Groups[1].Value, out int g) && g < 0)
                            list.Add(new DtsParamInfo { KeyName = $"{sub} ({valName})", Value = m.Value.Trim() });
                    }
                }
            }
        }
        catch { }
    }

    private static void AnalyzeFindings(DeepSystemReport r)
    {
        // 1. USB Offload Gain & Intel SST USB interception check
        foreach (var entry in r.UsbSst.OffloadEntries)
        {
            if (entry.IsRenderSlot && entry.IsAttenuated)
            {
                bool blocked = !string.IsNullOrEmpty(entry.VidPid) &&
                               r.UsbSst.BlockListedDevices.Any(b => b.Contains(entry.VidPid, StringComparison.OrdinalIgnoreCase));
                r.Findings.Add(new RootCauseFinding
                {
                    Severity = "CRITICAL",
                    Layer = "Tai nghe USB (Intel SST Offload)",
                    Title = $"Intel SST đang ép Gain USB Audio xuống {entry.GainDb:F2} dB ({entry.SubkeyName})",
                    Detail = $"Key '{r.UsbSst.ClassSubkeyPath}\\{entry.SubkeyName}' có Gain = [{entry.RawGainHex}] = {entry.GainDb:F2} dB! Đây là nguyên nhân trực tiếp khiến tai nghe USB ({entry.VidPid}) bị nhỏ ~90% dù Windows hiển thị 100%. Blocklist UAOL hiện tại: {(blocked ? "Đã có" : "CHƯA chặn")}.",
                    FixHint = "Reset Gain về 0.00 dB + thêm VID/PID vào UAOLBlockListedDevices (hoặc tắt Intel SST USB Audio để dùng driver USB Audio gốc của Windows)."
                });
            }
        }

        if (r.UsbSst.IsPnpEnabled && r.Endpoints.Any(e => !e.IsVirtual && e.ConnectionType == "USB"))
        {
            var unblocked = r.UsbSst.ActiveUsbAudioVidPids
                .Where(v => !r.UsbSst.BlockListedDevices.Any(b => b.Contains(v, StringComparison.OrdinalIgnoreCase)))
                .ToList();
            if (unblocked.Count > 0)
            {
                r.Findings.Add(new RootCauseFinding
                {
                    Severity = "CRITICAL",
                    Layer = "Tai nghe USB (Intel SST đang chặn/bọc USB)",
                    Title = $"Intel SST for USB Audio ({r.UsbSst.InfName}) đang xử lý DSP cho USB DAC ({string.Join(", ", unblocked)})",
                    Detail = "Thay vì chạy trực tiếp qua driver USB Audio chuẩn của Windows (wdma_usb.inf), tai nghe USB bị định tuyến qua Intel SST USB Audio (RtkAPOSFX2/RtkAPOMFX2), vốn liên kết sang driver Realtek 0029 và có thể áp dụng offload gain âm.",
                    FixHint = "Thêm VID/PID vào UAOLBlockListedDevices hoặc tắt Intel SST for USB Audio để tai nghe USB chạy qua driver USB Audio gốc của Windows."
                });
            }
        }

        // 2. Realtek Driver Mismatch check
        if (r.CodecAudit.IsMismatchedOldGeneric && r.CodecAudit.BetterOemCandidates.Count > 0)
        {
            var best = r.CodecAudit.BetterOemCandidates[0];
            r.Findings.Add(new RootCauseFinding
            {
                Severity = "CRITICAL",
                Layer = "Jack 3.5mm (Driver Realtek bị sai/cũ)",
                Title = $"Realtek đang dùng driver generic cũ {r.CodecAudit.ActiveInf} ({r.CodecAudit.ActiveVersion}, {r.CodecAudit.ActiveDate})",
                Detail = $"Hardware ID '{r.CodecAudit.PrimaryHardwareId}' đáng lẽ phải dùng driver Acer OEM '{best.InfFileName}' (phiên bản {best.DriverVersion}, {best.DriverDate}) đã có sẵn trong DriverStore, khớp với các gói mở rộng Realtek/DTS 2022-2023. Driver generic 2017 thiếu cấu hình khuếch đại jack 3.5mm (ALC295) và xung đột với APO mới.",
                FixHint = $"Cập nhật lại driver Realtek sang {best.InfFileName} ({best.DriverVersion}) và/hoặc kiểm tra lại SysFx."
            });
        }

        // 3. Spatial Sound, APO Conflicts, Broken Equalizer APO & DTS Negative Gain
        foreach (var ep in r.Endpoints.Where(e => !e.IsVirtual))
        {
            if (ep.SpatialSoundEnabled)
            {
                r.Findings.Add(new RootCauseFinding
                {
                    Severity = "CRITICAL",
                    Layer = "Spatial Sound (Gây méo / vang / vỡ tiếng)",
                    Title = $"'{ep.FriendlyName}' đang bật {ep.SpatialName}",
                    Detail = "Windows Sonic / Spatial Sound ép hiệu ứng giả lập 3D (HRTF + reverb + phase shift) lên nhạc/game stereo, khiến âm thanh bị bí, dội và vỡ không thanh thoát.",
                    FixHint = "Bấm '✨ Làm sạch âm thanh' để tắt Spatial Sound hoàn toàn."
                });
            }

            if (ep.DisableSysFx != true && ep.ApoSlots.Any(s =>
                s.ClassName.Contains("WM ", StringComparison.OrdinalIgnoreCase) ||
                s.ClassName.Contains("DTS_", StringComparison.OrdinalIgnoreCase)))
            {
                r.Findings.Add(new RootCauseFinding
                {
                    Severity = "HIGH",
                    Layer = "Audio Enhancements (Gây nén / vỡ tiếng)",
                    Title = $"'{ep.FriendlyName}' đang chạy bộ lọc hiệu ứng ({ep.ApoSummary})",
                    Detail = "Các hiệu ứng Home Theater (WM LFX/GFX) hoặc DTS (Room Sports 3D + TruBass + Multi-Band Limiter) đang xử lý chồng lên tín hiệu gốc, dễ gây méo và mất độ thanh thoát.",
                    FixHint = "Bấm '✨ Làm sạch âm thanh' để đặt Disable_SysFx = 1 (Bypass APO gây méo)."
                });
            }

            if (ep.HasBrokenEqApoHook && ep.DisableSysFx != true)
            {
                r.Findings.Add(new RootCauseFinding
                {
                    Severity = "HIGH",
                    Layer = "Equalizer APO / FxProperties",
                    Title = $"Equalizer APO gắn hook LFX/GFX bị rỗng (!VALUE) trên '{ep.FriendlyName}'",
                    Detail = $"Registry Child APOs của '{ep.FriendlyName}' có PreMixChild rỗng và slot LFX/GFX bị ghi '!VALUE', chồng lên OEM/Intel SST SFX+MFX.",
                    FixHint = "Gỡ bỏ hook lỗi Equalizer APO hoặc tắt SysFx để kiểm tra âm lượng gốc."
                });
            }

            if (ep.IsMuted || ep.MasterScalar < 0.99f || MathF.Abs(ep.LeftScalar - ep.RightScalar) > 0.03f)
            {
                r.Findings.Add(new RootCauseFinding
                {
                    Severity = "WARNING",
                    Layer = "Windows Mixer",
                    Title = $"'{ep.FriendlyName}' Master={ep.MasterScalar:P0}, L/R={ep.LeftScalar:P0}/{ep.RightScalar:P0}, Mute={ep.IsMuted}",
                    Detail = "Mức mixer Windows chưa đạt 100% hoặc đang lệch L/R.",
                    FixHint = "Đưa Master & L/R về 100%, bỏ Mute."
                });
            }
        }

        if (r.DtsAttenuationParams.Count > 0)
        {
            r.Findings.Add(new RootCauseFinding
            {
                Severity = "WARNING",
                Layer = "DTS APO4x",
                Title = $"Phát hiện cấu hình giảm gain trong DTS APO4x ({r.DtsAttenuationParams.Count} tham số âm)",
                Detail = string.Join("; ", r.DtsAttenuationParams.Take(4).Select(p => p.Value)),
                FixHint = "Tắt Audio Enhancements (SysFx = 1) hoặc gỡ DTS/OEM APO để kiểm tra âm lượng phần cứng thuần."
            });
        }

        foreach (var node in r.TopologyNodes.Where(n => n.HasAttenuationOrMute))
        {
            r.Findings.Add(new RootCauseFinding
            {
                Severity = "HIGH",
                Layer = "Hardware Topology",
                Title = $"Nút phần cứng '{node.NodeName}' trên '{node.EndpointName}' bị suy hao/mute",
                Detail = node.Details,
                FixHint = "Reset nút topology phần cứng về 0 dB & unmute."
            });
        }

        if (r.UserDuckingPreference is >= 0 and < 3)
        {
            r.Findings.Add(new RootCauseFinding
            {
                Severity = "WARNING",
                Layer = "Windows Ducking",
                Title = $"Windows Communications Ducking đang bật (mức {r.UserDuckingPreference})",
                Detail = "Windows tự giảm 50-80% âm lượng khi phát hiện ứng dụng thoại/mic.",
                FixHint = "Đặt UserDuckingPreference = 3 (Do nothing)."
            });
        }

        if (r.Findings.Count == 0)
        {
            r.Findings.Add(new RootCauseFinding
            {
                Severity = "OK",
                Layer = "Hệ thống",
                Title = "Không phát hiện suy hao phần mềm/registry/driver nào bất thường.",
                Detail = "Toàn bộ Endpoint, Topology, USB Offload Gain, Driver Realtek và APO đều ở trạng thái chuẩn.",
                FixHint = "Nếu âm lượng vẫn nhỏ, hãy thử bấm 'Tắt OEM SysFx' hoặc kiểm tra lại jack/nút âm lượng vật lý trên dây tai nghe."
            });
        }
    }

    private static List<string> ReadGuids(object? val)
    {
        var list = new List<string>();
        IEnumerable<string> raw = val switch
        {
            string s => s.Split(' ', StringSplitOptions.RemoveEmptyEntries),
            string[] arr => arr,
            _ => Array.Empty<string>()
        };
        foreach (var item in raw)
        {
            var t = item.Trim();
            if (t.StartsWith('{') && t.EndsWith('}')) list.Add(t);
        }
        return list;
    }

    private static (string name, string dll) ResolveClsid(string clsid)
    {
        try
        {
            using var k = Registry.ClassesRoot.OpenSubKey($@"CLSID\{clsid}");
            string name = k?.GetValue(null) as string ?? clsid;
            using var inproc = k?.OpenSubKey("InprocServer32");
            string dll = inproc?.GetValue(null) as string ?? "";
            return (name, dll);
        }
        catch { return (clsid, ""); }
    }

    private static string ShortName(string s) => s.Replace(" Class", "", StringComparison.OrdinalIgnoreCase);

    private static string ExtractGuidKey(string endpointId)
    {
        int idx = endpointId.LastIndexOf('.');
        return idx >= 0 ? endpointId[(idx + 1)..] : endpointId;
    }
}
